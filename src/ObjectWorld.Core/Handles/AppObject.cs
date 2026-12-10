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

    /// <summary>How many objects the app's own world has, including its root and desktop.</summary>
    public int ObjectCount => World.GetSnapshot(Id).App?.World.Objects.Count ?? 0;
}
