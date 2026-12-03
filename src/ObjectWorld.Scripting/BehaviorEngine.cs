using System.Collections.Concurrent;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting;

public sealed record BehaviorEngineOptions
{
    /// <summary>Maximum behavior-triggered hops (e.g. Changed → Changed → …) before an event is dropped.</summary>
    public int MaxChainDepth { get; init; } = 8;

    /// <summary>Consecutive runtime failures after which a slot is disabled.</summary>
    public int MaxConsecutiveFailures { get; init; } = 3;

    /// <summary>
    /// After this long the invocation's CancellationToken is signalled. This is a cooperative request,
    /// not a hard timeout: code that ignores the token keeps running.
    /// </summary>
    public TimeSpan CancelAfter { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// Turns object events into behavior invocations. Button.Click and Clock.Tick come from the host;
/// TextBox.Changed is derived from runtime text changes so scripted edits fire it too. Invocations run
/// one at a time on the <see cref="ScriptScheduler"/>, each with fresh globals.
/// </summary>
public sealed class BehaviorEngine : IDisposable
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
        _world.Changed += OnWorldChanged;
    }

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
    public void Raise(ObjectId source, string slot, string? text = null)
    {
        var depth = _world.CurrentOrigin is Invocation cause ? cause.Event.Depth + 1 : 0;
        Enqueue(new Invocation(source, new BehaviorEvent(slot, source, _time.GetUtcNow(), text, depth)));
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.PropertiesChanged &&
            change.ChangedKeys.Contains(PropertyKeys.Text) &&
            _world.TryGetSnapshot(change.ObjectId) is { TypeKey: TypeKeys.TextBox } textBox)
        {
            Raise(change.ObjectId, SlotNames.Changed, textBox.GetProperty(PropertyKeys.Text).AsString());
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

        var job = _scheduler.TryEnqueue($"{evt.Slot} on {Describe(target)}", ct => RunAsync(invocation, ct), _options.CancelAfter);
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

            var compiled = _compiler.Compile<BehaviorGlobals>(behavior.Source, cancellationToken);
            if (!compiled.Succeeded)
            {
                Log(DiagnosticSeverity.Error, invocation, $"Behavior does not compile and has been disabled:\n{compiled.FormatErrors()}");
                Disable(invocation);
                return;
            }

            var globals = new BehaviorGlobals(
                _world, _world.Get(target), evt,
                value => Log(DiagnosticSeverity.Info, invocation, $"Print: {value}"),
                cancellationToken);

            try
            {
                using (WorldRuntime.BeginOrigin(invocation))
                    await compiled.Runner!(globals, cancellationToken).ConfigureAwait(false);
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
    }

    /// <summary>Also serves as the origin tag for commands a behavior issues, so chain depth can be traced.</summary>
    private sealed record Invocation(ObjectId Target, BehaviorEvent Event);
}
