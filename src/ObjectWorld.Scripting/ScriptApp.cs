namespace ObjectWorld.Scripting;

/// <summary>
/// What an app's scripts may do with their own instance and its window (Spec 12 §6). The host
/// implements it; members are called on the script worker.
/// </summary>
public interface IScriptAppWindow
{
    Guid InstanceId { get; }
    string Title { get; set; }
    void Close();
    void Minimize();
    void Maximize();
}

/// <summary>
/// The <c>App</c> global: the running app this script is part of, and its window. Only inside an
/// app; in a world's own scripts every member but <see cref="IsAvailable"/> throws.
/// </summary>
public sealed class ScriptApp
{
    private readonly IScriptAppWindow? _window;

    public ScriptApp(IScriptAppWindow? window) => _window = window;

    internal static ScriptApp None { get; } = new(null);

    /// <summary>True inside an app.</summary>
    public bool IsAvailable => _window is not null;

    /// <summary>This instance's ID, different for every launch.</summary>
    public Guid InstanceId => Window.InstanceId;

    /// <summary>The window's title.</summary>
    public string Title
    {
        get => Window.Title;
        set => Window.Title = value ?? "";
    }

    /// <summary>Asks this instance to close; its Closing behavior may cancel.</summary>
    public void Close() => Window.Close();

    /// <summary>Minimizes this instance's window to a desktop icon.</summary>
    public void Minimize() => Window.Minimize();

    /// <summary>Maximizes this instance's window.</summary>
    public void Maximize() => Window.Maximize();

    private IScriptAppWindow Window => _window ?? throw new InvalidOperationException("App is only available in an app's own scripts.");
}
