using System.Collections.Immutable;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>What a copy should do besides copying: shared by Paste in the editor and <c>World.Clone</c> in scripts.</summary>
public sealed class SubtreeCopyOptions
{
    /// <summary>The source is another world: code arrives disabled.</summary>
    public bool Foreign { get; init; }

    /// <summary>Turns every behavior and expression binding in the copy on (a clone from the same world).</summary>
    public bool EnableCode { get; init; }

    /// <summary>Shifts the root's x and y by this many pixels.</summary>
    public double Offset { get; init; }

    /// <summary>References that point outside the copied subtree; kept when the target exists in the world.</summary>
    public IReadOnlyList<(ObjectId Source, string Name, ObjectId Target)> ExternalReferences { get; init; } = [];

    /// <summary>Gives every named object in the copy a name no other object has, by adding " 2", " 3"…</summary>
    public bool UniqueNames { get; init; }

    /// <summary>A name for the root of the copy (used as is, or made unique when <see cref="UniqueNames"/>).</summary>
    public string? RootName { get; init; }

    /// <summary>Sets <c>visible</c> on the root when it has that property.</summary>
    public bool? RootVisible { get; init; }
}

/// <summary>Builds new snapshots for a copy of a subtree: new IDs, references inside the copy follow the copies.</summary>
public static class SubtreeCopy
{
    /// <summary>The most objects one clone makes.</summary>
    public const int MaxCloneObjects = 500;

    /// <summary>The most objects a world may hold when a script clones.</summary>
    public const int MaxWorldObjects = 20_000;

    /// <summary>
    /// The copy of <paramref name="root"/> (pre-order, root first) as children of <paramref name="targetParent"/>,
    /// ready for <see cref="Commands.RestoreObjectsCommand"/>.
    /// </summary>
    public static IReadOnlyList<ObjectSnapshot> Build(
        WorldRuntime world, WorldSnapshot source, ObjectId root, ObjectId targetParent, SubtreeCopyOptions options)
    {
        var order = new List<ObjectId>();
        void Walk(ObjectId id)
        {
            order.Add(id);
            foreach (var child in source.Objects[id].Children)
                Walk(child);
        }
        Walk(root);

        var newIds = order.ToDictionary(id => id, _ => ObjectId.New());
        var topType = world.Types.Get(source.Objects[root].TypeKey);
        var external = options.ExternalReferences.Where(r => world.Contains(r.Target)).ToLookup(r => r.Source);
        var taken = options.UniqueNames
            ? world.ListObjectNames().ToHashSet(StringComparer.Ordinal)
            : [];

        var objects = new List<ObjectSnapshot>();
        foreach (var oldId in order)
        {
            // A copy of a link to a file gets a file of its own.
            var obj = Files.LinkedFiles.Detach(source.Objects[oldId], world.Types);
            var newId = newIds[oldId];
            var references = obj.References.ToImmutableSortedDictionary(r => r.Key, r => newIds.GetValueOrDefault(r.Value, r.Value), StringComparer.Ordinal);
            foreach (var (_, refName, target) in external[oldId])
                references = references.SetItem(refName, target);

            var properties = obj.Properties;
            if (oldId == root)
            {
                if (options.Offset != 0 && topType.IsVisual && properties.ContainsKey(PropertyKeys.X))
                {
                    properties = properties
                        .SetItem(PropertyKeys.X, WorldValue.Of(properties[PropertyKeys.X].AsDouble() + options.Offset))
                        .SetItem(PropertyKeys.Y, WorldValue.Of(properties[PropertyKeys.Y].AsDouble() + options.Offset));
                    // Pasted into Tabs: onto the page being shown.
                    if (properties.ContainsKey(PropertyKeys.Tab) && world.TryGetSnapshot(targetParent) is { TypeKey: TypeKeys.Tabs } tabs)
                        properties = properties.SetItem(PropertyKeys.Tab, tabs.GetProperty(PropertyKeys.SelectedIndex));
                }
                if (options.RootVisible is { } visible && properties.ContainsKey(PropertyKeys.Visible))
                    properties = properties.SetItem(PropertyKeys.Visible, WorldValue.Of(visible));
            }

            var name = oldId == root && options.RootName is not null ? options.RootName : obj.Name;
            if (options.UniqueNames && name is not null)
            {
                var candidate = name;
                for (var n = 2; taken.Contains(candidate); n++)
                    candidate = $"{name} {n}";
                taken.Add(candidate);
                name = candidate;
            }

            objects.Add((options.Foreign ? obj.WithCodeEnabled(false) : options.EnableCode ? obj.WithCodeEnabled(true) : obj) with
            {
                Id = newId,
                Name = name,
                ParentId = oldId == root ? targetParent : newIds[obj.ParentId!.Value],
                Children = [.. obj.Children.Select(c => newIds[c])],
                References = references,
                Properties = properties,
                App = options.Foreign ? obj.App?.WithBehaviorsDisabled() : obj.App,
                Revision = 0,
            });
        }
        return objects;
    }
}
