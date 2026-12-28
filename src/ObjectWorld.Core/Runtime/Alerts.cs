using ObjectWorld.Core.Values;

namespace ObjectWorld.Core;

public enum AlertSeverity
{
    Info,
    Warning,
    Critical,
}

/// <summary>A current problem. There is one per <paramref name="Key"/>; it goes when it is resolved.</summary>
/// <param name="Data">Whatever the raiser wants a click to get back, e.g. a pod's name.</param>
public sealed record Alert(string Key, AlertSeverity Severity, string Title, string Detail, DateTimeOffset RaisedAt, WorldValue? Data = null);

/// <summary>A message for the host to show in a corner of the screen and as a system notification.</summary>
public sealed record PopupMessage(string Title, string Detail, AlertSeverity Severity);

/// <summary>
/// One world's current alerts and its way to the user (Spec 17 §6). Every world and every running
/// app has its own, so nothing here crosses between them. It is runtime state: never saved. All
/// members may be used from any thread, and events arrive on the thread that caused them.
/// </summary>
public sealed class AlertCenter
{
    public const int MaxAlerts = 500;
    private const int MaxTitle = 200;
    private const int MaxDetail = 4000;

    private readonly object _gate = new();
    private readonly Dictionary<string, (Alert Alert, long Order)> _alerts = new(StringComparer.Ordinal);
    private long _order;

    public event Action? Changed;

    /// <summary>A new alert that should pop up, or a script's <c>Notify</c>.</summary>
    public event Action<PopupMessage>? Popup;

    /// <summary>How the host asks the user a yes/no question (title, message); null without a window.</summary>
    public Func<string, string, CancellationToken, Task<bool>>? Confirmer { get; set; }

    /// <summary>How the host asks for a line of text (title, message); null without a window.</summary>
    public Func<string, string, CancellationToken, Task<string?>>? Prompter { get; set; }

    private static readonly AsyncLocal<Action<bool>?> Waiting = new();

    /// <summary>
    /// While set (by the behavior engine, for one behavior), told true when its code starts waiting for
    /// the user and false when the wait ends, so that doesn't count against the behavior's time.
    /// </summary>
    public static void OnUserWait(Action<bool>? waiting) => Waiting.Value = waiting;

    /// <summary>Asks the user a yes/no question.</summary>
    public Task<bool> ConfirmAsync(string message, string title = "", CancellationToken cancellationToken = default) => AskAsync<bool>(
        Confirmer is { } confirm ? () => confirm(title, message, cancellationToken) : null, cancellationToken);

    /// <summary>Asks the user for a line of text; null when cancelled.</summary>
    public Task<string?> PromptAsync(string message, string title = "", CancellationToken cancellationToken = default) => AskAsync<string?>(
        Prompter is { } prompt ? () => prompt(title, message, cancellationToken) : null, cancellationToken);

    /// <summary>Something else that waits for the user, such as picking a file: the script's time doesn't run meanwhile.</summary>
    public static Task<T> WhileUserWaitsAsync<T>(Func<Task<T>> ask, CancellationToken cancellationToken) => AskAsync(ask, cancellationToken);

    private static async Task<T> AskAsync<T>(Func<Task<T>>? ask, CancellationToken cancellationToken)
    {
        if (ask is null)
            throw new InvalidOperationException("Confirm needs a window to ask in.");
        cancellationToken.ThrowIfCancellationRequested();
        var waiting = Waiting.Value;
        waiting?.Invoke(true);
        try
        {
            return await ask().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            waiting?.Invoke(false);
        }
    }

    /// <summary>The current alerts: the most severe first, then the newest.</summary>
    public IReadOnlyList<Alert> All
    {
        get
        {
            lock (_gate)
                return [.. _alerts.Values.OrderByDescending(a => a.Alert.Severity).ThenByDescending(a => a.Order).Select(a => a.Alert)];
        }
    }

    /// <summary>
    /// Raises an alert, or updates the one with the same key (the title, unless given). A critical one
    /// pops up when it is new or has just become critical; <paramref name="popup"/> overrides that.
    /// </summary>
    /// <returns>True if there was no alert with this key.</returns>
    public bool Raise(AlertSeverity severity, string title, string detail = "", string? key = null, bool? popup = null, WorldValue? data = null)
    {
        title = Limit(title, MaxTitle);
        detail = Limit(detail, MaxDetail);
        key = string.IsNullOrEmpty(key) ? title : Limit(key, MaxTitle);
        bool added, escalated;
        lock (_gate)
        {
            added = !_alerts.TryGetValue(key, out var old);
            escalated = added || old.Alert.Severity < severity;
            var alert = new Alert(key, severity, title, detail, added ? DateTimeOffset.UtcNow : old.Alert.RaisedAt, data);
            if (!added && alert == old.Alert)
                return false;
            _alerts[key] = (alert, added ? ++_order : old.Order);
            // The oldest of the least severe make room.
            while (_alerts.Count > MaxAlerts)
                _alerts.Remove(_alerts.MinBy(a => (a.Value.Alert.Severity, a.Value.Order)).Key);
        }
        Changed?.Invoke();
        if (escalated && (popup ?? severity == AlertSeverity.Critical))
            Popup?.Invoke(new PopupMessage(title, detail, severity));
        return added;
    }

    /// <summary>The problem with this key is resolved.</summary>
    public bool Clear(string key)
    {
        bool removed;
        lock (_gate)
            removed = _alerts.Remove(key);
        if (removed)
            Changed?.Invoke();
        return removed;
    }

    public void ClearAll()
    {
        lock (_gate)
            _alerts.Clear();
        Changed?.Invoke();
    }

    /// <summary>Shows a message without keeping an alert.</summary>
    public void Notify(string message, string title = "") =>
        Popup?.Invoke(new PopupMessage(Limit(title, MaxTitle), Limit(message, MaxDetail), AlertSeverity.Info));

    private static string Limit(string? text, int length) =>
        text is null ? "" : text.Length <= length ? text : text[..length];
}
