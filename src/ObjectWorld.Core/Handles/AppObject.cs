using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>
/// Script handle for an App (Spec 12), on the host side. The host can see the app's settings, and
/// (from Spec 12.3) start and stop its instances, but never what's inside them.
/// </summary>
public sealed class AppObject : ObjectHandle
{
    public AppObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The app's name: the launcher's label and the instance window's title.</summary>
    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }

    /// <summary>What the app may do with the world's files: <c>full</c>, <c>read</c> or <c>none</c>.</summary>
    public string FilesAccess
    {
        get => GetString(PropertyKeys.FilesAccess);
        set => Set(PropertyKeys.FilesAccess, WorldValue.Of(value));
    }

    /// <summary>The instance window's width when it opens.</summary>
    public double WindowWidth
    {
        get => GetDouble(PropertyKeys.WindowWidth);
        set => Set(PropertyKeys.WindowWidth, WorldValue.Of(value));
    }

    /// <summary>The instance window's height when it opens.</summary>
    public double WindowHeight
    {
        get => GetDouble(PropertyKeys.WindowHeight);
        set => Set(PropertyKeys.WindowHeight, WorldValue.Of(value));
    }

    /// <summary>The smallest width the user can resize the instance window to.</summary>
    public double MinWindowWidth
    {
        get => GetDouble(PropertyKeys.MinWindowWidth);
        set => Set(PropertyKeys.MinWindowWidth, WorldValue.Of(value));
    }

    /// <summary>The smallest height the user can resize the instance window to.</summary>
    public double MinWindowHeight
    {
        get => GetDouble(PropertyKeys.MinWindowHeight);
        set => Set(PropertyKeys.MinWindowHeight, WorldValue.Of(value));
    }

    /// <summary>How many copies may run at once, 1 to 16.</summary>
    public long MaxInstances
    {
        get => GetInt(PropertyKeys.MaxInstances);
        set => Set(PropertyKeys.MaxInstances, WorldValue.Of(value));
    }

    /// <summary>Whether launching again brings the running copy to the front instead of opening another.</summary>
    public bool SingleInstance
    {
        get => GetBool(PropertyKeys.SingleInstance);
        set => Set(PropertyKeys.SingleInstance, WorldValue.Of(value));
    }

    /// <summary>
    /// Opens a new instance of the app in its own window (or brings the running one of a
    /// single-instance app to the front). Throws when too many are open.
    /// </summary>
    public AppInstanceInfo Launch() => Launcher.Launch(Id);

    /// <summary>The app's running instances, oldest first.</summary>
    public IReadOnlyList<AppInstanceInfo> Instances => World.AppLauncher?.Instances(Id) ?? [];

    /// <summary>Asks every instance to close.</summary>
    public void CloseAll() => Launcher.CloseAll(Id);

    private IAppLauncher Launcher => World.AppLauncher ?? throw new WorldException("Apps can't be launched here.");

    /// <summary>How many objects the app's own world has, including its root and desktop.</summary>
    public int ObjectCount => World.GetSnapshot(Id).App?.World.Objects.Count ?? 0;
}

/// <summary>An icon on the desktop that launches an app (Spec 12 §5).</summary>
public sealed class AppLauncherObject : VisualObject
{
    public AppLauncherObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The app a double-click launches, or null when none is set.</summary>
    public AppObject? App
    {
        get => TryGetReference(BuiltInTypes.LaunchedAppSlot.Name) is { } id ? World.Get<AppObject>(id) : null;
        set
        {
            if (value is null)
                ClearReference(BuiltInTypes.LaunchedAppSlot.Name);
            else
                SetReference(BuiltInTypes.LaunchedAppSlot.Name, value);
        }
    }
}
