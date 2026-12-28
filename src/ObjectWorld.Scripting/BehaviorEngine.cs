using System.Collections.Concurrent;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

public sealed record BehaviorEngineOptions
{
    /// <summary>Maximum behavior-triggered hops (e.g. Changed → Changed → …) before an event is dropped.</summary>
    public int MaxChainDepth { get; init; } = 8;

    /// <summary>Consecutive runtime failures after which a slot is disabled.</summary>
    public int MaxConsecutiveFailures { get; init; } = 3;

    /// <summary>
    /// After this long, counted from when the behavior body starts (not while queued or compiling), the
    /// invocation's CancellationToken is signalled. This is a cooperative request,
    /// not a hard timeout: code that ignores the token keeps running.
    /// </summary>
    public TimeSpan CancelAfter { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Turns object events into behavior invocations. Button.Click and Clock.Tick come from the host;
/// TextBox.Changed is derived from runtime text changes so scripted edits fire it too. Invocations run
/// one at a time on the <see cref="ScriptScheduler"/>, each with fresh globals.
/// </summary>
public sealed class BehaviorEngine : IObjectEventSink, IDisposable
{
    private const string Category = "behavior";

    private readonly WorldRuntime _world;
    private readonly ScriptCompiler _compiler;
    private readonly ScriptScheduler _scheduler;
    private readonly BehaviorEngineOptions _options;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<ObjectId, bool> _ticksInFlight = new();
    private readonly ConcurrentDictionary<(ObjectId, string), (string Source, int Failures)> _failures = new();
    private volatile bool _enabled = true;
    private int _completed;

    public BehaviorEngine(WorldRuntime world, ScriptCompiler compiler, ScriptScheduler scheduler, BehaviorEngineOptions? options = null, TimeProvider? time = null)
    {
        _world = world;
        _compiler = compiler;
        _scheduler = scheduler;
        _options = options ?? new BehaviorEngineOptions();
        _time = time ?? TimeProvider.System;
        foreach (var existing in _world.CaptureSnapshot().Objects.Values)
            if (_world.Types.TryGet(existing.TypeKey, out var type) && type.DescribeChange is not null)
                _seen[existing.Id] = existing;
        _world.Changed += OnWorldChanged;
        _worldFiles = _world.WorldFiles;
        _worldFiles.Changed += OnFilesChanged;
    }

    // Objects whose type describes its changes (Spreadsheet): the snapshot last seen, and the changes waiting for the next batch.
    private readonly Dictionary<ObjectId, ObjectSnapshot> _seen = [];
    private readonly Dictionary<ObjectId, PendingChanges> _pending = [];
    private static readonly TimeSpan ChangeBatch = TimeSpan.FromMilliseconds(100);

    private sealed class PendingChanges
    {
        public List<WorldValue> Items { get; } = [];
        public object? Cause { get; set; }
        public ITimer? Timer { get; set; }
    }

    private void TrackDescribedChange(WorldChange change)
    {
        if (change.Kind == WorldChangeKind.Deleted)
        {
            _seen.Remove(change.ObjectId);
            return;
        }
        if (change.Kind is not (WorldChangeKind.Created or WorldChangeKind.PropertiesChanged) ||
            _world.TryGetSnapshot(change.ObjectId) is not { } current ||
            !_world.Types.TryGet(current.TypeKey, out var type) || type.DescribeChange is not { } describe)
            return;
        _seen.TryGetValue(change.ObjectId, out var previous);
        _seen[change.ObjectId] = current;
        if (change.Kind == WorldChangeKind.Created || !type.HasSlot(SlotNames.Changed) ||
            describe(previous, current) is not { } entry)
            return;
        var by = WorldRuntime.AmbientOrigin ?? _world.CurrentOrigin;
        var item = new MapValue(new Dictionary<string, WorldValue>(entry.Entries) { ["by"] = WorldValue.Of(by is null ? "user" : "script") });
        if (!_pending.TryGetValue(change.ObjectId, out var pending))
            _pending[change.ObjectId] = pending = new PendingChanges();
        pending.Items.Add(item);
        pending.Cause = by;
        pending.Timer ??= _time.CreateTimer(_ => _world.Dispatcher.Post(() => FlushChanges(change.ObjectId)), null, ChangeBatch, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Files changed: one <c>FilesChanged</c> on the world for what happens within 100 ms (Spec 41 §9). A handler's own writes count as its chain, which has an end.</summary>
    private void OnFilesChanged(System.Collections.Immutable.ImmutableArray<Core.Files.FileChange> changes, object? by)
    {
        if (changes.Length == 0 || _world.IsClosed)
            return;
        _files ??= new PendingChanges();
        _files.Items.AddRange(changes.Select(c =>
        {
            var item = new Dictionary<string, WorldValue>
            {
                ["path"] = WorldValue.Of(c.Path),
                ["change"] = WorldValue.Of(c.Kind.ToString().ToLowerInvariant()),
                ["isFolder"] = WorldValue.Of(c.IsFolder),
                ["by"] = WorldValue.Of(by is null ? "user" : "script"),
            };
            if (c.OldPath is { } old)
                item["oldPath"] = WorldValue.Of(old);
            return new MapValue(item);
        }));
        _files.Cause = by ?? _files.Cause;
        _files.Timer ??= _time.CreateTimer(_ => _world.Dispatcher.Post(FlushFiles), null, ChangeBatch, Timeout.InfiniteTimeSpan);
    }

    private readonly Core.Files.WorldFileAccess _worldFiles;
    private PendingChanges? _files;

    private void FlushFiles()
    {
        if (_files is not { } pending)
            return;
        _files = null;
        pending.Timer?.Dispose();
        if (_world.IsClosed || pending.Items.Count == 0)
            return;
        var data = new Dictionary<string, WorldValue>(((MapValue)pending.Items[0]).Entries) { ["changes"] = new ListValue(pending.Items.Take(100)), ["count"] = WorldValue.Of((long)pending.Items.Count) };
        RaiseCore(_world.RootId, SlotNames.FilesChanged, null, new MapValue(data), pending.Cause);
    }

    private void FlushChanges(ObjectId id)
    {
        if (!_pending.Remove(id, out var pending))
            return;
        pending.Timer?.Dispose();
        if (_world.IsClosed || pending.Items.Count == 0)
            return;
        var first = ((MapValue)pending.Items[0]).Entries;
        var data = new Dictionary<string, WorldValue>(first) { ["changes"] = new ListValue(pending.Items.Take(100)), ["count"] = WorldValue.Of((long)pending.Items.Count) };
        RaiseCore(id, SlotNames.Changed, null, new MapValue(data), pending.Cause);
    }

    /// <summary>The <c>Secrets</c> global for behaviors.</summary>
    public ScriptSecrets? Secrets { get; set; }

    /// <summary>The <c>App</c> global for behaviors, when the world is an app.</summary>
    public ScriptApp? App { get; set; }

    /// <summary>The <c>Help</c> global for behaviors.</summary>
    public ScriptHelp? Help { get; set; }

    /// <summary>This world's connection to the message bus; none until the host sets it.</summary>
    public BusPort? Bus { get; set; }

    /// <summary>The mounts of this world or app; none until the host sets them.</summary>
    public MountPort? Mounts { get; set; }

    /// <summary>Makes the <c>State</c> global for an object's scope; none until the host sets it.</summary>
    public Func<string, ScriptState>? StateFor { get; set; }

    /// <summary>Whether scripts may change documents (Spec 34): the world is trusted. Set by the session.</summary>
    public Func<bool>? DocsTrusted { get; set; }

    /// <summary>The shared code behaviors compile against.</summary>
    public SharedCode? SharedCode { get; set; }

    /// <summary>When false (untrusted world or safe mode), no authored behavior runs.</summary>
    public bool ExecutionEnabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    /// <summary>Invocations that have finished, successfully or not. Useful for tests and status display.</summary>
    public int CompletedInvocations => Volatile.Read(ref _completed);

    /// <summary>Raised on the worker after each invocation finishes.</summary>
    public event Action<BehaviorEvent>? InvocationCompleted;

    /// <summary>Raises a slot on an object. Call on the world dispatcher.</summary>
    public void Raise(ObjectId source, string slot, string? text = null) =>
        RaiseCore(source, slot, text, null, _world.CurrentOrigin);

    /// <summary>
    /// Raises a slot whose behavior may cancel what is about to happen (<see cref="BehaviorEvent.Cancel"/>),
    /// and completes with that answer once the behavior has run: false when no enabled behavior is
    /// bound or behaviors are off. Call on the world dispatcher.
    /// </summary>
    public Task<bool> RaiseCancellableAsync(ObjectId source, string slot, WorldValue? data = null)
    {
        if (!_enabled || _world.IsClosed || _world.TryGetSnapshot(source)?.Behaviors.TryGetValue(slot, out var behavior) != true || !behavior!.Enabled)
            return Task.FromResult(false);
        var evt = new BehaviorEvent(slot, source, _time.GetUtcNow(), null, 0, data);
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(BehaviorEvent finished)
        {
            if (!ReferenceEquals(finished, evt))
                return;
            InvocationCompleted -= Done;
            answer.TrySetResult(finished.Cancel);
        }
        InvocationCompleted += Done;
        Enqueue(new Invocation(source, evt));
        return answer.Task;
    }

    /// <summary>The thread-safe sink extensions' runtime companions raise events through.</summary>
    public IObjectEventSink Events => this;

    void IObjectEventSink.Raise(ObjectId source, string slot, WorldValue? data)
    {
        // Capture the caller's flow origin now: a runtime method called from a behavior counts as a hop.
        var cause = WorldRuntime.AmbientOrigin;
        if (_world.Dispatcher.CheckAccess())
            RaiseCore(source, slot, null, data, cause ?? _world.CurrentOrigin);
        else
            _world.Dispatcher.Post(() => RaiseCore(source, slot, null, data, cause));
    }

    private void RaiseCore(ObjectId source, string slot, string? text, WorldValue? data, object? cause)
    {
        if (_world.IsClosed)
            return;
        if (_world.TryGetSnapshot(source) is { } obj && !_world.Types.Get(obj.TypeKey).HasSlot(slot))
        {
            _world.Diagnostics.Log(DiagnosticSeverity.Warning, Category, $"Ignored event '{slot}': type '{obj.TypeKey}' does not declare that slot.", _world.WorldId, source, slot);
            return;
        }
        text ??= (data as StringValue)?.Value; // text-valued events (a committed text box) also fill Event.Text
        var depth = cause is Invocation parent ? parent.Event.Depth + 1 : 0;
        Enqueue(new Invocation(source, new BehaviorEvent(slot, source, _time.GetUtcNow(), text, depth, data)));
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        TrackDescribedChange(change);
        if (change.Kind == WorldChangeKind.PropertiesChanged &&
            change.ChangedKeys.Contains(PropertyKeys.Value) &&
            _world.TryGetSnapshot(change.ObjectId) is { TypeKey: TypeKeys.Variable } variable)
        {
            // A Variable's value (Spec 13 §4) fires Changed however it was changed.
            var data = VariableValues.ToEventData(variable.GetProperty(PropertyKeys.Kind).AsString(), variable.GetProperty(PropertyKeys.Value).AsString());
            RaiseCore(change.ObjectId, SlotNames.Changed, null, data, _world.CurrentOrigin);
        }
        else if (change.Kind == WorldChangeKind.PropertiesChanged &&
            change.ChangedKeys.Contains(PropertyKeys.Text) &&
            _world.TryGetSnapshot(change.ObjectId) is { TypeKey: TypeKeys.TextBox } textBox &&
            string.Equals(textBox.GetProperty(PropertyKeys.ChangeOn).AsString(), TextChangeModes.Keystroke, StringComparison.OrdinalIgnoreCase))
        {
            // Keystroke text boxes (worlds from before Spec 2) fire on every change, scripted or typed.
            // Commit text boxes are raised by their view when the user commits, like other input controls.
            var text = textBox.GetProperty(PropertyKeys.Text).AsString();
            RaiseCore(change.ObjectId, SlotNames.Changed, text, WorldValue.Of(text), _world.CurrentOrigin);
        }
    }

    private void Enqueue(Invocation invocation)
    {
        var (target, evt) = (invocation.Target, invocation.Event);
        if (!_enabled || _world.IsClosed)
            return;
        if (_world.TryGetSnapshot(target)?.Behaviors.TryGetValue(evt.Slot, out var behavior) != true || !behavior!.Enabled)
            return;

        if (evt.Depth > _options.MaxChainDepth)
        {
            Log(DiagnosticSeverity.Warning, invocation,
                $"Event chain exceeded {_options.MaxChainDepth} behavior-triggered hops; {evt.Slot} was not run. Check for behaviors that trigger each other.");
            return;
        }

        // At most one tick per clock is queued or running; extra ticks are coalesced away.
        var isTick = evt.Slot == SlotNames.Tick;
        if (isTick && !_ticksInFlight.TryAdd(target, true))
            return;

        // The CancelAfter budget starts when the body runs (see RunAsync), so a cold compile or a busy queue can't eat it.
        var job = _scheduler.TryEnqueue($"{evt.Slot} on {Describe(target)}", ct => RunAsync(invocation, ct));
        if (job is null)
        {
            if (isTick)
                _ticksInFlight.TryRemove(target, out _);
            Log(DiagnosticSeverity.Warning, invocation,
                $"Script queue is full ({_scheduler.Capacity}) or stopped; {evt.Slot} was dropped.");
        }
    }

    // Runs on the script worker.
    private async Task RunAsync(Invocation invocation, CancellationToken cancellationToken)
    {
        var (target, evt) = (invocation.Target, invocation.Event);
        try
        {
            // Read the source at run time, so an edit applies to the next invocation.
            if (!_enabled || _world.IsClosed ||
                _world.TryGetSnapshot(target) is not { } snapshot ||
                !snapshot.Behaviors.TryGetValue(evt.Slot, out var behavior) || !behavior.Enabled)
                return;

            // Compile on the pool (cached after the first time); the behavior body then runs on the script thread.
            var source = behavior.Source;
            var shared = SharedCode;
            var compiled = await Task.Run(() => shared is null
                ? _compiler.Compile<BehaviorGlobals>(source, cancellationToken)
                : shared.Compile<BehaviorGlobals>(source, cancellationToken), cancellationToken);
            if (!compiled.Succeeded && shared?.Unavailable is not null)
            {
                // The behavior may be fine; it stays enabled for when the shared code is fixed.
                Log(DiagnosticSeverity.Error, invocation, $"Behavior does not compile:\n{compiled.FormatErrors()}");
                return;
            }
            if (!compiled.Succeeded)
            {
                Log(DiagnosticSeverity.Error, invocation, $"Behavior does not compile and has been disabled:\n{compiled.FormatErrors()}");
                Disable(invocation);
                return;
            }

            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(_options.CancelAfter);
            var globals = new BehaviorGlobals(
                _world, _world.Get(target), evt,
                value => Log(DiagnosticSeverity.Info, invocation, $"Print: {value}"),
                budget.Token, Secrets, Help, App,
                new ScriptBus(Bus, $"{target}/{evt.Slot}", evt.Depth),
                StateFor?.Invoke(ScriptState.ObjectScope(target)),
                new ScriptDocs(_world, DocsTrusted),
                new ScriptSheets(_world),
                new ScriptFiles(() => _world.WorldFiles, DocsTrusted),
                new ScriptMounts(Mounts, $"{target}/{evt.Slot}"));

            try
            {
                AlertCenter.OnUserWait(waiting => budget.CancelAfter(waiting ? Timeout.InfiniteTimeSpan : _options.CancelAfter));
                using (WorldRuntime.BeginOrigin(invocation))
                    await compiled.Runner!(globals, budget.Token).ConfigureAwait(false);
                _failures.TryRemove((target, evt.Slot), out _);
            }
            catch (Exception ex) when (!_world.IsClosed)
            {
                RecordFailure(invocation, behavior.Source, ex);
            }
        }
        catch (Exception ex) when (ex is WorldClosedException || _world.IsClosed)
        {
            // The world closed under the script; its writes were rejected, nothing more to do.
        }
        finally
        {
            if (evt.Slot == SlotNames.Tick)
                _ticksInFlight.TryRemove(target, out _);
            Interlocked.Increment(ref _completed);
            try { InvocationCompleted?.Invoke(evt); } catch { }
        }
    }

    private void RecordFailure(Invocation invocation, string source, Exception ex)
    {
        var key = (invocation.Target, invocation.Event.Slot);
        var entry = _failures.AddOrUpdate(key,
            _ => (source, 1),
            (_, existing) => existing.Source == source ? (source, existing.Failures + 1) : (source, 1));

        var cancelled = ex is OperationCanceledException;
        Log(DiagnosticSeverity.Error, invocation,
            cancelled ? "Behavior was cancelled." : $"Behavior threw (failure {entry.Failures} of {_options.MaxConsecutiveFailures}).",
            ex);

        if (entry.Failures >= _options.MaxConsecutiveFailures)
        {
            Log(DiagnosticSeverity.Error, invocation, $"Behavior failed {entry.Failures} times in a row and has been disabled. Fix it and re-enable the slot.");
            _failures.TryRemove(key, out _);
            Disable(invocation);
        }
    }

    private void Disable(Invocation invocation)
    {
        try
        {
            _world.Invoke(new SetBehaviorEnabledCommand(invocation.Target, invocation.Event.Slot, false));
        }
        catch (WorldClosedException)
        {
        }
    }

    private void Log(DiagnosticSeverity severity, Invocation invocation, string message, Exception? exception = null) =>
        _world.Diagnostics.Log(severity, Category, message, _world.WorldId, invocation.Target, invocation.Event.Slot, exception);

    private string Describe(ObjectId id) =>
        _world.TryGetSnapshot(id) is { } obj ? obj.Name ?? obj.TypeKey : id.ToString();

    public void Dispose()
    {
        _enabled = false;
        _world.Changed -= OnWorldChanged;
        _worldFiles.Changed -= OnFilesChanged;
        foreach (var pending in _pending.Values)
            pending.Timer?.Dispose();
    }

    /// <summary>Also serves as the origin tag for commands a behavior issues, so chain depth can be traced.</summary>
    private sealed record Invocation(ObjectId Target, BehaviorEvent Event);
}
