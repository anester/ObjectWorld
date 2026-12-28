using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting;

/// <summary>What instances share with the host world: the compiler, extensions, secrets and policy.</summary>
public sealed record AppHostServices(ScriptCompiler Compiler)
{
    public ExtensionCatalog? Catalog { get; init; }
    public ISecretStore Secrets { get; init; } = new InMemorySecretStore();
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Whether the host world is trusted; instances follow it (Spec 12 §7).</summary>
    public Func<bool> Trusted { get; init; } = () => true;

    public Func<bool> SafeMode { get; init; } = () => false;

    /// <summary>Masks secret values in instances' diagnostics.</summary>
    public Func<string, string>? Redact { get; init; }

    /// <summary>The <c>Help</c> global of instances' scripts.</summary>
    public ScriptHelp? Help { get; init; }

    /// <summary>The host world's shared code, which apps without code files of their own use (Spec 13 §5).</summary>
    public Func<SharedCode?> SharedCode { get; init; } = () => null;

    /// <summary>The host world's message bus (Spec 14), which instances connect to.</summary>
    public Func<MessageBus?> Bus { get; init; } = () => null;

    /// <summary>
    /// The names of an app's required mounts that have no folder on this computer now (Spec 42 §5). It may look at the disk, and is called
    /// on any thread.
    /// </summary>
    public Func<ObjectId, IReadOnlyList<string>> MissingMounts { get; init; } = _ => [];

    /// <summary>The mounts an App object declares, for one instance (Spec 42 §6); the instance ends them.</summary>
    public Func<ObjectId, Core.Mounts.IMountProvider?> Mounts { get; init; } = _ => null;

    /// <summary>Called for each new instance's world before its scripts run, to show its pop-ups and questions.</summary>
    public Action<WorldRuntime>? Connect { get; init; }
}

/// <summary>
/// One running copy of an app: its own world restored from the app document, with its own scripting
/// session, runtime companions, clocks and data refresh. Nothing in it can reach the host world.
/// </summary>
public sealed class AppInstance : IScriptAppWindow
{
    private readonly ExtensionServices _services;
    private readonly AppHostServices _shared;
    private volatile bool _shutDown;
    private volatile string _title;

    internal AppInstance(ObjectId appId, AppDocument document, WorldRuntime world, string title, AppHostServices shared)
    {
        AppId = appId;
        Document = document;
        World = world;
        _title = title;
        _shared = shared;
        if (shared.Redact is { } redact)
            world.Diagnostics.Redactor = redact;
        shared.Connect?.Invoke(world);
        Session = new ScriptingSession(world, shared.Compiler, shared.Trusted(), shared.Time, secrets: shared.Secrets)
        {
            SafeMode = shared.SafeMode(),
            Help = shared.Help,
        };
        var own = new Core.Files.WorldFileAccess(world);
        Session.SharedCode.Inherited = shared.SharedCode();
        Session.App = new ScriptApp(this, shared.Bus() is { } bus ? new ScriptStore(bus.Store, ScriptStore.AppScope(appId)) : null) { Files = new ScriptFiles(() => own, () => Session.Trusted) };
        Session.Mounts = shared.Mounts(appId);
        Session.Bus = shared.Bus()?.Connect(Session, new BusSender(Id, title));
        _services = new ExtensionServices(world.Diagnostics, shared.Time, shared.Secrets) { Trusted = () => Session.Trusted && !Session.SafeMode };
        if (shared.Catalog is { } catalog)
        {
            Runtimes = new ObjectRuntimeManager(world, catalog, Session.Behaviors.Events, _services);
            Refresh = new DataRefreshScheduler(world, shared.Time) { Enabled = shared.Trusted() && !shared.SafeMode() };
        }
    }

    /// <summary>The instance's ID, which is also its world's.</summary>
    public Guid Id => World.WorldId;

    /// <summary>The App object in the host world it was launched from.</summary>
    public ObjectId AppId { get; }

    /// <summary>The app document it was launched from; later edits don't change a running instance.</summary>
    public AppDocument Document { get; }

    public WorldRuntime World { get; }
    public ScriptingSession Session { get; }
    public ObjectRuntimeManager? Runtimes { get; }
    public DataRefreshScheduler? Refresh { get; }

    /// <summary>The instance window's title: the app's, unless its script sets <c>App.Title</c>.</summary>
    public string Title => _title;

