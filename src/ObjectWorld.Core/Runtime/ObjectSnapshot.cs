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

    /// <summary>The app document of an App object (Spec 12); null for every other object.</summary>
    public AppDocument? App { get; init; }

    /// <summary>The shared code files (Spec 13) of a world root; empty for every other object.</summary>
    public ImmutableArray<CodeFile> Code { get; init; } = [];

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

    public ObjectSnapshot Root => Objects[RootId];
    public ObjectSnapshot Desktop => Objects[DesktopId];
}
