using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>Globals visible to workspace submissions. A fresh instance is created per Run.</summary>
public sealed class WorkspaceGlobals(IWorldRuntime world, ObjectHandle? selected, Action<object?> print, CancellationToken cancellationToken, ScriptSecrets? secrets = null, ScriptHelp? help = null, ScriptApp? app = null, ScriptBus? bus = null)
{
    /// <summary>The app these scripts are part of, and its window. Only inside an app.</summary>
    public ScriptApp App { get; } = app ?? ScriptApp.None;

    /// <summary>The message bus: <c>Bus.Publish("orders", data)</c> and <c>Bus.Subscribe("orders", message => …)</c>.</summary>
    public ScriptBus Bus { get; } = bus ?? ScriptBus.None;

    /// <summary>Named secrets; values only in trusted worlds. Never print them.</summary>
    public ScriptSecrets Secrets { get; } = secrets ?? ScriptGlobalDefaults.NoSecrets;

    /// <summary>Read-only access to the help: <c>Help.Search(query, max)</c> and <c>Help.Get(id)</c>.</summary>
    public ScriptHelp Help { get; } = help ?? ScriptHelp.None;

    public IWorldRuntime World { get; } = world;

    /// <summary>The world's Variables by name: <c>Vars["CurrentUser"].Value</c>.</summary>
    public ScriptVariables Vars => new(World);

    /// <summary>The object selected in the shell when Run was pressed, or null.</summary>
    public ObjectHandle? Selected { get; } = selected;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public void Print(object? value) => print(value);

    /// <summary>The current alerts: <c>Alerts.Raise(AlertSeverity.Critical, "Shop is down")</c> and <c>Alerts.Clear(key)</c>.</summary>
    public AlertCenter Alerts => ((WorldRuntime)World).Alerts;

    /// <summary>Shows a message in the corner and as a Windows notification.</summary>
    public void Notify(string message, string title = "") => Alerts.Notify(message, title);

    /// <summary>Asks the user a yes/no question: <c>if (await Confirm("Delete it?")) …</c>.</summary>
    public Task<bool> Confirm(string message, string title = "") => ScriptGlobalDefaults.ConfirmAsync(Alerts, message, title, CancellationToken);
}

/// <summary>Globals visible to behavior source. A fresh instance is created per invocation.</summary>
public sealed class BehaviorGlobals(IWorldRuntime world, ObjectHandle self, BehaviorEvent @event, Action<object?> print, CancellationToken cancellationToken, ScriptSecrets? secrets = null, ScriptHelp? help = null, ScriptApp? app = null, ScriptBus? bus = null)
{
    /// <summary>The app these scripts are part of, and its window. Only inside an app.</summary>
    public ScriptApp App { get; } = app ?? ScriptApp.None;

    /// <summary>The message bus: <c>Bus.Publish("orders", data)</c> and <c>Bus.Subscribe("orders", message => …)</c>.</summary>
    public ScriptBus Bus { get; } = bus ?? ScriptBus.None;

    /// <summary>Named secrets; values only in trusted worlds. Never print them.</summary>
    public ScriptSecrets Secrets { get; } = secrets ?? ScriptGlobalDefaults.NoSecrets;

    /// <summary>Read-only access to the help: <c>Help.Search(query, max)</c> and <c>Help.Get(id)</c>.</summary>
    public ScriptHelp Help { get; } = help ?? ScriptHelp.None;

    public IWorldRuntime World { get; } = world;

    /// <summary>The world's Variables by name: <c>Vars["CurrentUser"].Value</c>.</summary>
    public ScriptVariables Vars => new(World);

    /// <summary>The object whose slot fired. Use <c>World.Get&lt;T&gt;(Self.Id)</c> for a typed handle.</summary>
    public ObjectHandle Self { get; } = self;

    public BehaviorEvent Event { get; } = @event;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public void Print(object? value) => print(value);

    /// <summary>The current alerts: <c>Alerts.Raise(AlertSeverity.Critical, "Shop is down")</c> and <c>Alerts.Clear(key)</c>.</summary>
    public AlertCenter Alerts => ((WorldRuntime)World).Alerts;

    /// <summary>Shows a message in the corner and as a Windows notification.</summary>
    public void Notify(string message, string title = "") => Alerts.Notify(message, title);

    /// <summary>Set by the engine: true while the script waits for the user, so the wait doesn't count against its time.</summary>
    internal Action<bool>? WaitingForUser { get; set; }

    /// <summary>Asks the user a yes/no question: <c>if (await Confirm("Delete it?")) …</c>.</summary>
    public async Task<bool> Confirm(string message, string title = "")
    {
        CancellationToken.ThrowIfCancellationRequested();
        WaitingForUser?.Invoke(true);
        try
        {
            return await ScriptGlobalDefaults.ConfirmAsync(Alerts, message, title, CancellationToken);
        }
        finally
        {
            WaitingForUser?.Invoke(false);
        }
    }
}

/// <summary>Immutable description of the event that triggered a behavior.</summary>
/// <param name="Slot">Click, Changed or Tick.</param>
/// <param name="Timestamp">UTC time the event was raised.</param>
/// <param name="Text">For TextBox.Changed, the new text; otherwise null.</param>
/// <param name="Depth">How many behavior-triggered hops led here; 0 for user input and clock ticks.</param>
/// <param name="Data">Payload from the raiser, e.g. <c>{ rows: 42, elapsedMs: 120 }</c> from a query runtime; null when none.</param>
public sealed record BehaviorEvent(string Slot, ObjectId SourceId, DateTimeOffset Timestamp, string? Text = null, int Depth = 0, WorldValue? Data = null)
{
    /// <summary>
    /// For slots that can be cancelled, such as a Window's Closing (Spec 10 §4): set to true to keep the
    /// window open. Ignored elsewhere.
    /// </summary>
    public bool Cancel { get; set; }
}


internal static class ScriptGlobalDefaults
{
    public static readonly ScriptSecrets NoSecrets = new(new EmptySecretStore(), () => false);

    public static Task<bool> ConfirmAsync(AlertCenter alerts, string message, string title, CancellationToken cancellationToken) =>
        alerts.Confirmer is { } confirm
            ? confirm(title, message, cancellationToken).WaitAsync(cancellationToken)
            : throw new InvalidOperationException("Confirm needs a window to ask in.");

    private sealed class EmptySecretStore : Extensibility.ISecretStore
    {
        public IReadOnlyList<string> Names => [];
        public event Action? Changed { add { } remove { } }
        public bool TryGet(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) { value = null; return false; }
        public void Set(string name, string value) => throw new InvalidOperationException("No secret store is available.");
        public bool Remove(string name) => false;
    }
}