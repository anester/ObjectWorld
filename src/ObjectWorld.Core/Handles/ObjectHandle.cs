using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>
/// A lightweight, stateless view of a world object by ID. Every read goes to the runtime's current
/// snapshot and every write is a runtime command, so direct manipulation, inspector edits and
/// scripts share one mutation path. Wrapper instances are not identity; compare by <see cref="Id"/>.
/// Reads are safe from any thread; writes from other threads block until the owner has applied them.
/// </summary>
public class ObjectHandle : IEquatable<ObjectHandle>
{
    protected internal ObjectHandle(WorldRuntime world, ObjectId id)
    {
        World = world;
        Id = id;
    }

    public WorldRuntime World { get; }
    public ObjectId Id { get; }

    /// <summary>The current state. Throws if the object was deleted or the world was closed.</summary>
    public ObjectSnapshot Snapshot => World.GetSnapshot(Id);

    public bool Exists => !World.IsClosed && World.Contains(Id);
    public string TypeKey => Snapshot.TypeKey;
    public long Revision => Snapshot.Revision;
    public ObjectId? ParentId => Snapshot.ParentId;
    public IReadOnlyList<ObjectId> Children => Snapshot.Children;

    /// <summary>Moves this object into a container (appended, or at <paramref name="index"/> in z-order). x and y are kept.</summary>
    public void MoveTo(ObjectHandle parent, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        Run(new ReparentCommand(Id, parent.Id, index));
    }

    public string? Name
    {
        get => Snapshot.Name;
        set => Run(new RenameCommand(Id, value));
    }

    // ---- Generic property API (inspector and dynamic access) ----

    public WorldValue GetProperty([PropertyKey] string key) => Snapshot.GetProperty(key);

    public void SetProperty([PropertyKey] string key, object? value) =>
        Run(new SetPropertyCommand(Id, key, World.ToValue(value)));

    public IReadOnlyDictionary<string, WorldValue> Properties => Snapshot.Properties;

    // ---- Named references ----

    public ObjectId GetReference(string name) =>
        Snapshot.References.TryGetValue(name, out var target)
            ? target
            : throw new KeyNotFoundException($"{this} has no reference named '{name}'.");

    public ObjectId? TryGetReference(string name) =>
        Snapshot.References.TryGetValue(name, out var target) ? target : null;

    public void SetReference(string name, ObjectId target) => Run(new SetReferenceCommand(Id, name, target));

    public void SetReference(string name, ObjectHandle target) => SetReference(name, target.Id);

    public void ClearReference(string name) => Run(new SetReferenceCommand(Id, name, null));

    public IReadOnlyDictionary<string, ObjectId> References => Snapshot.References;

    // ---- Behaviors ----

    /// <summary>
    /// Binds behavior source to a slot. When scripting is active the candidate is compiled first;
    /// if it fails, <see cref="BehaviorCompilationException"/> is thrown and the previous behavior stays.
    /// </summary>
    public void SetBehavior(string slot, string source) => World.BindBehavior(Id, slot, source);

    public BehaviorRecord? GetBehavior(string slot) =>
        Snapshot.Behaviors.TryGetValue(slot, out var behavior) ? behavior : null;

    public void ClearBehavior(string slot) => Run(new UnbindBehaviorCommand(Id, slot));

    public void SetBehaviorEnabled(string slot, bool enabled) => Run(new SetBehaviorEnabledCommand(Id, slot, enabled));

    // ---- Bindings (Spec 17) ----

    /// <summary>
    /// Makes a property, or a map entry such as <c>parameters.namespace</c>, follow a template such as
    /// <c>Pods of {Namespace.selected}</c>. A mistake in the template or a cycle throws.
    /// </summary>
    public void Bind(string key, string template) => Run(new SetBindingCommand(Id, key, template));

    public void Unbind(string key) => Run(new SetBindingCommand(Id, key, null));

    public string? GetBinding(string key) => Snapshot.Bindings.TryGetValue(key, out var binding) ? binding.Text : null;

    // ---- Typed accessors for subclasses ----

    protected string GetString(string key) => GetProperty(key).AsString();
    protected long GetInt(string key) => GetProperty(key).AsInt();
    protected double GetDouble(string key) => GetProperty(key).AsDouble();
    protected bool GetBool(string key) => GetProperty(key).AsBool();

    protected void Set(string key, WorldValue value) => Run(new SetPropertyCommand(Id, key, value));

    /// <summary>Sets several properties in one change, so rules across them see the final values together.</summary>
    protected void Set(IReadOnlyDictionary<string, WorldValue> values) => Run(new SetPropertiesCommand(Id, values));

    // Writes may come from script threads; Invoke marshals them to the owner dispatcher.
    private void Run(WorldCommand command)
    {
        World.ThrowIfClosed();
        World.InvokeOrThrow(command);
    }

    public bool Equals(ObjectHandle? other) =>
        other is not null && ReferenceEquals(World, other.World) && Id == other.Id;

    public override bool Equals(object? obj) => Equals(obj as ObjectHandle);

    public override int GetHashCode() => Id.GetHashCode();

    public override string ToString()
    {
        var snapshot = World.TryGetSnapshot(Id);
        return snapshot is null ? $"<deleted {Id}>"
            : snapshot.Name is null ? $"{snapshot.TypeKey} {Id}"
            : $"{snapshot.TypeKey} '{snapshot.Name}' ({Id})";
    }
}
