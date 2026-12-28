using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Scripting;

/// <summary>What a compiled binding expression sees: the objects it names, read only.</summary>
public sealed class BindingGlobals(IReadOnlyDictionary<string, object?> names)
{
    /// <summary>Used by the generated code that declares a variable per object name.</summary>
    public IReadOnlyDictionary<string, object?> Names__ => names;
}

/// <summary>
/// Keeps one world's bound properties up to date (Spec 17 §1). Whenever something a binding names
/// changes, the binding is evaluated again on the dispatcher (plain paths) or on the pool
/// (expressions), and the result written to its target. A mistake keeps the last good value and is
/// reported here and in diagnostics. Nothing is evaluated while <see cref="Enabled"/> is false.
/// </summary>
public sealed class BindingEngine : IDisposable
{
    private const string Category = "binding";

    /// <summary>A binding written more often than this in a second is stopped: something is going round in a circle.</summary>
    public const int MaxWritesPerSecond = 100;

    private readonly WorldRuntime _world;
    private readonly SharedCode _code;
    private readonly TimeProvider _time;
    private readonly Dictionary<(ObjectId Target, string Key), Binding> _bindings = [];
    private readonly Dictionary<ObjectId, (IDataSource Source, EventHandler<DataResultChangedEventArgs> Handler)> _sources = [];
    private bool _enabled;
    private bool _stale = true;
    private bool _posted;
    private bool _disposed;
    private int _running;

    public BindingEngine(WorldRuntime world, SharedCode code, TimeProvider? time = null)
    {
        _world = world;
        _code = code;
        _time = time ?? TimeProvider.System;
        _world.Changed += OnWorldChanged;
        _files = _world.WorldFiles;
        _files.Changed += OnFilesChanged;
        _code.Rebuilt += Restart;
    }

