using System.Collections.Immutable;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>
/// Authoritative owner of one world instance. State is an immutable snapshot replaced on each
/// command, so reads are safe from any thread; mutations must run on the dispatcher.
/// </summary>
public sealed class WorldRuntime : IWorldRuntime
{
    private const string Category = "runtime";

    private readonly IWorldDispatcher _dispatcher;
    private readonly CommandApplier _applier;
    private readonly WorldRuntimeOptions _options;
    private readonly Queue<WorldChange> _pendingChanges = new();
    private volatile WorldState _state;
    private bool _applying;
    private bool _publishing;
    private int _queuedCommands;
    private volatile bool _closed;

    private WorldRuntime(
        Guid worldId,
        ObjectId rootId,
        ObjectId desktopId,
        WorldState state,
        IWorldDispatcher dispatcher,
        TypeRegistry registry,
        HandleRegistry handles,
        WorldRuntimeOptions options,
        DiagnosticsLog diagnostics)
    {
        WorldId = worldId;
        RootId = rootId;
        DesktopId = desktopId;
        _state = state;
        _dispatcher = dispatcher;
        Types = registry;
        Handles = handles;
        _options = options;
        Diagnostics = diagnostics;
        _applier = new CommandApplier(registry, rootId, desktopId);
    }

    /// <summary>Creates an empty world containing only the fixed root and desktop objects.</summary>
    public static WorldRuntime CreateNew(
        IWorldDispatcher dispatcher,
        TypeRegistry? registry = null,
        HandleRegistry? handles = null,
        WorldRuntimeOptions? options = null,
        DiagnosticsLog? diagnostics = null)
    {
        registry ??= BuiltInTypes.CreateRegistry();
        options ??= new WorldRuntimeOptions();
        var rootId = ObjectId.New();
        var desktopId = ObjectId.New();

        var root = NewSnapshot(registry.Get(TypeKeys.World), rootId, "World", parentId: null) with { Children = [desktopId] };
        var desktop = NewSnapshot(registry.Get(TypeKeys.Desktop), desktopId, "Desktop", rootId);
        var objects = ImmutableDictionary<ObjectId, ObjectSnapshot>.Empty.Add(rootId, root).Add(desktopId, desktop);

        return new WorldRuntime(
            Guid.NewGuid(), rootId, desktopId, new WorldState(objects, Revision: 1), dispatcher, registry,
            handles ?? HandleRegistry.CreateBuiltIn(), options,
            diagnostics ?? new DiagnosticsLog(options.DiagnosticsCapacity));
    }

    private static ObjectSnapshot NewSnapshot(ObjectTypeDefinition type, ObjectId id, string name, ObjectId? parentId) =>
        new(id, type.Key, name, parentId, [],
            type.Properties.ToImmutableSortedDictionary(p => p.Key, p => p.Value.DefaultValue, StringComparer.Ordinal),
            ImmutableSortedDictionary.Create<string, ObjectId>(StringComparer.Ordinal),
            ImmutableSortedDictionary.Create<string, BehaviorRecord>(StringComparer.Ordinal),
            Revision: 1);

    public Guid WorldId { get; }
    public ObjectId RootId { get; }
    public ObjectId DesktopId { get; }
    public TypeRegistry Types { get; }
    public HandleRegistry Handles { get; }
    public DiagnosticsLog Diagnostics { get; }
    public IWorldDispatcher Dispatcher => _dispatcher;
    public bool IsClosed => _closed;

    /// <summary>World revision; increases by one for every command that changes state.</summary>
    public long Revision => _state.Revision;

    public ObjectHandle Root => Get(RootId);
    public ObjectHandle Desktop => Get(DesktopId);

    /// <summary>
    /// Raised on the dispatcher after each change, in application order. Observer exceptions are
    /// logged and isolated. Observers may issue further commands; their changes are delivered after
    /// the current ones.
    /// </summary>
    public event EventHandler<WorldChange>? Changed;

    event EventHandler<WorldChange> IWorldRuntime.Changed
    {
        add => Changed += value;
        remove => Changed -= value;
    }

    // ---- Reads (any thread) ----

    public WorldSnapshot CaptureSnapshot()
    {
        var state = _state;
        return new WorldSnapshot(WorldId, RootId, DesktopId, state.Revision, state.Objects);
    }

    public ObjectSnapshot? TryGetSnapshot(ObjectId id) =>
        _state.Objects.TryGetValue(id, out var obj) ? obj : null;

    public ObjectSnapshot GetSnapshot(ObjectId id)
    {
        ThrowIfClosed();
        return TryGetSnapshot(id) ?? throw new ObjectNotFoundException($"Object {id} does not exist in this world.");
    }

    public bool Contains(ObjectId id) => _state.Objects.ContainsKey(id);

    // ---- Mutation ----