    public bool IsClosed => _shutDown;

    /// <summary>Raised on the dispatcher.</summary>
    public event EventHandler? TitleChanged;

    /// <summary>The app's script asked to minimize or maximize its window; the value is a window state. On the dispatcher.</summary>
    public event EventHandler<string>? WindowStateRequested;

    /// <summary>Set by the AppHost: asks the instance to close.</summary>
    internal Action? CloseRequested { get; set; }

    Guid IScriptAppWindow.InstanceId => Id;

    string IScriptAppWindow.Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value;
            World.Dispatcher.Post(() => TitleChanged?.Invoke(this, EventArgs.Empty));
        }
    }

    void IScriptAppWindow.Close() => CloseRequested?.Invoke();

    void IScriptAppWindow.Minimize() => RequestState(WindowStates.Minimized);

    void IScriptAppWindow.Maximize() => RequestState(WindowStates.Maximized);

    private void RequestState(string state) => World.Dispatcher.Post(() =>
    {
        if (!_shutDown)
            WindowStateRequested?.Invoke(this, state);
    });

    internal void ApplyPolicy()
    {
        Session.Trusted = _shared.Trusted();
        Session.SafeMode = _shared.SafeMode();
        if (Refresh is { } refresh)
            refresh.Enabled = Session.Trusted && !Session.SafeMode;
        _services.RaiseTrustChanged();
        PolicyChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Trust or safe mode may have changed. On the dispatcher.</summary>
    public event EventHandler? PolicyChanged;

    /// <summary>Closes the world first, so blocked scripts are released, then stops everything it runs.</summary>
    internal bool Shutdown(TimeSpan timeout)
    {
        if (_shutDown)
            return true;
        _shutDown = true;
        World.Close();
        Refresh?.Dispose();
        var stopped = Session.Shutdown(timeout);
        var disposed = Runtimes?.ShutdownAsync().GetAwaiter().GetResult() ?? true;
        return stopped && disposed;
    }
}

/// <summary>
/// Owns a host world's app instances (Spec 12 §8): launching, closing, limits, and closing them all
/// when the host world closes. Installs itself as the host's <see cref="WorldRuntime.AppLauncher"/>.
/// Its members are for the dispatcher thread, except the <see cref="IAppLauncher"/> ones.
/// </summary>
public sealed class AppHost : IAppLauncher, IDisposable
{
    /// <summary>At most this many instances per host world, whatever the apps allow.</summary>
    public const int MaxTotalInstances = 32;

    private const string Category = "apps";
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly WorldRuntime _host;
    private readonly AppHostServices _services;
    private readonly IObjectEventSink _hostEvents;
    private readonly List<AppInstance> _instances = [];
    private readonly HashSet<AppInstance> _closing = [];
    private volatile IReadOnlyList<AppInstance> _snapshot = [];
    private bool _disposed;

    /// <param name="hostEvents">Where the host's Launched and InstanceClosed slots are raised.</param>
    public AppHost(WorldRuntime host, AppHostServices services, IObjectEventSink hostEvents)
    {
        _host = host;
        _services = services;
        _hostEvents = hostEvents;
        _host.AppLauncher = this;
        _host.Changed += OnHostChanged;
    }

    /// <summary>The running instances, oldest first.</summary>
    public IReadOnlyList<AppInstance> All => _snapshot;

    /// <summary>A new instance is running; the UI opens its window.</summary>
    public event EventHandler<AppInstance>? Launched;

    /// <summary>An instance has been closed and shut down.</summary>
    public event EventHandler<AppInstance>? Closed;

    /// <summary>A single-instance app was launched again: bring its window to the front.</summary>
    public event EventHandler<AppInstance>? ActivationRequested;

    /// <summary>Opens a new instance of the app, or activates the running one of a single-instance app.</summary>
    /// <exception cref="WorldException">A limit is reached, a required mount has no folder, or the app can't be launched.</exception>
    public AppInstance LaunchInstance(ObjectId appId) => LaunchInstance(appId, null);

    /// <summary>Whether launching the app only brings its running instance to the front.</summary>
    public bool IsActivation(ObjectId appId) =>
        _host.TryGetSnapshot(appId) is { } app && app.GetProperty(PropertyKeys.SingleInstance).AsBool() && _snapshot.Any(i => i.AppId == appId);