    /// <summary>Set by the session: false in untrusted worlds and safe mode. Call on the dispatcher.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            if (value)
                Restart();
            else
                Forget();
        }
    }

    private IWorldState? _state;

    /// <summary>The world's state database, read by <c>{state:Object.key}</c> holes (Spec 32 §1). Null in apps: state doesn't cross the island.</summary>
    public IWorldState? State
    {
        get => _state;
        set
        {
            if (_state is not null)
                _state.ValueChanged -= OnStateChanged;
            _state = value;
            if (value is not null)
                value.ValueChanged += OnStateChanged;
            if (_enabled)
                Restart();
        }
    }

    private void OnStateChanged(string scope, string key)
    {
        // The write may come from any thread; evaluation happens on the dispatcher.
        _world.Dispatcher.Post(() =>
        {
            if (!_enabled || _disposed || _world.IsClosed)
                return;
            var dirty = false;
            foreach (var binding in _bindings.Values.Where(b => b.Template?.ReadsState == true))
            {
                Mark(binding, null);
                dirty = true;
            }
            if (dirty)
                Schedule();
        });
    }

    /// <summary>A note on a binding that isn't an error, e.g. "no value yet" for a state key nobody has written. On the dispatcher.</summary>
    public string? NoteFor(ObjectId target, string key) => _bindings.GetValueOrDefault((target, key))?.Note;

    /// <summary>Whether evaluations are queued or running.</summary>
    public bool Busy => _posted || _running > 0;

    /// <summary>Raised on the dispatcher when a binding starts or stops failing.</summary>
    public event Action<ObjectId>? ErrorsChanged;

    /// <summary>Why a binding last failed, or null. On the dispatcher.</summary>
    public string? ErrorFor(ObjectId target, string key) => _bindings.GetValueOrDefault((target, key))?.Error;

    private readonly Core.Files.WorldFileAccess _files;

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!_enabled || _disposed)
            return;
        switch (change.Kind)
        {
            // The set of bindings, or what a name means, may be different now.
            case WorldChangeKind.BindingsChanged or WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Renamed:
                _stale = true;
                Schedule();
                break;
            case WorldChangeKind.PropertiesChanged:
                var dirty = false;
                foreach (var binding in _bindings.Values)
                {
                    // An entry of a map is put back when something else replaces the map.
                    if (binding.Reads.Contains(change.ObjectId) ||
                        (binding.Target == change.ObjectId && binding.Entry is not null && change.ChangedKeys.Contains(binding.Property)))
                    {
                        Mark(binding, _world.CurrentOrigin);
                        dirty = true;
                    }
                }
                if (dirty)
                    Schedule();
                break;
        }
    }

    /// <summary>Evaluates everything again, e.g. after shared code changed.</summary>
    private void Restart()
    {
        if (!_enabled || _disposed)
            return;
        Forget();
        _stale = true;
        Schedule();
    }

    private void Forget()
    {
        foreach (var (source, handler) in _sources.Values)
            source.ResultChanged -= handler;
        _sources.Clear();
        var failing = _bindings.Values.Where(b => b.Error is not null).Select(b => b.Target).Distinct().ToList();
        _bindings.Clear();
        foreach (var target in failing)
            ErrorsChanged?.Invoke(target);
    }

    private static void Mark(Binding binding, object? origin)
    {
        binding.Dirty = true;
        binding.Origin = origin;
    }

    private void Schedule()
    {
        if (_posted || _disposed || (_bindings.Count == 0 && !_world.CaptureSnapshot().Objects.Values.Any(o => !o.Bindings.IsEmpty)))
            return;
        _posted = true;
        _world.Dispatcher.Post(Flush);
    }

    private void Flush()
    {
        _posted = false;
        if (!_enabled || _disposed || _world.IsClosed)
            return;
        var snapshot = _world.CaptureSnapshot();
        if (_stale)
            Collect(snapshot);
        foreach (var binding in _bindings.Values.Where(b => b.Dirty && !b.Running && !b.Stopped).ToList())
        {
            // An earlier write of this pass may have replaced the set of bindings.
            if (!_world.IsClosed && _bindings.GetValueOrDefault((binding.Target, binding.Key)) == binding)
                Evaluate(binding);
        }
    }

    private void Collect(WorldSnapshot snapshot)
    {
        _stale = false;
        var byName = snapshot.Objects.Values.Where(o => o.Name is not null).ToLookup(o => o.Name!, StringComparer.Ordinal);
        var found = new HashSet<(ObjectId, string)>();
        foreach (var obj in snapshot.Objects.Values)
        {
            foreach (var (key, record) in obj.Bindings)
            {
                if (!record.Enabled)
                    continue;
                found.Add((obj.Id, key));
                if (!_bindings.TryGetValue((obj.Id, key), out var binding) || binding.Text != record.Text)
                {
                    var error = binding?.Error;
                    binding = _bindings[(obj.Id, key)] = new Binding(obj.Id, key, record.Text) { Error = error };
                }
                binding.Reads = binding.Template?.References
                    .SelectMany(r => byName[r.Name]).Select(o => o.Id).ToHashSet() ?? [];
                Mark(binding, _world.CurrentOrigin);
            }
        }
        foreach (var gone in _bindings.Keys.Where(k => !found.Contains(k)).ToList())
        {
            var failed = _bindings[gone].Error is not null;
            _bindings.Remove(gone);
            if (failed)
                ErrorsChanged?.Invoke(gone.Target);
        }
        var read = _bindings.Values.SelectMany(b => b.Reads).ToHashSet();
        foreach (var id in _sources.Keys.Where(id => !read.Contains(id)).ToList())
        {
            _sources[id].Source.ResultChanged -= _sources[id].Handler;
            _sources.Remove(id);
        }
    }

    // ---- Evaluation ----

    private void Evaluate(Binding binding)
    {
        binding.Dirty = false;
        var origin = binding.Origin;
        try
        {
            if (binding.Template is not { } template)
                throw new BindingException(binding.ParseError!);
            var names = Names(template);
            if (!template.HasExpressions)
            {
                binding.Note = null;
                Apply(binding, template, [.. template.Parts.Select(p => p.IsHole ? (BindingTemplate.StatePathOf(p.Text) is { } sp ? ReadState(binding, sp.Object, sp.Key) : BindingTemplate.FilePathOf(p.Text) is { } file ? ReadFile(file) : BindingTemplate.SourcePathOf(p.Text) is { } src ? ReadSource(src.Prefix, src.Object, src.Tail) : ReadPath(names, BindingTemplate.DocPathOf(p.Text) ?? BindingTemplate.PathOf(p.Text)!)) : WorldValue.Of(p.Text))], origin);
                return;
            }

            binding.Running = true;
            _running++;
            var source = template.Parts.Where(p => p.IsHole).Select(p => (p.Text, Script: ScriptFor(p.Text, names))).ToList();
            var globals = new BindingGlobals(names);
            var closing = _world.Closing;
            _ = Task.Run(async () =>
            {
                var values = new List<WorldValue>();
                Exception? failure = null;
                try
                {
                    var next = 0;
                    foreach (var part in template.Parts)
                        values.Add(part.IsHole ? await Run(source[next++], globals, closing).ConfigureAwait(false) : WorldValue.Of(part.Text));
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                _world.Dispatcher.Post(() => Finish(binding, template, values, failure, origin));
            });
        }
        catch (Exception ex)
        {
            Fail(binding, ex);
        }
    }

    private void Finish(Binding binding, BindingTemplate template, List<WorldValue> values, Exception? failure, object? origin)
    {
        _running--;
        binding.Running = false;
        if (!_enabled || _disposed || _world.IsClosed || _bindings.GetValueOrDefault((binding.Target, binding.Key)) != binding)
            return;
        if (failure is not null)
            Fail(binding, failure);
        else
        {
            try
            {
                Apply(binding, template, values, origin);
            }
            catch (Exception ex)
            {
                Fail(binding, ex);
            }
        }
        // Something it reads changed while it ran.
        if (binding.Dirty)
            Schedule();
    }

    private async Task<WorldValue> Run((string Code, string Script) source, BindingGlobals globals, CancellationToken cancellationToken)
    {
        CheckReadOnly(source.Code);
        var compiled = _code.Compile<BindingGlobals>(source.Script, cancellationToken);
        if (!compiled.Succeeded)
            throw new BindingException(compiled.Diagnostics.FirstOrDefault(d => d.IsError)?.Message ?? "It doesn't compile.");
        try
        {
            return BindingValues.FromClr(await compiled.Runner!(globals, cancellationToken).ConfigureAwait(false));
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException ex) when (ex.Message.Contains("null reference", StringComparison.Ordinal))
        {
            // E.g. PodGrid.row.name with no row selected.
            return WorldValue.Null;
        }
    }

    private static string ScriptFor(string code, IReadOnlyDictionary<string, object?> names)
    {
        var script = new StringBuilder();
        foreach (var name in names.Keys.Where(n => SyntaxFacts.GetKeywordKind(n) == SyntaxKind.None))
            script.Append("dynamic ").Append(name).Append(" = Names__[\"").Append(name).Append("\"];\n");
        return script.Append("return (object)(\n").Append(code).Append("\n);").ToString();
    }

    /// <summary>An expression only reads: it is one expression, with no assignment and no await.</summary>
    private static void CheckReadOnly(string code)
    {
        var expression = SyntaxFactory.ParseExpression(code);
        if (expression.GetDiagnostics().FirstOrDefault() is { } diagnostic)
            throw new BindingException($"That isn't a C# expression: {diagnostic.GetMessage()}");
        if (expression.DescendantNodesAndSelf().Any(n => n is AssignmentExpressionSyntax or AwaitExpressionSyntax ||
                n.IsKind(SyntaxKind.PreIncrementExpression) || n.IsKind(SyntaxKind.PreDecrementExpression) ||
                n.IsKind(SyntaxKind.PostIncrementExpression) || n.IsKind(SyntaxKind.PostDecrementExpression)))
            throw new BindingException("A binding can only read: no assignments, ++, -- or await.");
    }

    /// <summary>The objects a template names, as views over their state now.</summary>
    private Dictionary<string, object?> Names(BindingTemplate template)
    {
        var snapshot = _world.CaptureSnapshot();
        var names = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var reference in template.References)
        {
            if (names.ContainsKey(reference.Name))
                continue;
            var matches = snapshot.Objects.Values.Where(o => o.Name == reference.Name).Take(2).ToList();
            if (matches.Count > 1)
                throw new BindingException($"More than one object is named '{reference.Name}'.");
            if (matches.Count == 0)
                continue;
            var obj = matches[0];
            var isSource = _world.Types.TryGet(obj.TypeKey, out var type) && type.Capabilities.Contains(BuiltInTypes.DataSourceCapability);
            names[reference.Name] = new BindingObject(obj, isSource, isSource ? ResultOf(obj.Id) : null);
        }
        return names;
    }

    /// <summary>The data source's latest result, watching it for new ones.</summary>
    private DataResult? ResultOf(ObjectId id)
    {
        IDataSource source;
        try
        {
            source = _world.GetRuntime<IDataSource>(id);
        }
        catch (WorldException)
        {
            return null;
        }
        if (!_sources.TryGetValue(id, out var watched) || !ReferenceEquals(watched.Source, source))
        {
            if (watched.Source is not null)
                watched.Source.ResultChanged -= watched.Handler;
            EventHandler<DataResultChangedEventArgs> handler = (_, _) => _world.Dispatcher.Post(() => OnResult(id));
            source.ResultChanged += handler;
            _sources[id] = (source, handler);
        }
        return source.Current;
    }

    private void OnResult(ObjectId id)
    {
        if (!_enabled || _disposed || _world.IsClosed)
            return;
        foreach (var binding in _bindings.Values.Where(b => b.Reads.Contains(id)))
            Mark(binding, null);
        Schedule();
    }

    /// <summary>A stored value: <c>shared</c> is the world-wide space, any other name an object's own keys.</summary>
    private WorldValue ReadState(Binding binding, string objectName, string key)
    {
        if (_state is null)
            throw new BindingException("State isn't available here.");
        string scope;
        if (objectName == ScriptState.SharedScope)
            scope = ScriptState.SharedScope;
        else
        {
            var matches = _world.CaptureSnapshot().Objects.Values.Where(o => o.Name == objectName).Take(2).ToList();
            if (matches.Count > 1)
                throw new BindingException($"More than one object is named '{objectName}'.");
            if (matches.Count == 0)
                throw new BindingException($"No object is named '{objectName}'.");
            scope = ScriptState.ObjectScope(matches[0].Id);
        }
        string? json;
        try
        {
            json = _state.GetValue(scope, key);
        }
        catch (WorldException ex)
        {
            throw new BindingException(ex.Message);
        }
        if (json is null)
        {
            binding.Note = "no value yet";
            return WorldValue.Null;
        }
        return BusValues.FromJson(json);
    }

    /// <summary>The text of a file of the world (Spec 41 §9), by path.</summary>
    private WorldValue ReadFile(string path)
    {
        try
        {
            var space = _world.WorldFiles;
            if (space.Files.At(path) is not { IsFolder: false } file)
                throw new BindingException($"There is no file '{path}'.");
            if (file.Size > Core.Files.ContentStoreExtensions.MaxWholeRead)
                throw new BindingException($"'{path}' is too large to show in a binding.");
            using var stream = space.Open(file.Content!.Value);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return Core.Files.TextFormat.TryRead(bytes.ToArray(), out var text, out _) ? WorldValue.Of(text) : throw new BindingException($"'{path}' isn't text.");
        }
        catch (IOException ex)
        {
            throw new BindingException($"'{path}' can't be read: {ex.Message}");
        }
    }

    private static bool ReadsFiles(Binding binding, IReadOnlyCollection<Core.Files.FileChange> changes) =>
        binding.Template is { } template && template.Parts.Any(p => p.IsHole && BindingTemplate.FilePathOf(p.Text) is { } path &&
            (changes.Count == 0 || changes.Any(c => Touches(c.Path, path) || c.OldPath is { } old && Touches(old, path))));

    /// <summary>A change of the file itself, or of a folder it is in.</summary>
    private static bool Touches(string changed, string path) =>
        path.StartsWith(changed, StringComparison.OrdinalIgnoreCase) && (path.Length == changed.Length || path[changed.Length] == '/');

    private void OnFilesChanged(System.Collections.Immutable.ImmutableArray<Core.Files.FileChange> changes, object? by)
    {
        if (!_enabled || _disposed)
            return;
        var dirty = _bindings.Values.Where(b => ReadsFiles(b, changes)).ToList();
        foreach (var binding in dirty)
            Mark(binding, by);
        if (dirty.Count > 0)
            Schedule();
    }

    /// <summary>A read from an extension's binding source, e.g. <c>{sheet:Budget!Sheet1!B2}</c> (Spec 40.3).</summary>
    private WorldValue ReadSource(string prefix, string objectName, string tail)
    {
        if (_world.Types.BindingSource(prefix) is not { } reader)
            throw new BindingException($"There is no '{prefix}:' binding source here. Is its extension installed?");
        var matches = _world.CaptureSnapshot().Objects.Values.Where(o => o.Name == objectName).Take(2).ToList();
        if (matches.Count > 1)
            throw new BindingException($"More than one object is named '{objectName}'.");
        if (matches.Count == 0)
            throw new BindingException($"No object is named '{objectName}'.");
        return reader(matches[0], tail);
    }

    private static WorldValue ReadPath(IReadOnlyDictionary<string, object?> names, IReadOnlyList<string> path)
    {
        if (names.GetValueOrDefault(path[0]) is not BindingObject obj)
            throw new BindingException($"No object is named '{path[0]}'.");
        var value = obj.Read(path[1]);
        foreach (var member in path.Skip(2))
        {
            value = value switch
            {
                NullValue => value,
                MapValue map => new BindingMap(map).Read(member),
                ListValue list when member.Equals("count", StringComparison.OrdinalIgnoreCase) => WorldValue.Of((long)list.Items.Length),
                _ => throw new BindingException($"There is no '{member}' to read in {string.Join('.', path)}."),
            };
        }
        return value;
    }

    // ---- Writing ----

    private void Apply(Binding binding, BindingTemplate template, IReadOnlyList<WorldValue> parts, object? origin)
    {
        var value = template.IsSingleHole ? parts[0] : WorldValue.Of(string.Concat(parts.Select(BindingValues.Text)));
        var target = _world.GetSnapshot(binding.Target);
        var definition = _world.Types.Get(target.TypeKey).Properties[binding.Property];
        if (binding.Entry is { } entry)
        {
            var map = target.Properties[binding.Property] as MapValue;
            var entries = map?.Entries ?? System.Collections.Immutable.ImmutableSortedDictionary<string, WorldValue>.Empty;
            value = WorldValue.Map(entries.SetItem(entry, value));
        }
        else if (Convert(definition, value) is { } converted)
            value = converted;
        else
        {
            // Nothing to show and the property can't be empty: the last value stays.
            SetError(binding, null);
            return;
        }

        if (target.Properties[binding.Property].Equals(value))
        {
            SetError(binding, null);
            return;
        }
        if (!CountWrite(binding))
            return;
        var result = _world.Execute(new SetBoundValuesCommand(binding.Target, new Dictionary<string, WorldValue> { [binding.Property] = value }), origin);
        SetError(binding, result.Succeeded ? null : result.Error);
    }

    /// <summary>The value as the property's kind; null when there is nothing suitable to write.</summary>
    private static WorldValue? Convert(PropertyDefinition definition, WorldValue value)
    {
        if (value.IsNull)
        {
            return definition.AllowNull ? value : definition.Kind switch
            {
                ValueKind.String => WorldValue.Of(""),
                ValueKind.List => WorldValue.List(),
                ValueKind.Map => WorldValue.Map([]),
                _ => null,
            };
        }
        switch (definition.Kind)
        {
            case ValueKind.String when value is not StringValue:
                return WorldValue.Of(BindingValues.Text(value));
            case ValueKind.Int when value is DoubleValue d && d.Value == Math.Truncate(d.Value) && Math.Abs(d.Value) < 1e15:
                return WorldValue.Of((long)d.Value);
            // Lists of choices are text, whatever the column holds.
            case ValueKind.List when value is ListValue list && definition.Validate(list, out _) is not null:
                return WorldValue.List(list.Items.Select(i => WorldValue.Of(BindingValues.Text(i))));
            default:
                return value;
        }
    }

    private bool CountWrite(Binding binding)
    {
        var now = _time.GetUtcNow();
        if (now - binding.Since > TimeSpan.FromSeconds(1))
            (binding.Since, binding.Writes) = (now, 0);
        if (++binding.Writes <= MaxWritesPerSecond)
            return true;
        binding.Stopped = true;
        SetError(binding, "Stopped: it changed too often, probably because bindings or behaviors change each other in a circle.");
        return false;
    }

    private void Fail(Binding binding, Exception ex)
    {
        if (ex is BindingPendingException or WorldClosedException or OperationCanceledException)
            return;
        SetError(binding, ex.Message);
    }

    private void SetError(Binding binding, string? error)
    {
        if (binding.Error == error)
            return;
        binding.Error = error;
        if (error is not null)
            _world.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, Category, $"Binding of {binding.Key} failed: {error}", _world.WorldId, binding.Target);
        ErrorsChanged?.Invoke(binding.Target);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _world.Changed -= OnWorldChanged;
        _files.Changed -= OnFilesChanged;
        _code.Rebuilt -= Restart;
        if (_state is not null)
            _state.ValueChanged -= OnStateChanged;
        Forget();
    }

    private sealed class Binding
    {
        public Binding(ObjectId target, string key, string text)
        {
            Target = target;
            Key = key;
            Text = text;
            var dot = key.IndexOf('.');
            Property = dot < 0 ? key : key[..dot];
            Entry = dot < 0 ? null : key[(dot + 1)..];
            Template = BindingTemplate.Parse(text, out var error);
            ParseError = error;
        }

        public ObjectId Target { get; }
        public string Key { get; }
        public string Text { get; }
        public string Property { get; }
        public string? Entry { get; }
        public BindingTemplate? Template { get; }
        public string? ParseError { get; }
        public HashSet<ObjectId> Reads { get; set; } = [];
        public bool Dirty { get; set; }
        public bool Running { get; set; }
        public bool Stopped { get; set; }
        public object? Origin { get; set; }
        public string? Error { get; set; }
        public string? Note { get; set; }
        public DateTimeOffset Since { get; set; }
        public int Writes { get; set; }
    }
}
