using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting;

/// <summary>
/// Runs data sources on their own: once when enabled (world opened and trusted), again shortly after
/// their inputs change (<c>autoRun</c>), and on an interval (<c>refreshSec</c>). Applies to objects whose
/// type declares <see cref="DataSources.Capability"/> and the <see cref="DataSources.AutoRefreshProperties"/> or
/// <see cref="DataSources.LiveProperties"/>,
/// and whose runtime implements <see cref="IRefreshable"/>.
/// </summary>
/// <remarks>
/// The host enables it only for trusted worlds outside safe mode: an opened file must not be able to
/// make requests with the user's credentials until the user trusts it. Each object has at most one run
/// in flight; changes during a run queue one more. Runs happen off the dispatcher; failures are already
/// recorded by the runtime (<c>lastError</c>, Failed event) and are only logged here.
/// </remarks>
public sealed class DataRefreshScheduler : IDisposable
{
    private const string Category = "refresh";

    private readonly WorldRuntime _world;
    private readonly TimeProvider _time;
    private readonly TimeSpan _debounce;
    private readonly object _gate = new();
    private readonly Dictionary<ObjectId, Entry> _entries = [];
    private CancellationTokenSource _runs = new();
    private bool _enabled;
    private bool _disposed;

    private sealed class Entry
    {
        public ITimer? Interval;
        public long IntervalSec;
        public ITimer? Debounce;
        public bool Running;
        public bool RunAgain;
    }

    public DataRefreshScheduler(WorldRuntime world, TimeProvider? time = null, TimeSpan? debounce = null)
    {
        _world = world;
        _time = time ?? TimeProvider.System;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
        _world.Changed += OnWorldChanged;
    }

    /// <summary>Raised (on a worker thread) after each automatic run, with the error if it failed.</summary>
    public event Action<ObjectId, Exception?>? Ran;

