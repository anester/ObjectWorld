using System.Collections.Concurrent;
using System.Text;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// Owns the scripting session for the shell's current world and exposes the C# workspace, behavior
/// editing and safe mode. A new session is created whenever the world is replaced.
/// </summary>
public sealed class ScriptingViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);
    private const int MaxOutputLength = 200_000;

    private readonly ShellViewModel _shell;
    private readonly ScriptCompiler _compiler;
    private readonly ExtensionCatalog? _catalog;
    private readonly ISecretStore _secrets;
    private readonly Func<string, string> _redact;
    private readonly TimeProvider? _time;
    private readonly StringBuilder _output = new();
    private readonly ConcurrentQueue<string> _printed = new();
    private CancellationTokenSource? _runCancellation;
    private ScriptJob? _actionJob;
    private string _workspaceText = "";
    private string _status = "Idle";
    private bool _isRunning;
    private bool _safeMode;

    /// <param name="catalog">Source of runtime companions and inspector actions; none when omitted.</param>
    /// <param name="secrets">The user's secret store; an empty in-memory one when omitted.</param>
    /// <param name="redact">Masks secret values in diagnostics and workspace output.</param>
    public ScriptingViewModel(ShellViewModel shell, ScriptCompiler compiler, TimeProvider? time = null, ExtensionCatalog? catalog = null,
        ISecretStore? secrets = null, Func<string, string>? redact = null, string? dataFolder = null, string? stateFolder = null)
    {
        _shell = shell;
        _dataFolder = dataFolder;
        _stateFolder = stateFolder;
        _secrets = secrets ?? new InMemorySecretStore();
        _redact = redact ?? (s => s);
        _compiler = compiler;
        _language = new(() => new ScriptLanguageService(compiler) { Library = () => Session!.SharedCode.Library });
        _catalog = catalog;
        _time = time;
        (Session, Runtimes, Refresh) = StartSession(shell.World, trusted: true);
        AttachBus();
        BusPane = new BusViewModel(shell, () => _bus);
        Apps = StartApps(shell.World, Session);
        Session.Start();
        shell.SetTrustSource(() => Session.Trusted, () => _safeMode);
        ApplyRefreshPolicy();
        shell.ObjectEventRaised += OnObjectEvent;
        shell.CancellableEventRaiser = (target, slot) => Session.Behaviors.RaiseCancellableAsync(target, slot);
        shell.WorldReplaced += OnWorldReplaced;
        shell.Inspector.BehaviorApplier = ApplyBehaviorAsync;
        shell.Inspector.BindingErrorProvider = (id, key) => Session.Bindings.ErrorFor(id, key);
        shell.Inspector.BindingNoteProvider = (id, key) => Session.Bindings.Enabled
            ? Session.Bindings.NoteFor(id, key)
            : "Bindings are off here (this world isn't trusted, or safe mode is on), so the property shows its own value.";
        shell.Inspector.LanguageProvider = () => Language;
        shell.SharedCode.Compiled = () => Session.SharedCode;
        shell.Inspector.CompletionContextProvider = CompletionContext;
        shell.Inspector.ActionsProvider = typeKey => _catalog?.ActionsFor(typeKey) ?? [];
        shell.Inspector.ActionRunner = RunActionAsync;
        shell.Inspector.StateProvider = () => _state;
        shell.CommandsProvider = typeKey => _catalog?.CommandsFor(typeKey) ?? [];
        shell.AppLauncher = LaunchApp;
        shell.Inspector.SecretNamesProvider = () => _secrets.Names;
    }

    public ScriptingSession Session { get; private set; }

    /// <summary>The Roslyn language service for code editors (Spec 4.2), sharing this compiler's setup.</summary>
    public ScriptLanguageService Language => _language.Value;

    private readonly Lazy<ScriptLanguageService> _language;
    private readonly CancellationTokenSource _warmUp = new();

    /// <summary>
    /// When set, <see cref="Language"/> is warmed up in the background now and whenever a world opens,
    /// so the first completion is quick. Off by default, so tests don't pay for it.
    /// </summary>
    public bool WarmUpLanguage
    {
        get;
        set
        {
            field = value;
            if (value)
                StartWarmUp();
        }
    }

    private void StartWarmUp() => _ = Language.WarmUpAsync(_warmUp.Token).ContinueWith(
        t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    private ScriptHelp? _help;

    /// <summary>The scripts' <c>Help</c> global; the host sets it once help exists. Applies to this and later sessions.</summary>
    public ScriptHelp? Help
    {
        get => _help;
        set
        {
            _help = value;
            Session.Help = value;
        }
    }

    /// <summary>The user's secrets (names and values); shared by scripts, runtimes and the inspector.</summary>
    public ISecretStore Secrets => _secrets;

    /// <summary>
    /// What the code editor's in-string completion may know (spec 4 §7): a snapshot of the world, the
    /// registries and secret names (never values). <paramref name="self"/> is the object <c>Self</c> (or
    /// <c>Selected</c>) stands for. Call it on the UI thread.
    /// </summary>
    public ObjectWorld.Scripting.Language.WorldCompletionContext CompletionContext(ObjectId? self)
    {
        var world = _shell.World;
        return new(world.CaptureSnapshot(), world.Types, world.Handles, [.. _secrets.Names], self,
            world.WorldFiles.Level == Core.Files.FileAccessLevel.None ? Core.Files.FileTree.Empty : world.WorldFiles.Files, _shell.DeclaredMountNames);
    }

    /// <summary>The workspace editor's context: <c>Selected</c> is the shell selection.</summary>
    public ObjectWorld.Scripting.Language.WorldCompletionContext? WorkspaceCompletionContext() => CompletionContext(_shell.SelectedId);

    /// <summary>Runtime companions of the current world's objects; null without a catalog.</summary>
    public ObjectRuntimeManager? Runtimes { get; private set; }

    /// <summary>Auto-refresh of data sources; on only while the world is trusted and not in safe mode.</summary>
    public DataRefreshScheduler? Refresh { get; private set; }

    /// <summary>
    /// The saved world's running app instances; stays the host's while an app is being edited.
    /// </summary>
    public AppHost? Apps { get; private set; }

    /// <summary>A new instance is running and needs a window.</summary>
    public event Action<AppInstance>? AppLaunched;

    public event Action<AppInstance>? AppClosed;

    /// <summary>A single-instance app was launched again.</summary>
    public event Action<AppInstance>? AppActivated;

    private AppHost StartApps(WorldRuntime world, ScriptingSession session)
    {
        var apps = new AppHost(world, new AppHostServices(_compiler)
        {
            Catalog = _catalog,
            Secrets = _secrets,
            Time = _time ?? TimeProvider.System,
            Trusted = () => session.Trusted,
            SafeMode = () => _safeMode,
            Redact = _redact,
            Help = _help,
            SharedCode = () => session.SharedCode,
            Bus = () => _bus,
            Connect = ConnectAlerts,
            MissingMounts = app => _shell.MissingMounts(world, app),
            Mounts = app => MountsOf(world, app),
        }, session.Behaviors.Events);
        apps.Launched += (_, instance) => AppLaunched?.Invoke(instance);
        apps.Closed += (_, instance) => AppClosed?.Invoke(instance);
        apps.ActivationRequested += (_, instance) => AppActivated?.Invoke(instance);
        return apps;
    }

    /// <summary>
    /// The user launches an app of the open world. A refusal (such as a limit) is reported in the status bar. True also while its required
    /// folders are being asked for.
    /// </summary>
    public bool LaunchApp(ObjectId appId)
    {
        var launching = LaunchAppAsync(appId);
        return !launching.IsCompleted || launching.GetAwaiter().GetResult();
    }

    /// <inheritdoc cref="LaunchApp"/>
    public async Task<bool> LaunchAppAsync(ObjectId appId)
    {
        if (Apps is not { } apps || _shell.IsEditingApp)
            return false;
        if (!apps.IsActivation(appId) && !await _shell.RequireMountsAsync(_shell.World, appId) || Apps != apps || _shell.IsEditingApp)
            return false;
        try
        {
            apps.LaunchInstance(appId);
            return true;
        }
        catch (Exception ex) when (ex is WorldException or ObjectNotFoundException or InvalidWorldException)
        {
            _shell.ReportError(ex.Message, appId);
            return false;
        }
    }

    /// <summary>Restarts the instances running an older version of the app.</summary>
    public async Task RestartAppAsync(ObjectId appId)
    {
        if (Apps is not { } apps || !await _shell.RequireMountsAsync(_shell.DocumentWorld, appId) || Apps != apps)
            return;
        try
        {
            apps.RestartOutdated(appId);
        }
        catch (Exception ex) when (ex is WorldException or ObjectNotFoundException or InvalidWorldException)
        {
            _shell.ReportError(ex.Message, appId);
        }
    }

    private void ApplyRefreshPolicy()
    {
        if (Refresh is { } refresh)
            refresh.Enabled = Session.Trusted && !_safeMode;
        Apps?.ApplyPolicy();
        _services?.RaiseTrustChanged();
        _shell.RaiseTrustChanged();
    }

    // The current world's services; runtimes read IsTrusted from them.
    private ExtensionServices? _services;

    public string WorkspaceText
    {
        get => _workspaceText;
        set
        {
            // The shell first, so listeners to the change see the app's text recorded.
            if (_host is not null)
                _shell.SetAppWorkspace(value ?? "");
            SetField(ref _workspaceText, value ?? "");
        }
    }

    /// <summary>The saved world's workspace text, which is not <see cref="WorkspaceText"/> while an app is being edited.</summary>
    public string DocumentWorkspaceText => _host?.WorkspaceText ?? _workspaceText;

    /// <summary>The host world's session, set aside while the app editor shows an app's world.</summary>
    private sealed record HostSession(
        ScriptingSession Session, ObjectRuntimeManager? Runtimes, DataRefreshScheduler? Refresh, ExtensionServices? Services, string WorkspaceText);

    private HostSession? _host;

    /// <summary>The <c>App</c> global in the app editor, where there is no instance window: the title is kept, the rest is only logged.</summary>
    private sealed class EditorAppWindow(WorldRuntime world, string title) : IScriptAppWindow
    {
        public Guid InstanceId => world.WorldId;
        public string Title { get; set; } = title;
        public void Close() => Log("close");
        public void Minimize() => Log("minimize");
        public void Maximize() => Log("maximize");

        private void Log(string what) => world.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Info, "apps",
            $"The app asked to {what} its window; the app editor has none.", world.WorldId);
    }

    public string Output => _output.ToString();

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set => SetField(ref _isRunning, value);
    }

    /// <summary>Safe mode: no authored behavior runs and clocks are paused. Workspace runs still work.</summary>
    public bool SafeMode
    {
        get => _safeMode;
        set
        {
            if (SetField(ref _safeMode, value))
            {
                Session.SafeMode = value;
                ApplyRefreshPolicy();
            }
        }
    }

    private readonly string? _dataFolder;
    private MessageBus? _bus;
    private readonly string? _stateFolder;
    private SqliteWorldState? _state;

    /// <summary>The open world's state database (Spec 29). Opens its file on first use, so a world that never uses state has none.</summary>
    public IWorldState State => _state!;

    /// <summary>The open world's state file, or null when the state lives in memory only (no library folder).</summary>
    public string? StatePath => _state?.Path;

    private void AttachState()
    {
        _state?.Dispose();
        // Testing mounts (Spec 42 §6) keeps nothing: the state and App.Store are then in memory.
        _state = new SqliteWorldState(_stateFolder is { } folder && _shell.TestMounts is null ? SqliteWorldState.FileFor(folder, _shell.World.WorldId) : null);
        Session.State = _state;
    }

    /// <summary>The Bus pane's state (Spec 14 §5).</summary>
    public BusViewModel BusPane { get; private set; } = null!;

    /// <summary>Gives the host world's session the message bus that its apps' instances connect to (Spec 14).</summary>
    private void AttachBus()
    {
        // The durable store opens its file on first use, so worlds without standard queues leave nothing behind.
        IBusStore? store = _dataFolder is { } folder && _shell.TestMounts is null ? new SqliteBusStore(SqliteBusStore.FileFor(folder, _shell.World.WorldId)) : null;
        _bus = new MessageBus(_shell.World, _time, store);
        Session.Bus = _bus.Connect(Session, null);
        Session.App = new ScriptApp(null, new ScriptStore(_bus.Store, ScriptStore.WorldScope));
        Session.Mounts = MountsOf(_shell.World, null);
        AttachState();
        BusPane?.Refresh();
    }

    private (ScriptingSession, ObjectRuntimeManager?, DataRefreshScheduler?) StartSession(WorldRuntime world, bool trusted)
    {
        world.Diagnostics.Redactor = _redact;
        ConnectAlerts(world);
        var session = new ScriptingSession(world, _compiler, trusted, _time, secrets: _secrets) { SafeMode = _safeMode, Help = _help };
        session.Clocks.Ticked += _shell.PublishClockTick;
        session.Bindings.ErrorsChanged += _ => world.Dispatcher.Post(_shell.Inspector.RefreshBindingErrors);
        session.Scheduler.StatusChanged += () => world.Dispatcher.Post(UpdateStatus);
        var services = new ExtensionServices(world.Diagnostics, _time ?? TimeProvider.System, _secrets) { Trusted = () => session.Trusted && !_safeMode, StateProvider = () => _state };
        _services = services;
        var runtimes = _catalog is null ? null
            : new ObjectRuntimeManager(world, _catalog, session.Behaviors.Events, services);
        var refresh = runtimes is null ? null : new DataRefreshScheduler(world, _time);
        return (session, runtimes, refresh);
    }

    /// <summary>A new critical alert or a script's Notify, from the world or an app; on any thread.</summary>
    public event Action<PopupMessage>? PopupRequested;

    /// <summary>Asks the user a yes/no question (title, message); set by the window. Called on any thread.</summary>
    public Func<string, string, CancellationToken, Task<bool>>? Confirmer { get; set; }

    /// <summary>Asks the user for a line of text (title, message); set by the window. Called on any thread.</summary>
    public Func<string, string, CancellationToken, Task<string?>>? Prompter { get; set; }

    // One line of JSON per change, in the data folder.
    private void WriteActivity(ActivityEntry entry)
    {
        if (_dataFolder is not { } folder)
            return;
        try
        {
            Directory.CreateDirectory(folder);
            lock (_activityGate)
                File.AppendAllText(Path.Combine(folder, "activity.log"), System.Text.Json.JsonSerializer.Serialize(entry) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, "activity", $"The activity log could not be written: {ex.Message}", _shell.World.WorldId);
        }
    }

    private readonly object _activityGate = new();

    private void ConnectAlerts(WorldRuntime world)
    {
        world.Activity.Recorded += WriteActivity;
        world.Alerts.Prompter = (title, message, cancellationToken) => Prompter is { } prompt
            ? prompt(title, message, cancellationToken)
            : Task.FromException<string?>(new InvalidOperationException("Confirm needs a window to ask in."));
        world.Alerts.Popup += message => PopupRequested?.Invoke(message);
        world.Alerts.Confirmer = (title, message, cancellationToken) => Confirmer is { } confirm
            ? confirm(title, message, cancellationToken)
            : Task.FromException<bool>(new InvalidOperationException("Confirm needs a window to ask in."));
    }

    /// <summary>Stops refreshes and scripts, then disposes runtime companions. The world must already be closed.</summary>
    private bool StopSession()
    {
        Refresh?.Dispose();
        var stopped = Session.Shutdown(ShutdownTimeout);
        // Bounded per companion (ObjectRuntimeManager); the world is closed, so nothing waits on the UI thread.
        var disposed = Runtimes?.ShutdownAsync().GetAwaiter().GetResult() ?? true;
        return stopped && disposed;
    }

    private void OnWorldReplaced(object? sender, EventArgs e)
    {
        if (_shell.LastSwitch == WorldSwitch.EnteredApp)
            EnterApp();
        else if (_shell.LastSwitch == WorldSwitch.LeftApp)
            LeaveApp();
        else
            RestartSession();
    }

    /// <summary>The app being edited gets a session of its own; the host's keeps running.</summary>
    private void EnterApp()
    {
        _runCancellation?.Cancel();
        var host = new HostSession(Session, Runtimes, Refresh, _services, _workspaceText);
        (Session, Runtimes, Refresh) = StartSession(_shell.World, _shell.WorldTrustedOnOpen);
        // The app editor has no App.Store, so that trying a behavior doesn't change what the real app keeps. In a test it isn't kept anyway,
        // and without one the test would show errors that users don't get.
        var store = _shell.TestMounts is not null && _shell.EditingAppId is { } edited && _bus is { } bus ? new ScriptStore(bus.Store, ScriptStore.AppScope(edited)) : null;
        Session.App = new ScriptApp(new EditorAppWindow(_shell.World, _shell.AppBreadcrumb?.App ?? "App"), store)
        {
            Files = OwnFiles(_shell.World),
        };
        Session.Mounts = MountsOf(_shell.DocumentWorld, _shell.EditingAppId);
        var appCode = Session.SharedCode;
        appCode.Inherited = host.Session.SharedCode;
        // Trusting the world from inside the app editor loads the world's shared code straight away.
        host.Session.SharedCode.Trusted |= appCode.Trusted;
        appCode.Rebuilt += () => host.Session.SharedCode.Trusted |= appCode.Trusted;
        _workspaceText = _shell.AppWorkspaceText ?? "";
        _host = host;
        OnSessionSwitched();
        OnPropertyChanged(nameof(WorkspaceText));
    }

    private void LeaveApp()
    {
        if (_host is not { } host)
            return;
        _runCancellation?.Cancel();
        var trustedInApp = Session.Trusted;
        var stopped = StopSession();
        (Session, Runtimes, Refresh, _services) = (host.Session, host.Runtimes, host.Refresh, host.Services);
        _workspaceText = host.WorkspaceText;
        _host = null;
        // Trusting the world from inside the app editor counts for the world.
        Session.Trusted |= trustedInApp;
        Session.SafeMode = _safeMode;
        if (!stopped)
            _shell.ReportError("A script or extension runtime of the app did not stop cleanly and may still be running. Restart ObjectWorld to be sure.");
        OnSessionSwitched();
        OnPropertyChanged(nameof(WorkspaceText));
    }

    private void OnSessionSwitched()
    {
        ApplyRefreshPolicy();
        UpdateStatus();
        OnPropertyChanged(nameof(Session));
        OnPropertyChanged(nameof(IsTrusted));
    }

    private void RestartSession()
    {
        // The shell has already closed the old world, which releases scripts blocked on world writes.
        _runCancellation?.Cancel();
        Apps?.Dispose(); // instances don't outlive their world
        var stopped = StopSession();
        // Trust is per session and per open: an opened world starts untrusted every time.
        _bus?.Dispose();
        _state?.Dispose();
        (Session, Runtimes, Refresh) = StartSession(_shell.World, _shell.WorldTrustedOnOpen);
        AttachBus();
        Apps = StartApps(_shell.World, Session);
        Session.Start();
        if (WarmUpLanguage)
            StartWarmUp();
        if (!stopped)
            _shell.ReportError("A script or extension runtime from the previous world did not stop cleanly and may still be running. Restart ObjectWorld to be sure.");
        OnSessionSwitched();
    }

    /// <summary>Whether authored behaviors may run in this world (subject to safe mode).</summary>
    public bool IsTrusted => Session.Trusted;

    /// <summary>Trusts the current world for the rest of this session; its behaviors start running.</summary>
    public void TrustWorld()
    {
        Session.Trusted = true;
        ApplyRefreshPolicy();
        OnPropertyChanged(nameof(IsTrusted));
        UpdateStatus();
    }

    /// <summary>Number of behaviors bound in the current world, including those inside its apps.</summary>
    public int BehaviorCount => _shell.World.CaptureSnapshot().Objects.Values.Sum(o =>
        o.CodeCount + (o.App?.World.Objects.Values.Sum(inner => inner.CodeCount) ?? 0));

    private void OnObjectEvent(object? sender, ObjectEvent e)
    {
        if (e.Data is null)
            Session.Behaviors.Raise(e.Target, e.Slot);
        else
            Session.Behaviors.Events.Raise(e.Target, e.Slot, e.Data);
    }

    // ---- Workspace ----

    /// <summary>Compiles and runs the workspace text off the UI thread, with the shell selection bound to <c>Selected</c>.</summary>
    public async Task<WorkspaceResult> RunAsync()
    {
        _runCancellation?.Dispose();
        _runCancellation = new CancellationTokenSource();
        var world = _shell.World;
        IsRunning = true;
        Append($"> Run ({DateTime.Now:HH:mm:ss})");
        var result = await Session.Workspace.RunAsync(
            _workspaceText, _shell.SelectedId,
            line =>
            {
                _printed.Enqueue(line);
                world.Dispatcher.Post(FlushPrinted);
            },
            _runCancellation.Token);
        await world.Dispatcher.InvokeAsync(() =>
        {
            // Printed lines always precede the result, whichever posted callback runs first.
            FlushPrinted();
            ReportResult(result);
            IsRunning = false;
            UpdateStatus();
            return true;
        });
        return result;
    }

    /// <summary>Requests cooperative cancellation of the running workspace script or inspector action.</summary>
    public void Cancel()
    {
        _runCancellation?.Cancel();
        _actionJob?.Cancel();
    }

    // ---- Inspector actions ----

    /// <summary>
    /// Runs an extension action (e.g. "Test connection") on the script worker. Actions are explicit user
    /// requests, so they run even in untrusted worlds; behaviors triggered by them still follow trust.
    /// </summary>
    /// <returns>True when the action completed without throwing.</returns>
    public Task<bool> RunActionAsync(ObjectId target, ObjectActionDefinition action)
    {
        var world = _shell.World;
        var name = world.TryGetSnapshot(target) is { } obj ? obj.Name ?? obj.TypeKey : target.ToString();
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Append($"> {action.Label}: {name} ({DateTime.Now:HH:mm:ss})");

        var job = Session.Scheduler.TryEnqueue($"{action.Label} on {name}", async ct =>
        {
            string line;
            var ok = false;
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, world.Closing);
                var result = await action.Run(world.Get(target), linked.Token).ConfigureAwait(false);
                line = $"=> {action.Label}: {result ?? "done"}";
                ok = true;
            }
            catch (OperationCanceledException)
            {
                line = $"{action.Label} was cancelled.";
            }
            catch (Exception ex)
            {
                line = $"! {action.Label} failed: {ex.GetType().Name}: {ex.Message}";
                world.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Error, "action", $"{action.Label} failed.", world.WorldId, target, exception: ex);
            }
            world.Dispatcher.Post(() => Append(line));
            done.TrySetResult(ok);
        });

        if (job is null)
        {
            Append($"! {action.Label} not run: the script queue is full or stopped.");
            return Task.FromResult(false);
        }
        _actionJob = job;
        job.Completion.ContinueWith(_ => done.TrySetResult(false), TaskScheduler.Default);
        return done.Task;
    }

    public void ClearOutput()
    {
        _output.Clear();
        OnPropertyChanged(nameof(Output));
    }

    private void ReportResult(WorkspaceResult result)
    {
        foreach (var diagnostic in result.Diagnostics)
            Append(diagnostic.ToString());
        switch (result.Outcome)
        {
            case WorkspaceOutcome.Completed when result.ReturnValue is not null:
                Append($"=> {result.ReturnValue}");
                break;
            case WorkspaceOutcome.Completed:
                Append("=> done");
                break;
            case WorkspaceOutcome.CompileFailed:
                Append("Not run: fix the errors above.");
                break;
            case WorkspaceOutcome.Threw:
                Append($"! {result.Exception!.GetType().Name}: {result.Exception.Message}");
                Append(result.Message!);
                break;
            default:
                Append(result.Message ?? result.Outcome.ToString());
                break;
        }
    }

    private void FlushPrinted()
    {
        while (_printed.TryDequeue(out var line))
            Append(line);
    }

    private void Append(string line)
    {
        _output.AppendLine(_redact(line));
        if (_output.Length > MaxOutputLength)
            _output.Remove(0, _output.Length - MaxOutputLength);
        OnPropertyChanged(nameof(Output));
    }

    private void UpdateStatus()
    {
        var current = Session.Scheduler.Current;
        Status = current is not null ? $"Running: {current.Description}"
            : _safeMode ? "Idle (safe mode: behaviors off)"
            : !Session.Trusted ? "Idle (untrusted: behaviors off)"
            : "Idle";
    }

    // ---- Behavior editing ----

    /// <summary>
    /// Compiles candidate behavior source off the UI thread and binds it only if it compiles, so a
    /// broken edit never replaces a working behavior.
    /// </summary>
    /// <returns>Formatted diagnostics on failure, or null when applied.</returns>
    public async Task<string?> ApplyBehaviorAsync(ObjectId target, string slot, string source)
    {
        var world = _shell.World;
        var shared = Session.SharedCode;
        var compiled = await Task.Run(() => shared.Compile<BehaviorGlobals>(source));
        if (!compiled.Succeeded)
            return compiled.FormatErrors();
        return await world.Dispatcher.InvokeAsync(() =>
        {
            if (world.IsClosed)
                return "The world was closed before the behavior could be applied.";
            var result = _shell.Run(new BindBehaviorCommand(target, slot, source));
            return result.Succeeded ? null : result.Error;
        });
    }

    public void Dispose()
    {
        _shell.ObjectEventRaised -= OnObjectEvent;
        _shell.WorldReplaced -= OnWorldReplaced;
        _runCancellation?.Cancel();
        _actionJob?.Cancel();
        Apps?.Dispose();
        StopSession();
        _bus?.Dispose();
        _state?.Dispose();
        if (_host is { } host)
        {
            (Session, Runtimes, Refresh, _host) = (host.Session, host.Runtimes, host.Refresh, null);
            StopSession();
        }
        _warmUp.Cancel();
        if (_language.IsValueCreated)
            _language.Value.Dispose();
    }

    /// <summary>Asks the user for a file of a mount; set by the window. Called on any thread.</summary>
    public MountPicker? MountPicker { get; set; }

    private DeclaredMounts MountsOf(WorldRuntime world, ObjectId? app) =>
        new(world, app, _shell.MountChoices, () => _shell.OwnFolders(), (name, mount, cancel) => MountPicker is { } pick
            ? pick(name, mount, cancel)
            : Task.FromException<string?>(new InvalidOperationException("Choosing a file needs a window to ask in.")), _shell.TestMounts);

    private ScriptFiles OwnFiles(WorldRuntime app)
    {
        var own = new Core.Files.WorldFileAccess(app);
        return new ScriptFiles(() => own, () => IsTrusted);
    }
}
