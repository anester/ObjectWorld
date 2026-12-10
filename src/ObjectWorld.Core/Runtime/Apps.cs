namespace ObjectWorld.Core.Runtime;

/// <summary>
/// Starts and stops the instances of a world's apps (Spec 12). The host installs one per open world
/// as <see cref="WorldRuntime.AppLauncher"/>; instance worlds get none. Everything it hands out
/// identifies an instance without giving access to what's inside it.
/// </summary>
public interface IAppLauncher
{
    /// <summary>Opens a new instance, or returns the running one of a single-instance app. Any thread.</summary>
    /// <exception cref="WorldException">A limit is reached, or the app can't be launched.</exception>
    AppInstanceInfo Launch(ObjectId app);

    /// <summary>The app's running instances, oldest first. Any thread.</summary>
    IReadOnlyList<AppInstanceInfo> Instances(ObjectId app);

    /// <summary>Asks every instance of the app to close; one whose Closing behavior cancels stays open. Any thread.</summary>
    void CloseAll(ObjectId app);
}

/// <summary>One running instance of an app, as the host world sees it.</summary>
public sealed class AppInstanceInfo(Guid id, Func<string> title, Action close)
{
    public Guid Id { get; } = id;

    /// <summary>The instance window's title.</summary>
    public string Title => title();

    /// <summary>Asks the instance to close; its Closing behavior may cancel.</summary>
    public void Close() => close();

    public override string ToString() => $"{Title} ({Id:D})";
}