    /// <param name="missing">The required mounts without a folder, when they were looked at already.</param>
    private AppInstance LaunchInstance(ObjectId appId, IReadOnlyList<string>? missing)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var app = _host.GetSnapshot(appId);
        if (app.App is not { } document)
            throw new WorldException($"{app.Name ?? app.TypeKey} is not an app.");
        var title = app.GetProperty(PropertyKeys.Title).AsString();
        var running = _instances.Where(i => i.AppId == appId).ToList();
        if (app.GetProperty(PropertyKeys.SingleInstance).AsBool() && running.Count > 0)
        {
            ActivationRequested?.Invoke(this, running[^1]);
            return running[^1];
        }
        var max = app.GetProperty(PropertyKeys.MaxInstances).AsInt();
        if (running.Count >= max)
            throw new WorldException($"{title} is already open {running.Count} {(running.Count == 1 ? "time" : "times")}.");
        if (_instances.Count >= MaxTotalInstances)
            throw new WorldException($"{MaxTotalInstances} apps are already open; close one first.");

        ThrowIfMissing(title, missing ?? _services.MissingMounts(appId));

        // A new world ID per instance; the object IDs are the document's, scoped to it.
        var world = WorldRuntime.Restore(document.World with { WorldId = Guid.NewGuid() }, _host.Dispatcher, _host.Types, _host.Handles);
        world.Contents = _host.Contents;
        world.FileLimits = _host.FileLimits;
        world.WorldFiles = AccessFor(_host, appId);
        FillTheWindow(world);
        var instance = new AppInstance(appId, document, world, title, _services);
        instance.CloseRequested = () => RequestClose(instance);
        _instances.Add(instance);
        Publish();
        Launched?.Invoke(this, instance);
        instance.Session.Start();
        Raise(appId, SlotNames.Launched, instance);
        return instance;
    }

    private static void ThrowIfMissing(string title, IReadOnlyList<string> missing)
    {
        if (missing.Count > 0)
            throw new WorldException($"{title} needs a folder on this computer for {string.Join(", ", missing.Select(m => $"'{m}'"))} and can't start without. " +
                "Start it from its launcher or its Launch button to choose one.");
    }

    /// <summary>
    /// An app's desktop is always its window's size, whatever the document says; the smallest size is
    /// the window's (the app's minWindowWidth and minWindowHeight).
    /// </summary>
    private static void FillTheWindow(WorldRuntime world)
    {
        world.Execute(new SetPropertyCommand(world.RootId, PropertyKeys.DesktopSize, WorldValue.Of(DesktopSizes.Stretch)));
        world.Execute(new SetPropertiesCommand(world.DesktopId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.MinWidth] = WorldValue.Of(0.0),
            [PropertyKeys.MinHeight] = WorldValue.Of(0.0),
        }));
    }

    /// <summary>
    /// Closes an instance unless its app's Closing behavior (on the app's world) cancels.
    /// </summary>
    /// <returns>True when it closed.</returns>
    public async Task<bool> CloseAsync(AppInstance instance)
    {
        // A second request while the behavior is still deciding changes nothing.
        if (instance.IsClosed || !_closing.Add(instance))
            return false;
        try
        {
            var cancelled = await instance.Session.Behaviors.RaiseCancellableAsync(instance.World.RootId, SlotNames.Closing).ConfigureAwait(false);
            if (cancelled)
                return false;
        }
        finally
        {
            await OnDispatcher(() => _closing.Remove(instance)).ConfigureAwait(false);
        }
        await OnDispatcher(() => Close(instance)).ConfigureAwait(false);
        return true;
    }

    /// <summary>Closes an instance without asking it.</summary>
    public void Close(AppInstance instance)
    {
        if (!_instances.Remove(instance))
            return;
        Publish();
        if (!instance.Shutdown(ShutdownTimeout))
            _host.Diagnostics.Log(DiagnosticSeverity.Error, Category,
                $"A script in {instance.Title} did not stop and may still be running. Restart ObjectWorld to be sure.", _host.WorldId, instance.AppId);
        Closed?.Invoke(this, instance);
        Raise(instance.AppId, SlotNames.InstanceClosed, instance);
    }

    /// <summary>Closes and launches again every instance running an older version of the app.</summary>
    public void RestartOutdated(ObjectId appId)
    {
        var outdated = Outdated(appId);
        if (outdated.Count == 0)
            return;
        ThrowIfMissing(outdated[0].Title, _services.MissingMounts(appId)); // before anything is closed
        foreach (var instance in outdated)
            Close(instance);
        foreach (var _ in outdated)
            LaunchInstance(appId);
    }

    /// <summary>The instances launched from an earlier version of the app's document.</summary>
    public IReadOnlyList<AppInstance> Outdated(ObjectId appId) =>
        _host.TryGetSnapshot(appId)?.App is { } current ? [.. _instances.Where(i => i.AppId == appId && !ReferenceEquals(i.Document, current))] : [];

    /// <summary>Passes the host's current trust and safe mode on to every instance.</summary>
    public void ApplyPolicy()
    {
        foreach (var instance in _instances)
            instance.ApplyPolicy();
    }

    // ---- IAppLauncher: called by host scripts on the script worker ----

    AppInstanceInfo IAppLauncher.Launch(ObjectId app)
    {
        // Folders are looked at here, on the script's thread: a dead network drive must not hold up the window.
        var missing = IsActivation(app) ? null : _services.MissingMounts(app);
        return OnDispatcher(() => Info(LaunchInstance(app, missing))).GetAwaiter().GetResult();
    }

    IReadOnlyList<AppInstanceInfo> IAppLauncher.Instances(ObjectId app) => [.. _snapshot.Where(i => i.AppId == app).Select(Info)];

    void IAppLauncher.CloseAll(ObjectId app)
    {
        foreach (var instance in _snapshot.Where(i => i.AppId == app))
            RequestClose(instance);
    }

    private AppInstanceInfo Info(AppInstance instance) => new(instance.Id, () => instance.Title, () => RequestClose(instance));

    private void RequestClose(AppInstance instance) => _host.Dispatcher.Post(() => _ = CloseAsync(instance));

    private Task<T> OnDispatcher<T>(Func<T> action)
    {
        if (_host.Dispatcher.CheckAccess())
            return Task.FromResult(action());
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.Dispatcher.Post(() =>
        {
            try { completion.SetResult(action()); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        return completion.Task;
    }

    private Task OnDispatcher(Action action) => OnDispatcher(() =>
    {
        action();
        return true;
    });

    private void Raise(ObjectId appId, string slot, AppInstance instance)
    {
        if (_disposed || _host.IsClosed || !_host.Contains(appId))
            return;
        _hostEvents.Raise(appId, slot, WorldValue.Map(
        [
            new("instanceId", WorldValue.Of(instance.Id.ToString("D"))),
            new("count", WorldValue.Of((long)_instances.Count(i => i.AppId == appId))),
        ]));
    }

    /// <summary>
    /// The host's files as an app may use them (Spec 41 §9), the one exception to the island rule. The App object says how much, at every use,
    /// so a change applies to open apps at once; without the object there is nothing.
    /// </summary>
    public static Core.Files.WorldFileAccess AccessFor(WorldRuntime host, ObjectId app) =>
        new(host, () => host.IsClosed || host.TryGetSnapshot(app) is not { } found ? Core.Files.FileAccessLevel.None
            : Core.Files.FileAccessLevels.Parse(found.GetProperty(PropertyKeys.FilesAccess).AsStringOrNull()));

    private void OnHostChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.PropertiesChanged && change.ChangedKeys.Contains(PropertyKeys.FilesAccess))
            foreach (var instance in _instances.Where(i => i.AppId == change.ObjectId).ToList())
                instance.World.WorldFiles.LevelChanged();
        if (change.Kind != WorldChangeKind.Deleted)
            return;
        // Deleting an app deletes its store, which is kept outside the world.
        _services.Bus()?.Store.DeleteScope(ScriptStore.AppScope(change.ObjectId));
        var orphans = _instances.Where(i => i.AppId == change.ObjectId).ToList();
        if (orphans.Count > 0)
            _host.Dispatcher.Post(() => orphans.ForEach(Close));
    }

    private void Publish() => _snapshot = [.. _instances];

    /// <summary>The host world is closing: every instance closes, without asking.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _host.Changed -= OnHostChanged;
        if (ReferenceEquals(_host.AppLauncher, this))
            _host.AppLauncher = null;
        foreach (var instance in _instances.ToList())
            Close(instance);
    }
}
