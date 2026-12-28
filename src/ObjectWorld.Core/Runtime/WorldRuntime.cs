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
    private static readonly AsyncLocal<object?> s_ambientOrigin = new();

    private readonly Queue<(WorldChange Change, object? Origin)> _pendingChanges = new();
    private readonly CancellationTokenSource _closing = new();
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
        _applier = new CommandApplier(registry, rootId, desktopId, TryGetActualBounds, () => FileLimits, () => _contents, () => Time.GetUtcNow());
    }

    /// <summary>This world's current alerts, pop-up messages and confirm questions (Spec 17 §6).</summary>
    public AlertCenter Alerts { get; } = new();

    /// <summary>Changes this world made to things outside it (Spec 19 §1).</summary>
    public ActivityLog Activity { get; } = new();

    /// <summary>The world's files and folders (Spec 41), as they are now. Safe from any thread.</summary>
    public Files.FileTree Files => _state.Files;

    /// <summary>
    /// Where the contents of the world's files are. The host sets the library's store before anything
    /// uses the world; until then they are only in memory. Setting it reads the objects that are links to files.
    /// </summary>
    public Files.IContentStore Contents
    {
        get => _contents;
        set
        {
            _contents = value;
            _state = _applier.LoadLinkedFiles(_state);
        }
    }

    private Files.IContentStore _contents = new Files.InMemoryContentStore();

    /// <summary>The clock for what the world itself records, e.g. when an object's file was written.</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>This computer's limits on the world's files; applied to every change from now on.</summary>
    public Files.WorldFileLimits FileLimits { get; set; } = Core.Files.WorldFileLimits.Default;

    /// <summary>The files the <c>Files</c> global, bindings and events use: this world's, or in an app those of the world it is in, as far as it may (Spec 41 §9).</summary>
    public Files.WorldFileAccess WorldFiles
    {
        get => _worldFiles ??= new Files.WorldFileAccess(this);
        set => _worldFiles = value;
    }

    private Files.WorldFileAccess? _worldFiles;

    /// <summary>Finds an item of the mounts this world or app declares by its reference; set by the scripting session, and only of use in a trusted world.</summary>
    public Func<string, Files.IFileItem?>? MountedFiles { get; set; }

    /// <summary>
    /// The file or folder of an <see cref="Files.IFileItem.Reference"/>: a path in the files this world or app may use, or an item of its own
    /// mounts (Spec 43, SDK 1.15). Null when it is gone, and for any other text: a path on the computer or a web address finds nothing. From
    /// any thread; for a mounted item it can take a moment.
    /// </summary>
    public Files.IFileItem? FindFile(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
            return null;
        if (reference[0] != '/')
            return MountedFiles?.Invoke(reference);
        try
        {
            Core.Files.WorldPath.Split(reference);
            return WorldFiles.Files.At(reference) is null ? null : new Core.Files.WorldFileItem(WorldFiles, reference);
        }
        catch (Core.Files.WorldFileException) { return null; }
    }

    /// <summary><see cref="FlushFiles"/> for a script's thread: waits until the owner has done it.</summary>
    internal void FlushFilesFromAnyThread(Files.FileId id)
    {
        if (FlushingFiles is null)
            return;
        if (_dispatcher.CheckAccess())
        {
            FlushFiles(id);
            return;
        }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try { FlushFiles(id); }
            finally { done.TrySetResult(); }
        });
        try { done.Task.Wait(_closing.Token); }
        catch (OperationCanceledException) { throw new WorldClosedException(); }
    }

    /// <summary>Asks open editors to write what was typed in a file, or in every file (null), and is not yet stored; true when the world is about to close.</summary>
    public event Action<Files.FileId?, bool>? FlushingFiles;

    /// <summary>Has editors write their typing now (Spec 41 §7): before a save, and before a script reads a file.</summary>
    public void FlushFiles(Files.FileId? id = null, bool closing = false) => FlushingFiles?.Invoke(id, closing);

    /// <summary>Creates an empty world containing only the fixed root and desktop objects.</summary>
    /// <param name="identity">Fixed IDs, for reproducible output such as sample worlds; random when omitted.</param>
    public static WorldRuntime CreateNew(
        IWorldDispatcher dispatcher,
        TypeRegistry? registry = null,
        HandleRegistry? handles = null,
        WorldRuntimeOptions? options = null,
        DiagnosticsLog? diagnostics = null,
        WorldIdentity? identity = null)
    {
        registry ??= BuiltInTypes.CreateRegistry();
        options ??= new WorldRuntimeOptions();
        identity ??= new WorldIdentity(Guid.NewGuid(), ObjectId.New(), ObjectId.New());
        var (worldId, rootId, desktopId) = identity;

        var root = NewSnapshot(registry.Get(TypeKeys.World), rootId, "World", parentId: null) with { Children = [desktopId] };
        var desktop = NewSnapshot(registry.Get(TypeKeys.Desktop), desktopId, "Desktop", rootId);
        var objects = ImmutableDictionary<ObjectId, ObjectSnapshot>.Empty.Add(rootId, root).Add(desktopId, desktop);

        return new WorldRuntime(
            worldId, rootId, desktopId, new WorldState(objects, Revision: 1, PersistentRevision: 1), dispatcher, registry,
            handles ?? HandleRegistry.CreateBuiltIn(), options,
            diagnostics ?? new DiagnosticsLog(options.DiagnosticsCapacity));
    }

    /// <summary>
    /// Rebuilds a world from a persisted snapshot, keeping its identity and revisions. The graph is
    /// validated first; no change events are published and no behavior runs while restoring.
    /// </summary>
    /// <param name="registry">Must include placeholder definitions for any unknown type keys in the snapshot.</param>
    /// <exception cref="InvalidWorldException">The graph violates an invariant.</exception>
    public static WorldRuntime Restore(
        WorldSnapshot snapshot,
        IWorldDispatcher dispatcher,
        TypeRegistry registry,
        HandleRegistry? handles = null,
        WorldRuntimeOptions? options = null,
        DiagnosticsLog? diagnostics = null)
    {
        var errors = WorldGraphValidator.Validate(snapshot, registry);
        if (errors.Count > 0)
            throw new InvalidWorldException(errors);

        options ??= new WorldRuntimeOptions();
        return new WorldRuntime(
            snapshot.WorldId, snapshot.RootId, snapshot.DesktopId,
            new WorldState(snapshot.Objects, snapshot.Revision, snapshot.Revision) { Files = snapshot.Files }, dispatcher, registry,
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

    /// <summary>Cancelled when the world is closed; background waits on the world should observe it.</summary>
    public CancellationToken Closing => _closing.Token;

    /// <summary>
    /// Optional gate for behavior source bound through handles (<see cref="ObjectHandle.SetBehavior"/>).
    /// The scripting layer installs a compiler here so invalid source never replaces a working behavior.
    /// </summary>
    public IBehaviorValidator? BehaviorValidator { get; set; }

    /// <summary>
    /// The origin tag of the command whose changes are being published, or null. Observers use it to
    /// attribute changes, e.g. to count how deep a chain of behavior-triggered events has gone.
    /// </summary>
    public object? CurrentOrigin { get; private set; }

    /// <summary>
    /// Tags commands issued by the current async flow through handles or <see cref="Invoke"/>
    /// with <paramref name="origin"/> until the returned scope is disposed.
    /// </summary>
    public static IDisposable BeginOrigin(object origin)
    {
        var previous = s_ambientOrigin.Value;
        s_ambientOrigin.Value = origin;
        return new OriginScope(previous);
    }

    private sealed class OriginScope(object? previous) : IDisposable
    {
        public void Dispose() => s_ambientOrigin.Value = previous;
    }

    /// <summary>World revision; increases by one for every command that changes state.</summary>
    public long Revision => _state.Revision;

    /// <summary>The last revision that changed saved state (ignores runtime-only properties). Drives dirty tracking.</summary>
    public long PersistentRevision => _state.PersistentRevision;

    /// <summary>Launches this world's apps (Spec 12); installed by the host. Null in app instances.</summary>
    public IAppLauncher? AppLauncher { get; set; }

    /// <summary>Creates and owns runtime companions; installed by the host for each world session.</summary>
    public IObjectRuntimeProvider? RuntimeProvider { get; set; }

    /// <summary>
    /// The live, non-persistent companion of an object (a connection, client or cache), created on
    /// first use. Safe from any thread.
    /// </summary>
    /// <exception cref="WorldException">The type has no runtime of type <typeparamref name="T"/>, or no host is installed.</exception>
    public T GetRuntime<T>(ObjectId id) where T : class
    {
        ThrowIfClosed();
        var provider = RuntimeProvider ?? throw new WorldException("No runtime host is installed for this world.");
        return provider.GetRuntime(id) as T
            ?? throw new WorldException($"Object {id} ({GetSnapshot(id).TypeKey}) has no runtime of type {typeof(T).Name}.");
    }

    /// <summary>The origin tag of the current async flow (see <see cref="BeginOrigin"/>), or null.</summary>
    public static object? AmbientOrigin => s_ambientOrigin.Value;

    public ObjectHandle Root => Get(RootId);
    public DesktopObject Desktop => (DesktopObject)Get(DesktopId);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<ObjectId, ActualBounds> _actualBounds = new();

    /// <summary>
    /// Records where the host laid an object out (Spec 9 §4): runtime-only, never saved and never a
    /// change to the world. Null forgets it, so the stored geometry applies again.
    /// </summary>
    public void SetActualBounds(ObjectId id, ActualBounds? bounds)
    {
        if (bounds is null)
            _actualBounds.TryRemove(id, out _);
        else
            _actualBounds[id] = bounds;
    }

    /// <summary>The bounds the host last laid the object out at, or null when it hasn't (or it isn't docked).</summary>
    public ActualBounds? TryGetActualBounds(ObjectId id) => _actualBounds.TryGetValue(id, out var b) ? b : null;

    private volatile DesktopActualSize? _desktopActualSize;

    /// <summary>
    /// The desktop's actual size as last laid out by the host (Spec 8 §3): runtime-only, never saved and
    /// never a change to the world. Null until the host has laid it out (or without a host).
    /// </summary>
    public DesktopActualSize? DesktopActualSize
    {
        get => _desktopActualSize;
        set => _desktopActualSize = value;
    }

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
        return new WorldSnapshot(WorldId, RootId, DesktopId, state.Revision, state.Objects) { PersistentRevision = state.PersistentRevision, Files = state.Files };
    }

    public ObjectSnapshot? TryGetSnapshot(ObjectId id) =>
        _state.Objects.TryGetValue(id, out var obj) ? obj : null;

    public ObjectSnapshot GetSnapshot(ObjectId id)
    {
        ThrowIfClosed();
        return TryGetSnapshot(id) ?? throw new ObjectNotFoundException($"Object {id} does not exist in this world.");
    }

    /// <summary>The names of all named objects.</summary>
    internal IEnumerable<string> ListObjectNames() =>
        _state.Objects.Values.Where(o => o.Name is not null).Select(o => o.Name!);

    public bool Contains(ObjectId id) => _state.Objects.ContainsKey(id);

    // ---- Mutation ----

    /// <summary>
    /// Validates and applies a command on the owner dispatcher, then publishes its changes.
    /// Rejected commands return a failure result and leave the world unchanged.
    /// </summary>
    /// <param name="origin">Optional tag exposed as <see cref="CurrentOrigin"/> while this command's changes are published.</param>
    public CommandResult Execute(WorldCommand command, object? origin = null)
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
            _pendingChanges.Enqueue((change, origin));
        PublishPendingChanges();
        return applied.Result;
    }

    /// <summary>
    /// Executes a command from any thread. On the owner it runs directly; elsewhere it is queued to
    /// the owner and the caller blocks until it has run. Safe for script threads, which the owner
    /// never waits on. Never call this from code the owner is synchronously waiting for.
    /// </summary>
    public CommandResult Invoke(WorldCommand command)
    {
        var origin = s_ambientOrigin.Value;
        if (_dispatcher.CheckAccess())
            return Execute(command, origin);

        var pending = SubmitAsync(command, origin);
        try
        {
            pending.Wait(_closing.Token);
        }
        catch (OperationCanceledException)
        {
            throw new WorldClosedException();
        }
        catch (AggregateException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
        }
        return pending.Result;
    }

    /// <summary>Invokes a command and throws <see cref="WorldCommandException"/> if it is rejected.</summary>
    public CommandResult InvokeOrThrow(WorldCommand command)
    {
        var result = Invoke(command);
        result.ThrowIfFailed();
        return result;
    }

    /// <summary>Executes a command and throws <see cref="WorldCommandException"/> if it is rejected.</summary>
    public CommandResult ExecuteOrThrow(WorldCommand command, object? origin = null)
    {
        var result = Execute(command, origin);
        result.ThrowIfFailed();
        return result;
    }

    /// <summary>
    /// Queues a command from any thread; it runs on the dispatcher. Fails immediately when the
    /// bounded queue is full or the world is closed.
    /// </summary>
    public Task<CommandResult> SubmitAsync(WorldCommand command, object? origin = null)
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
                completion.SetResult(Execute(command, origin));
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
            while (_pendingChanges.TryDequeue(out var pending))
            {
                var change = pending.Change;
                if (++delivered > _options.MaxChangesPerCascade)
                {
                    var dropped = _pendingChanges.Count + 1;
                    _pendingChanges.Clear();
                    Diagnostics.Log(DiagnosticSeverity.Error, Category,
                        $"Change cascade exceeded {_options.MaxChangesPerCascade} notifications; {dropped} notifications were not delivered. World state is intact, but views may be stale.",
                        WorldId, change.ObjectId);
                    break;
                }
                CurrentOrigin = pending.Origin;
                Notify(change);
            }
        }
        finally
        {
            CurrentOrigin = null;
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
        if (_closed)
            return;
        _closed = true;
        Changed = null;
        _closing.Cancel();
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

    public IReadOnlyList<ObjectHandle> FindAll([WorldObjectName] string name)
    {
        ThrowIfClosed();
        return [.. _state.Objects.Values.Where(o => o.Name == name).Select(o => Handles.Create(this, o))];
    }

    public ObjectHandle Find([WorldObjectName] string uniqueName)
    {
        var matches = FindAll(uniqueName);
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new ObjectNotFoundException($"No object is named '{uniqueName}'."),
            _ => throw new AmbiguousNameException(uniqueName, [.. matches.Select(m => m.Id)]),
        };
    }

    public T Find<T>([WorldObjectName] string uniqueName) where T : ObjectHandle =>
        Find(uniqueName) as T ?? throw new WorldException($"Object '{uniqueName}' is not a {typeof(T).Name}.");

    public ObjectHandle Create(string typeKey, string? name = null)
    {
        ThrowIfClosed();
        var result = InvokeOrThrow(new CreateObjectCommand(typeKey, name));
        return Get(result.ObjectId!.Value);
    }

    public T Create<T>(string? name = null) where T : ObjectHandle =>
        Handles.TryGetTypeKey(typeof(T), out var typeKey)
            ? (T)Create(typeKey, name)
            : throw new WorldException($"{typeof(T).Name} is not registered as a creatable handle type.");

    public ObjectHandle Create(string typeKey, string? name, ObjectHandle parent)
    {
        ThrowIfClosed();
        ArgumentNullException.ThrowIfNull(parent);
        var result = InvokeOrThrow(new CreateObjectCommand(typeKey, name, parent.Id));
        return Get(result.ObjectId!.Value);
    }

    public T Create<T>(string? name, ObjectHandle parent) where T : ObjectHandle =>
        Handles.TryGetTypeKey(typeof(T), out var typeKey)
            ? (T)Create(typeKey, name, parent)
            : throw new WorldException($"{typeof(T).Name} is not registered as a creatable handle type.");

    public ObjectHandle Clone(ObjectHandle source, string? name = null, ObjectHandle? parent = null)
    {
        ThrowIfClosed();
        ArgumentNullException.ThrowIfNull(source);
        var snapshot = CaptureSnapshot();
        if (!snapshot.Objects.ContainsKey(source.Id))
            throw new ObjectNotFoundException($"Object {source.Id} does not exist in this world.");
        if (source.Id == RootId || source.Id == DesktopId)
            throw new WorldException("The world root and desktop cannot be cloned.");

        var count = 0;
        void Count(ObjectId id)
        {
            count++;
            foreach (var child in snapshot.Objects[id].Children)
                Count(child);
        }
        Count(source.Id);
        if (count > SubtreeCopy.MaxCloneObjects)
            throw new WorldException($"A clone can make at most {SubtreeCopy.MaxCloneObjects} objects; this one has {count}.");
        if (snapshot.Objects.Count + count > SubtreeCopy.MaxWorldObjects)
            throw new WorldException($"A world can hold at most {SubtreeCopy.MaxWorldObjects} objects.");

        var parentId = parent?.Id ?? snapshot.Objects[source.Id].ParentId!.Value;
        if (!snapshot.Objects.TryGetValue(parentId, out var parentSnapshot))
            throw new ObjectNotFoundException($"Object {parentId} does not exist in this world.");
        var objects = SubtreeCopy.Build(this, snapshot, source.Id, parentId, new SubtreeCopyOptions
        {
            UniqueNames = true,
            EnableCode = true,
            RootVisible = true,
            RootName = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
        });
        var result = InvokeOrThrow(new RestoreObjectsCommand(objects, parentSnapshot.Children.Length));
        return Get(result.ObjectId!.Value);
    }

    public IReadOnlyList<ObjectHandle> ListObjects()
    {
        ThrowIfClosed();
        return [.. _state.Objects.Values.Select(o => Handles.Create(this, o))];
    }

    public void Delete(ObjectId id)
    {
        ThrowIfClosed();
        InvokeOrThrow(new DeleteCommand(id));
    }

    /// <summary>
    /// Binds behavior source after validating it with <see cref="BehaviorValidator"/>, if one is installed.
    /// On validation failure nothing is bound and the previous behavior remains active.
    /// </summary>
    public void BindBehavior(ObjectId target, string slot, string source)
    {
        ThrowIfClosed();
        var snapshot = GetSnapshot(target);
        if (!Types.Get(snapshot.TypeKey).HasSlot(slot))
            throw new WorldCommandException($"Type '{snapshot.TypeKey}' has no behavior slot '{slot}'.");
        if (BehaviorValidator?.Validate(snapshot, slot, source) is { } error)
            throw new BehaviorCompilationException(target, slot, error);
        InvokeOrThrow(new BindBehaviorCommand(target, slot, source));
    }

    internal WorldValue ToValue(object? value) => value switch
    {
        ObjectHandle handle => WorldValue.Of(handle.Id),
        _ => WorldValue.FromObject(value),
    };
}
