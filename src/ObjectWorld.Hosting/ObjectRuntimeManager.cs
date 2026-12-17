using System.Collections.Concurrent;
using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

public sealed record ExtensionServices(DiagnosticsLog Diagnostics, TimeProvider Time, ISecretStore Secrets) : IExtensionServices
{
    /// <summary>Supplies <see cref="IsTrusted"/>: the world is trusted and not in safe mode. Null means trusted.</summary>
    public Func<bool>? Trusted { get; init; }

    /// <summary>Supplies the open world's state database (Spec 32 §2); null in apps, so state doesn't cross the island.</summary>
    public Func<Scripting.IWorldState?>? StateProvider { get; init; }

    public bool IsTrusted => Trusted?.Invoke() ?? true;

    public event EventHandler? TrustChanged;

    /// <summary>The host calls this after trusting the world or switching safe mode.</summary>
    public void RaiseTrustChanged() => TrustChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Owns the runtime companions of one world (extensibility spec §4.3). Companions are created lazily
/// on first use, never during load, and disposed (with a bounded wait) when their object is deleted
/// or the world closes. Installs itself as the world's <see cref="WorldRuntime.RuntimeProvider"/>.
/// </summary>
public sealed class ObjectRuntimeManager : IObjectRuntimeProvider
{
    private const string Category = "runtime";

    private readonly WorldRuntime _world;
    private readonly ExtensionCatalog _catalog;
    private readonly IObjectEventSink _events;
    private readonly IExtensionServices _services;
    private readonly TimeSpan _disposeTimeout;
    private readonly ConcurrentDictionary<ObjectId, Lazy<IObjectRuntime?>> _runtimes = new();
    private volatile bool _shutDown;

    public ObjectRuntimeManager(
        WorldRuntime world, ExtensionCatalog catalog, IObjectEventSink events, IExtensionServices services, TimeSpan? disposeTimeout = null)
    {
        _world = world;
        _catalog = catalog;
        _events = events;
        _services = services;
        _disposeTimeout = disposeTimeout ?? TimeSpan.FromSeconds(2);
        _world.RuntimeProvider = this;
        _world.Changed += OnWorldChanged;
        foreach (var obj in _world.CaptureSnapshot().Objects.Values)
            Start(obj.Id);
    }

    private void Start(ObjectId id)
    {
        if (_shutDown || _world.IsClosed || _world.TryGetSnapshot(id) is not { } snapshot ||
            !_world.Types.TryGet(snapshot.TypeKey, out var type) || !type.StartsWithWorld)
            return;
        try
        {
            GetRuntime(id);
        }
        catch (WorldException)
        {
            // Already in diagnostics; asking for the runtime later tries again.
        }
    }

    /// <summary>Companions that have been created and not yet disposed.</summary>
    public int ActiveCount => _runtimes.Values.Count(l => l.IsValueCreated && l.Value is not null);

    public object? GetRuntime(ObjectId id)
    {
        if (_shutDown || _world.IsClosed)
            throw new WorldClosedException();
        var snapshot = _world.GetSnapshot(id);
        // Placeholders (missing extension, or saved by a newer version) never get live runtimes.
        if (_world.Types.Get(snapshot.TypeKey).IsPlaceholder || _catalog.RuntimeFactory(snapshot.TypeKey) is not { } factory)
            return null;

        var lazy = _runtimes.GetOrAdd(id, _ => new Lazy<IObjectRuntime?>(() => Create(id, snapshot.TypeKey, factory), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return lazy.Value;
        }
        catch
        {
            // Let the next call try again rather than caching the failure forever.
            _runtimes.TryRemove(new(id, lazy));
            throw;
        }
    }

    private IObjectRuntime Create(ObjectId id, string typeKey, Func<ObjectRuntimeContext, IObjectRuntime> factory)
    {
        try
        {
            return factory(new ObjectRuntimeContext(_world, id, _events, _services, _world.Closing));
        }
        catch (Exception ex)
        {
            _world.Diagnostics.Log(DiagnosticSeverity.Error, Category, $"The runtime for '{typeKey}' failed to start.", _world.WorldId, id, exception: ex);
            throw new WorldException($"The runtime for {typeKey} {id} failed to start: {ex.Message}");
        }
    }

    // On the dispatcher.
    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.Deleted)
        {
            if (_runtimes.TryRemove(change.ObjectId, out var removed) && removed.IsValueCreated && removed.Value is { } runtime)
                _ = DisposeOneAsync(change.ObjectId, runtime);
            return;
        }

        if (change.Kind == WorldChangeKind.Created)
        {
            Start(change.ObjectId);
            return;
        }

        if (change.Kind == WorldChangeKind.PropertiesChanged &&
            _runtimes.TryGetValue(change.ObjectId, out var lazy) && lazy.IsValueCreated && lazy.Value is { } live &&
            _world.TryGetSnapshot(change.ObjectId) is { } snapshot)
        {
            try
            {
                live.OnPropertiesChanged(snapshot, change.ChangedKeys);
            }
            catch (Exception ex)
            {
                _world.Diagnostics.Log(DiagnosticSeverity.Error, Category, "A runtime threw while handling a property change.", _world.WorldId, change.ObjectId, exception: ex);
            }
        }
    }

    private async Task<bool> DisposeOneAsync(ObjectId id, IObjectRuntime runtime)
    {
        try
        {
            await runtime.DisposeAsync().AsTask().WaitAsync(_disposeTimeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            _world.Diagnostics.Log(DiagnosticSeverity.Warning, Category, $"A runtime did not finish disposing within {_disposeTimeout.TotalSeconds:0.#} s.", _world.WorldId, id);
            return false;
        }
        catch (Exception ex)
        {
            _world.Diagnostics.Log(DiagnosticSeverity.Error, Category, "A runtime threw while disposing.", _world.WorldId, id, exception: ex);
            return false;
        }
    }

    /// <summary>
    /// Disposes every companion (each with a bounded wait) and stops creating new ones. Close the world
    /// first, so companions see <see cref="ObjectRuntimeContext.WorldClosing"/> cancelled.
    /// </summary>
    /// <returns>False if any companion failed or timed out while disposing.</returns>
    public async Task<bool> ShutdownAsync()
    {
        _shutDown = true;
        _world.Changed -= OnWorldChanged;
        if (ReferenceEquals(_world.RuntimeProvider, this))
            _world.RuntimeProvider = null;

        var live = _runtimes.Where(r => r.Value.IsValueCreated && r.Value.Value is not null).Select(r => (r.Key, Runtime: r.Value.Value!)).ToList();
        _runtimes.Clear();
        var results = await Task.WhenAll(live.Select(r => DisposeOneAsync(r.Key, r.Runtime))).ConfigureAwait(false);
        return results.All(ok => ok);
    }
}
