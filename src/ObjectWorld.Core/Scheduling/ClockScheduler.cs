using System.Collections.Concurrent;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Core.Scheduling;

/// <summary>
/// Host-owned source of Clock.Tick events. Timers are derived from clock objects' configuration and
/// are never persisted. Ticks are delivered on the world dispatcher with UTC timestamps; a clock never
/// has more than one tick waiting, so a slow dispatcher coalesces ticks instead of queuing them.
/// </summary>
public sealed class ClockScheduler : IDisposable
{
    private readonly WorldRuntime _world;
    private readonly TimeProvider _time;
    private readonly Dictionary<ObjectId, (ITimer Timer, long IntervalMs)> _timers = [];
    private readonly ConcurrentDictionary<ObjectId, bool> _tickPending = new();
    private bool _paused;
    private bool _disposed;

    public ClockScheduler(WorldRuntime world, TimeProvider? time = null)
    {
        _world = world;
        _time = time ?? TimeProvider.System;
        _world.Changed += OnWorldChanged;
        Reconcile();
    }

    /// <summary>Raised on the dispatcher for each delivered tick.</summary>
    public event Action<ObjectId, DateTimeOffset>? Ticked;

    /// <summary>Paused schedulers run no timers (used by safe mode).</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            Reconcile();
        }
    }

    public IReadOnlyCollection<ObjectId> ActiveClocks => _timers.Keys;

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        var relevant = change.Kind switch
        {
            WorldChangeKind.Created => _world.TryGetSnapshot(change.ObjectId)?.TypeKey == TypeKeys.Clock,
            WorldChangeKind.Deleted => _timers.ContainsKey(change.ObjectId),
            WorldChangeKind.PropertiesChanged => _timers.ContainsKey(change.ObjectId) ||
                _world.TryGetSnapshot(change.ObjectId)?.TypeKey == TypeKeys.Clock,
            _ => false,
        };
        if (relevant)
            Reconcile();
    }

    private void Reconcile()
    {
        if (_disposed)
            return;

        var wanted = new Dictionary<ObjectId, long>();
        if (!_paused && !_world.IsClosed)
        {
            foreach (var obj in _world.CaptureSnapshot().Objects.Values)
            {
                if (obj.TypeKey == TypeKeys.Clock && obj.GetProperty(PropertyKeys.Running).AsBool())
                    wanted[obj.Id] = obj.GetProperty(PropertyKeys.IntervalMs).AsInt();
            }
        }

        foreach (var (id, entry) in _timers.ToList())
        {
            if (!wanted.TryGetValue(id, out var interval) || interval != entry.IntervalMs)
            {
                entry.Timer.Dispose();
                _timers.Remove(id);
            }
        }

        foreach (var (id, interval) in wanted)
        {
            if (_timers.ContainsKey(id))
                continue;
            var period = TimeSpan.FromMilliseconds(interval);
            var timer = _time.CreateTimer(_ => OnTimer(id), null, period, period);
            _timers[id] = (timer, interval);
        }
    }

    // Runs on a timer thread.
    private void OnTimer(ObjectId id)
    {
        if (_disposed || !_tickPending.TryAdd(id, true))
            return;
        _world.Dispatcher.Post(() =>
        {
            _tickPending.TryRemove(id, out _);
            if (_disposed || _world.IsClosed || !_timers.ContainsKey(id))
                return;
            Ticked?.Invoke(id, _time.GetUtcNow());
        });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _world.Changed -= OnWorldChanged;
        foreach (var (timer, _) in _timers.Values)
            timer.Dispose();
        _timers.Clear();
        Ticked = null;
    }
}