    /// <summary>
    /// Validates and applies a command on the owner dispatcher, then publishes its changes.
    /// Rejected commands return a failure result and leave the world unchanged.
    /// </summary>
    public CommandResult Execute(WorldCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("World mutations must run on the world dispatcher; use SubmitAsync from other threads.");
        if (_closed)
            return CommandResult.Failure("The world has been closed.");
        if (_applying)
            return CommandResult.Failure("Reentrant mutation rejected: a command is already being applied.");

        ApplyResult applied;
        _applying = true;
        try
        {
            applied = _applier.Apply(_state, command);
            _state = applied.State;
        }
        finally
        {
            _applying = false;
        }

        foreach (var change in applied.Changes)
            _pendingChanges.Enqueue(change);
        PublishPendingChanges();
        return applied.Result;
    }

    /// <summary>Executes a command and throws <see cref="WorldCommandException"/> if it is rejected.</summary>
    public CommandResult ExecuteOrThrow(WorldCommand command)
    {
        var result = Execute(command);
        result.ThrowIfFailed();
        return result;
    }

    /// <summary>
    /// Queues a command from any thread; it runs on the dispatcher. Fails immediately when the
    /// bounded queue is full or the world is closed.
    /// </summary>
    public Task<CommandResult> SubmitAsync(WorldCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_closed)
            return Task.FromResult(CommandResult.Failure("The world has been closed."));
        if (Interlocked.Increment(ref _queuedCommands) > _options.CommandQueueCapacity)
        {
            Interlocked.Decrement(ref _queuedCommands);
            return Task.FromResult(CommandResult.Failure($"Command queue is full ({_options.CommandQueueCapacity} pending)."));
        }

        var completion = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            Interlocked.Decrement(ref _queuedCommands);
            try
            {
                completion.SetResult(Execute(command));
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    public int QueuedCommandCount => Volatile.Read(ref _queuedCommands);

    private void PublishPendingChanges()
    {
        // Changes raised by observers are queued and delivered by the outermost publisher, preserving order.
        if (_publishing)
            return;

        _publishing = true;
        try
        {
            var delivered = 0;
            while (_pendingChanges.TryDequeue(out var change))
            {
                if (++delivered > _options.MaxChangesPerCascade)
                {
                    var dropped = _pendingChanges.Count + 1;
                    _pendingChanges.Clear();
                    Diagnostics.Log(DiagnosticSeverity.Error, Category,
                        $"Change cascade exceeded {_options.MaxChangesPerCascade} notifications; {dropped} notifications were not delivered. World state is intact, but views may be stale.",
                        WorldId, change.ObjectId);
                    break;
                }
                Notify(change);
            }
        }
        finally
        {
            _publishing = false;
        }
    }

    private void Notify(WorldChange change)
    {
        if (Changed is not { } handlers)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<WorldChange>>())
        {
            try
            {
                handler(this, change);
            }
            catch (Exception ex)
            {
                Diagnostics.Log(DiagnosticSeverity.Error, Category,
                    $"A change observer threw while handling {change.Kind}.", WorldId, change.ObjectId, exception: ex);
            }
        }
    }

    /// <summary>
    /// Closes this world instance: further commands fail and handles throw. Pending submitted
    /// commands complete with a failure when they run.
    /// </summary>
    public void Close()
    {
        _closed = true;
        Changed = null;
    }

    internal void ThrowIfClosed()
    {
        if (_closed)
            throw new WorldClosedException();
    }

    // ---- Handle API ----

    public ObjectHandle Get(ObjectId id) => Handles.Create(this, GetSnapshot(id));

    public T Get<T>(ObjectId id) where T : ObjectHandle =>
        Get(id) as T ?? throw new WorldException($"Object {id} is a '{GetSnapshot(id).TypeKey}', not a {typeof(T).Name}.");

    public IReadOnlyList<ObjectHandle> FindAll(string name)
    {
        ThrowIfClosed();
        return [.. _state.Objects.Values.Where(o => o.Name == name).Select(o => Handles.Create(this, o))];
    }

    public ObjectHandle Find(string uniqueName)
    {
        var matches = FindAll(uniqueName);
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ObjectNotFoundException($"No object is named '{uniqueName}'."),
            _ => throw new AmbiguousNameException(uniqueName, [.. matches.Select(m => m.Id)]),
        };
    }

    public T Find<T>(string uniqueName) where T : ObjectHandle =>
        Find(uniqueName) as T ?? throw new WorldException($"Object '{uniqueName}' is not a {typeof(T).Name}.");

    public ObjectHandle Create(string typeKey, string? name = null)
    {
        var result = ExecuteOrThrow(new CreateObjectCommand(typeKey, name));
        return Get(result.ObjectId!.Value);
    }

    public T Create<T>(string? name = null) where T : ObjectHandle =>
        Handles.TryGetTypeKey(typeof(T), out var typeKey)
            ? (T)Create(typeKey, name)
            : throw new WorldException($"{typeof(T).Name} is not registered as a creatable handle type.");

    public IReadOnlyList<ObjectHandle> ListObjects()
    {
        ThrowIfClosed();
        return [.. _state.Objects.Values.Select(o => Handles.Create(this, o))];
    }

    public void Delete(ObjectId id) => ExecuteOrThrow(new DeleteCommand(id));

    internal WorldValue ToValue(object? value) => value switch
    {
        ObjectHandle handle => WorldValue.Of(handle.Id),
        _ => WorldValue.FromObject(value),
    };
}
