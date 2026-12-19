using ObjectWorld.Core.Handles;

namespace ObjectWorld.Core.Runtime;

/// <summary>The script- and UI-facing world API. Handles returned here delegate all state to the runtime.</summary>
public interface IWorldRuntime
{
    Guid WorldId { get; }
    ObjectHandle Root { get; }
    DesktopObject Desktop { get; }

    ObjectHandle Get(ObjectId id);
    T Get<T>(ObjectId id) where T : ObjectHandle;

    /// <summary>Finds the single object with this name; throws if none or several match.</summary>
    ObjectHandle Find([WorldObjectName] string uniqueName);
    T Find<T>([WorldObjectName] string uniqueName) where T : ObjectHandle;
    IReadOnlyList<ObjectHandle> FindAll([WorldObjectName] string name);

    /// <summary>Creates an object; visual objects go under the desktop, others under the world root.</summary>
    T Create<T>(string? name = null) where T : ObjectHandle;
    ObjectHandle Create(string typeKey, string? name = null);

    /// <summary>Creates an object inside a container; throws a <see cref="WorldException"/> when the parent refuses it.</summary>
    T Create<T>(string? name, ObjectHandle parent) where T : ObjectHandle;
    ObjectHandle Create(string typeKey, string? name, ObjectHandle parent);

    /// <summary>
    /// Copies an object and everything inside it (properties, bindings, behaviors, references inside the copy),
    /// next to the original or inside <paramref name="parent"/>. The copy is visible and its behaviors are enabled;
    /// names get a numeric suffix so they stay unique. One clone makes at most 500 objects.
    /// </summary>
    ObjectHandle Clone(ObjectHandle source, string? name = null, ObjectHandle? parent = null);

    IReadOnlyList<ObjectHandle> ListObjects();
    void Delete(ObjectId id);

    /// <summary>The object's live runtime companion (e.g. a connection or data source), created on first use.</summary>
    T GetRuntime<T>(ObjectId id) where T : class;

    event EventHandler<WorldChange> Changed;
}
