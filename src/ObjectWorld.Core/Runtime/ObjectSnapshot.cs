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
    public ObjectSnapshot Root => Objects[RootId];
    public ObjectSnapshot Desktop => Objects[DesktopId];
}
