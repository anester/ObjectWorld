using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <summary>A behavior that compiled before a shared code edit and doesn't now.</summary>
/// <param name="ObjectId">The object in this world; for a behavior inside an app, the App object.</param>
/// <param name="Where">E.g. <c>Total button, Click</c> or <c>Orders app › Save, Click</c>.</param>
public sealed record BrokenBehavior(ObjectId ObjectId, string Where, string Errors);

/// <summary>
/// One world's shared code (Spec 13): its code files compiled into the library its scripts see.
/// Rebuilt when the files change; while a change has errors, the last good library stays in use.
/// An untrusted world loads nothing. A world without code files of its own (an app) uses the one it
/// <see cref="Inherited">inherits</see>.
/// </summary>
public sealed class SharedCode : IBehaviorValidator, IDisposable
{
    private const string Category = "shared code";

    private readonly WorldRuntime _world;
    private readonly ScriptCompiler _compiler;
    private volatile SharedLibrary? _library;
    private volatile bool _hasFiles;
    private bool _trusted;

    public SharedCode(WorldRuntime world, ScriptCompiler compiler)
    {
        _world = world;
        _compiler = compiler;
        _hasFiles = !Files.IsEmpty;
        _world.Changed += OnWorldChanged;
    }

    /// <summary>The world's own code files.</summary>
    public ImmutableArray<CodeFile> Files => _world.TryGetSnapshot(_world.RootId)?.Code ?? [];

    /// <summary>Used when this world has no code files: for an app, its host world's.</summary>
    public SharedCode? Inherited { get; set; }

    /// <summary>The library scripts compile against, or null if there is none.</summary>
    public SharedLibrary? Library => _hasFiles ? _library : Inherited?.Library;

    /// <summary>The result of compiling the files as they are now, which may have errors.</summary>
    public LibraryResult LastBuild { get; private set; } = LibraryResult.Empty;

    /// <summary>The behaviors the last edit broke.</summary>
    public ImmutableArray<BrokenBehavior> Broken { get; private set; } = [];

    /// <summary>Raised on the world dispatcher after the files or the trust change and the library is rebuilt.</summary>
    public event Action? Rebuilt;

    /// <summary>Whether the code may be loaded. Set by the session from the world's trust.</summary>
    public bool Trusted
    {
        get => _trusted;
        set
        {
            if (_trusted == value)
                return;
            _trusted = value;
            _library = null;
            Broken = [];
            Build();
            Rebuilt?.Invoke();
        }
    }

    /// <summary>Compiles a script against the library, saying why if shared code it may need isn't available.</summary>
    public CompileResult Compile<TGlobals>(string source, CancellationToken cancellationToken = default)
    {
        var result = _compiler.Compile<TGlobals>(source, cancellationToken, Library);
        return result.Succeeded || Unavailable is not { } reason
            ? result
            : result with { Diagnostics = result.Diagnostics.Insert(0, new ScriptDiagnostic(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, "OW0002", 1, 1, reason)) };
    }

    /// <summary>Why there is shared code but no library; null when all is well.</summary>
    public string? Unavailable
    {
        get
        {
            if (!_hasFiles)
                return Inherited?.Unavailable;
            if (_library is not null)
                return null;
            return !_trusted
                ? "Shared code isn't loaded until the world is trusted."
                : $"Shared code has errors, so it isn't available: {LastBuild.Diagnostics.FirstOrDefault(d => d.IsError)}";
        }
    }

    public string? Validate(ObjectSnapshot target, string slot, string source)
    {
        var result = Compile<BehaviorGlobals>(source);
        return result.Succeeded ? null : result.FormatErrors();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind != WorldChangeKind.CodeChanged)
            return;
        var previous = Library;
        _hasFiles = !Files.IsEmpty;
        if (!_hasFiles)
            _library = null;
        Build();
        Broken = LastBuild.Succeeded && _trusted ? FindBroken(previous, Library) : [];
        foreach (var broken in Broken)
            _world.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, Category,
                $"This change to shared code broke {broken.Where}:\n{broken.Errors}", _world.WorldId, broken.ObjectId);
        Rebuilt?.Invoke();
    }

    private void Build()
    {
        var files = Files;
        _hasFiles = !files.IsEmpty;
        if (!_trusted || files.IsEmpty)
        {
            LastBuild = LibraryResult.Empty;
            return;
        }
        LastBuild = _compiler.CompileLibrary(files);
        if (LastBuild.Succeeded)
            _library = LastBuild.Library;
        else
            _world.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Error, Category,
                $"Shared code has errors{(_library is null ? "" : "; the last good version is still in use")}:\n{LastBuild.FormatErrors()}", _world.WorldId);
    }

    /// <summary>Every behavior, in the world and in its apps, that compiles with <paramref name="before"/> but not <paramref name="after"/>.</summary>
    private ImmutableArray<BrokenBehavior> FindBroken(SharedLibrary? before, SharedLibrary? after)
    {
        if (before?.Hash == after?.Hash)
            return [];
        var snapshot = _world.CaptureSnapshot();
        var behaviors = snapshot.Objects.Values.SelectMany(o =>
            o.Behaviors.Select(b => (Id: o.Id, Where: $"{Name(o)}, {b.Key}", b.Value.Source)));
        // An app with code files of its own doesn't use these.
        var inApps = snapshot.Objects.Values
            .Where(o => o.App is { } app && app.World.Root.Code.IsEmpty)
            .SelectMany(a => a.App!.World.Objects.Values.SelectMany(o =>
                o.Behaviors.Select(b => (Id: a.Id, Where: $"{Name(a)} › {Name(o)}, {b.Key}", b.Value.Source))));

        var broken = ImmutableArray.CreateBuilder<BrokenBehavior>();
        foreach (var (id, where, source) in behaviors.Concat(inApps).OrderBy(b => b.Where, StringComparer.OrdinalIgnoreCase))
        {
            var now = _compiler.Compile<BehaviorGlobals>(source, library: after);
            if (!now.Succeeded && _compiler.Compile<BehaviorGlobals>(source, library: before).Succeeded)
                broken.Add(new BrokenBehavior(id, where, now.FormatErrors()));
        }
        return broken.ToImmutable();

        static string Name(ObjectSnapshot o) => o.Name ?? o.TypeKey;
    }

    public void Dispose() => _world.Changed -= OnWorldChanged;
}
