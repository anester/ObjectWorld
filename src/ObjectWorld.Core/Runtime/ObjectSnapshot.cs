using System.Collections.Immutable;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>Persisted behavior binding for one event slot. Only source is stored, never delegates.</summary>
public sealed record BehaviorRecord(string Source, bool Enabled);

/// <summary>
/// Immutable state of one object at a revision. The runtime replaces snapshots on every change,
/// so a captured snapshot never changes underneath its reader.
/// </summary>
public sealed record ObjectSnapshot(
    ObjectId Id,
    string TypeKey,
    string? Name,
    ObjectId? ParentId,
    ImmutableArray<ObjectId> Children,
    ImmutableSortedDictionary<string, WorldValue> Properties,
    ImmutableSortedDictionary<string, ObjectId> References,
    ImmutableSortedDictionary<string, BehaviorRecord> Behaviors,
    long Revision)
{
    /// <summary>
    /// The type's schema version this object's properties follow. Set from
    /// <see cref="Schema.ObjectTypeDefinition.SchemaVersion"/> on creation; persisted so older records
    /// can be migrated on load.
    /// </summary>
    public int TypeVersion { get; init; } = 1;

    /// <summary>For an object that is a link to a file (Spec 41 §10): the file its properties were read from. Never saved.</summary>
    public Files.LinkedFileStamp? LoadedFile { get; init; }

    /// <summary>The app document of an App object (Spec 12); null for every other object.</summary>
    public AppDocument? App { get; init; }

    /// <summary>The shared code files (Spec 13) of a world root; empty for every other object.</summary>
    public ImmutableArray<CodeFile> Code { get; init; } = [];

    /// <summary>
    /// Bindings (Spec 17 §1) by target: a property name, or <c>property.entry</c> for one entry of a map.
    /// </summary>
    public ImmutableSortedDictionary<string, BindingRecord> Bindings { get; init; } =
        ImmutableSortedDictionary.Create<string, BindingRecord>(StringComparer.Ordinal);

    /// <summary>
    /// The bindings that are C# rather than plain <c>Object.property</c> paths: authored code, like a
    /// behavior, so it is part of what trusting a world trusts.
    /// </summary>
    public IEnumerable<KeyValuePair<string, BindingRecord>> ExpressionBindings =>
        Bindings.Where(b => BindingTemplate.Parse(b.Value.Text, out _)?.HasExpressions != false);

    /// <summary>Behaviors and expression bindings: how much authored code is on the object.</summary>
    public int CodeCount => Behaviors.Count + ExpressionBindings.Count();

    /// <summary>The object with its behaviors and expression bindings switched off, or all switched on.</summary>
    public ObjectSnapshot WithCodeEnabled(bool enabled)
    {
        var bindings = Bindings;
        foreach (var (key, binding) in ExpressionBindings)
            bindings = bindings.SetItem(key, binding with { Enabled = enabled });
        return this with
        {
            Behaviors = Behaviors.ToImmutableSortedDictionary(b => b.Key, b => b.Value with { Enabled = enabled }, StringComparer.Ordinal),
            Bindings = bindings,
        };
    }

    public WorldValue GetProperty(string key) =>
        Properties.TryGetValue(key, out var value)
            ? value
            : throw new KeyNotFoundException($"Object {Id} ({TypeKey}) has no property '{key}'.");
}

/// <summary>A consistent, immutable view of the entire world at one world revision.</summary>
public sealed record WorldSnapshot(
    Guid WorldId,
    ObjectId RootId,
    ObjectId DesktopId,
    long Revision,
    ImmutableDictionary<ObjectId, ObjectSnapshot> Objects)
{
    /// <summary>The last revision that changed saved state. Compare with a saved value to know if the world is dirty.</summary>
    public long PersistentRevision { get; init; } = Revision;

    /// <summary>The world's files and folders (Spec 41). Their contents are in the world's content store.</summary>
    public Files.FileTree Files { get; init; } = Core.Files.FileTree.Empty;

    public ObjectSnapshot Root => Objects[RootId];
    public ObjectSnapshot Desktop => Objects[DesktopId];
}