    /// <summary>Off by default. Turning it on runs every auto-refreshing object once.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_disposed || _enabled == value)
                return;
            _enabled = value;
            if (value)
            {
                Reconcile();
                foreach (var obj in _world.CaptureSnapshot().Objects.Values)
                {
                    if (Settings(obj) is { } s && (s.AutoRun || s.IntervalSec > 0))
                        Trigger(obj.Id);
                }
            }
            else
            {
                StopAll();
            }
        }
    }

    /// <summary>Objects with an interval timer.</summary>
    public IReadOnlyCollection<ObjectId> Scheduled
    {
        get
        {
            lock (_gate)
                return [.. _entries.Where(e => e.Value.Interval is not null).Select(e => e.Key)];
        }
    }

    private (bool AutoRun, long IntervalSec)? Settings(ObjectSnapshot obj)
    {
        if (!_world.Types.TryGet(obj.TypeKey, out var type) || type.IsPlaceholder || !type.Capabilities.Contains(DataSources.Capability))
            return null;
        if (!obj.Properties.TryGetValue(DataSources.AutoRunProperty, out var autoRun))
            return null;
        // Live data sources have no interval.
        return (autoRun.AsBool(), obj.Properties.TryGetValue(DataSources.RefreshSecProperty, out var interval) ? interval.AsInt() : 0);
    }

    // On the dispatcher.
    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!_enabled || _disposed)
            return;

        if (change.Kind == WorldChangeKind.Deleted)
        {
            lock (_gate)
            {
                if (_entries.Remove(change.ObjectId, out var entry))
                    Stop(entry);
            }
            return;
        }

        if (_world.TryGetSnapshot(change.ObjectId) is not { } obj || Settings(obj) is not { } settings)
            return;

        if (change.Kind is WorldChangeKind.Created or WorldChangeKind.PropertiesChanged)
            Reconcile(obj, settings.IntervalSec);

        if (settings.AutoRun && IsInputChange(obj, change))
            Debounce(obj.Id);
    }

    /// <summary>
    /// Persisted properties and references are inputs. Runtime-only status (written by the run itself)
    /// is not, or every run would trigger the next.
    /// </summary>
    private bool IsInputChange(ObjectSnapshot obj, WorldChange change) => change.Kind switch
    {
        WorldChangeKind.ReferencesChanged => true,
        WorldChangeKind.PropertiesChanged => change.ChangedKeys.Any(key =>
            key != DataSources.RefreshSecProperty &&
            _world.Types.Get(obj.TypeKey).Properties.TryGetValue(key, out var p) && p.Persisted),
        _ => false,
    };

    private void Reconcile()
    {
        foreach (var obj in _world.CaptureSnapshot().Objects.Values)
        {
            if (Settings(obj) is { } s)
                Reconcile(obj, s.IntervalSec);
        }
    }

    private void Reconcile(ObjectSnapshot obj, long intervalSec)
    {
        lock (_gate)
        {
            var entry = EntryFor(obj.Id);
            if (entry.IntervalSec == intervalSec && (entry.Interval is not null) == (intervalSec > 0))
                return;
            entry.Interval?.Dispose();
            entry.Interval = null;
            entry.IntervalSec = intervalSec;
            if (intervalSec > 0)
            {
                var period = TimeSpan.FromSeconds(intervalSec);
                var id = obj.Id;
                entry.Interval = _time.CreateTimer(_ => Trigger(id), null, period, period);
            }
        }
    }

    private void Debounce(ObjectId id)
    {
        lock (_gate)
        {
            var entry = EntryFor(id);
            entry.Debounce?.Dispose();
            entry.Debounce = _time.CreateTimer(_ => Trigger(id), null, _debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private Entry EntryFor(ObjectId id)
    {
        if (!_entries.TryGetValue(id, out var entry))
            _entries[id] = entry = new Entry();
        return entry;
    }

    /// <summary>Starts a run now, or queues one if a run is in flight. Any thread.</summary>
    private void Trigger(ObjectId id)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (!_enabled || _disposed)
                return;
            var entry = EntryFor(id);
            if (entry.Running)
            {
                entry.RunAgain = true;
                return;
            }
            entry.Running = true;
            token = _runs.Token;
        }
        _ = Task.Run(() => RunAsync(id, token));
    }

    private async Task RunAsync(ObjectId id, CancellationToken token)
    {
        while (true)
        {
            Exception? error = null;
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _world.Closing);
                if (!_world.IsClosed && _world.Contains(id))
                    await _world.GetRuntime<IRefreshable>(id).RefreshAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || _world.IsClosed)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                error = ex;
                if (!_world.IsClosed)
                    _world.Diagnostics.Log(DiagnosticSeverity.Warning, Category, $"Automatic refresh failed: {ex.Message}", _world.WorldId, id);
            }

            try
            {
                Ran?.Invoke(id, error);
            }
            catch (Exception ex)
            {
                _world.Diagnostics.Log(DiagnosticSeverity.Error, Category, "A refresh listener threw.", _world.WorldId, id, exception: ex);
            }

            lock (_gate)
            {
                if (!_entries.TryGetValue(id, out var entry))
                    return;
                if (!entry.RunAgain || !_enabled || _disposed || token.IsCancellationRequested)
                {
                    entry.Running = false;
                    entry.RunAgain = false;
                    return;
                }
                entry.RunAgain = false;
            }
        }

        lock (_gate)
        {
            if (_entries.TryGetValue(id, out var entry))
                entry.Running = entry.RunAgain = false;
        }
    }

    private void StopAll()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values)
                Stop(entry);
            _entries.Clear();
            _runs.Cancel();
            _runs.Dispose();
            _runs = new CancellationTokenSource();
        }
    }

    private static void Stop(Entry entry)
    {
        entry.Interval?.Dispose();
        entry.Debounce?.Dispose();
        entry.Interval = entry.Debounce = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _world.Changed -= OnWorldChanged;
        StopAll();
        _disposed = true;
        Ran = null;
    }
}
