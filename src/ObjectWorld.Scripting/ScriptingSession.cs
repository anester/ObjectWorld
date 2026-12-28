using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Scheduling;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting;

/// <summary>
/// All live scripting services for one open world: compiler gate, script worker, behaviors, clock ticks
/// and workspace. Created when a world opens and shut down when it closes, so no tick, subscription or
/// queued script outlives its world.
/// </summary>
public sealed class ScriptingSession : IDisposable
{
    private bool _trusted;
    private bool _safeMode;

    public ScriptingSession(
        WorldRuntime world,
        ScriptCompiler compiler,
        bool trusted,
        TimeProvider? time = null,
        BehaviorEngineOptions? options = null,
        int queueCapacity = 256,
        Extensibility.ISecretStore? secrets = null)
    {
        World = world;
        Compiler = compiler;
        Scheduler = new ScriptScheduler(queueCapacity);
        Behaviors = new BehaviorEngine(world, compiler, Scheduler, options, time);
        Clocks = new ClockScheduler(world, time);
        Workspace = new ScriptWorkspace(world, compiler, Scheduler);
        SharedCode = new SharedCode(world, compiler);
        Behaviors.SharedCode = Workspace.SharedCode = SharedCode;
        Bindings = new BindingEngine(world, SharedCode, time);
        Workspace.DocsTrusted = Behaviors.DocsTrusted = () => _trusted;

        world.BehaviorValidator = SharedCode;
        _secretStore = secrets;
        if (secrets is not null)
            Workspace.Secrets = Behaviors.Secrets = new ScriptSecrets(secrets, () => _trusted);
        Clocks.Ticked += (id, _) => Behaviors.Raise(id, SlotNames.Tick);
        _trusted = trusted;
        ApplyPolicy();
    }

    /// <summary>The <c>Help</c> global for behaviors and the workspace; none until the host sets it.</summary>
    public ScriptHelp? Help
    {
        get => Behaviors.Help;
        set => Workspace.Help = Behaviors.Help = value;
    }

    /// <summary>This world's connection to the message bus (Spec 14), set by the host that owns the bus.</summary>
    public BusPort? Bus
    {
        get => Behaviors.Bus;
        set => Workspace.Bus = Behaviors.Bus = value;
    }

    /// <summary>
    /// The folders this world or app declares (Spec 42), set by the host: in an app the app's own, never those of the world it is in. They end
    /// with the session.
    /// </summary>
    public Core.Mounts.IMountProvider? Mounts
    {
        set
        {
            Behaviors.Mounts?.Dispose();
            var port = value is null ? null : new MountPort(this, value);
            Workspace.Mounts = Behaviors.Mounts = port;
            World.MountedFiles = port is null ? null : reference => Trusted && new ScriptMounts(port, "").TryResolve(reference, out var item) ? item : null;
        }
    }

    private IWorldState? _state;
    private Extensibility.ISecretStore? _secretStore;

    /// <summary>
    /// The world's state database (Spec 29), set by the host that owns it. Apps' sessions never get one:
    /// state doesn't cross the island (Spec 12 §6).
    /// </summary>
    public IWorldState? State
    {
        get => _state;
        set
        {
            _state = value;
            Bindings.State = value;
            Func<string, ScriptState>? factory = value is null ? null : scope => new ScriptState(value, scope, () => _trusted, IsSecretValue);
            Workspace.StateFor = Behaviors.StateFor = factory;
        }
    }

    // A value equal to any secret's is refused: secrets stay out of state (Spec 29 §6).
    private bool IsSecretValue(string text) =>
        _secretStore is { } store && store.Names.Any(name => store.TryGet(name, out var secret) && secret.Length >= 4 && secret == text);

    /// <summary>Set when the world is an app: the <c>App</c> global of its scripts.</summary>
    public ScriptApp? App
    {
        get => Behaviors.App;
        set => Workspace.App = Behaviors.App = value;
    }

    public WorldRuntime World { get; }
    public ScriptCompiler Compiler { get; }
    public ScriptScheduler Scheduler { get; }
    public BehaviorEngine Behaviors { get; }
    public ClockScheduler Clocks { get; }
    public ScriptWorkspace Workspace { get; }

    /// <summary>The world's shared code, which its behaviors and workspace compile against.</summary>
    public SharedCode SharedCode { get; }

    /// <summary>Keeps bound properties up to date (Spec 17).</summary>
    public BindingEngine Bindings { get; }

    /// <summary>
    /// Whether the user has trusted this world for the session. Worlds created in this session are
    /// trusted; opened worlds are not until the user says so. Untrusted worlds run no authored behavior.
    /// </summary>
    public bool Trusted
    {
        get => _trusted;
        set
        {
            _trusted = value;
            ApplyPolicy();
        }
    }

    /// <summary>Safe mode disables all authored behavior and pauses clock timers.</summary>
    public bool SafeMode
    {
        get => _safeMode;
        set
        {
            _safeMode = value;
            ApplyPolicy();
        }
    }

    public bool BehaviorsActive => Behaviors.ExecutionEnabled;

    private bool _startRequested;
    private bool _started;

    /// <summary>
    /// Raises the world's <c>Started</c> behavior once, as soon as behaviors may run: now, or when the
    /// world is trusted or leaves safe mode. Call on the world dispatcher once the world is set up.
    /// </summary>
    public void Start()
    {
        _startRequested = true;
        TryStart();
    }

    private void TryStart()
    {
        if (!_startRequested || _started || !Behaviors.ExecutionEnabled)
            return;
        _started = true;
        Behaviors.Raise(World.RootId, SlotNames.Started);
    }

    private void ApplyPolicy()
    {
        SharedCode.Trusted = _trusted;
        Behaviors.ExecutionEnabled = _trusted && !_safeMode;
        Clocks.Paused = _safeMode;
        Bindings.Enabled = _trusted && !_safeMode;
        TryStart();
    }

    /// <summary>
    /// Stops ticks and behaviors, cancels queued and running scripts, and waits a bounded time for the
    /// worker. Close the world first so scripts blocked on world writes are released.
    /// </summary>
    /// <returns>False if a script did not stop; the host should recommend a restart.</returns>
    public bool Shutdown(TimeSpan timeout)
    {
        Behaviors.Dispose();
        Clocks.Dispose();
        Bindings.Dispose();
        Bus?.Dispose();
        Behaviors.Mounts?.Dispose();
        SharedCode.Dispose();
        if (ReferenceEquals(World.BehaviorValidator, SharedCode))
            World.BehaviorValidator = null;
        var stopped = Scheduler.Shutdown(timeout);
        if (!stopped)
        {
            World.Diagnostics.Log(DiagnosticSeverity.Error, "scripting",
                "A script did not stop after cancellation. It may keep running in the background; restart ObjectWorld to be sure.",
                World.WorldId);
        }
        return stopped;
    }

    public void Dispose() => Shutdown(TimeSpan.FromSeconds(2));
}
