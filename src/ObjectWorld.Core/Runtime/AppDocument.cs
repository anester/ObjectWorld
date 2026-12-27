using System.Collections.Immutable;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>
/// An app's own world (Spec 12 §1), stored inside its App object: a complete graph with its own root
/// and desktop, and its workspace text. Instances are restored from it; its object IDs are scoped to
/// it, so every instance uses the same ones without colliding.
/// </summary>
public sealed record AppDocument(WorldSnapshot World, string WorkspaceText = "")
{
    /// <summary>At most this many objects in one app document (Spec 12 §2).</summary>
    public const int MaxObjects = 2_000;

    /// <summary>
    /// An empty app: a root and a desktop that stretches to the instance window (Spec 8), designed at
    /// <paramref name="width"/> × <paramref name="height"/>.
    /// </summary>
    public static AppDocument CreateEmpty(TypeRegistry registry, double width, double height, string title = "App")
    {
        var rootId = ObjectId.New();
        var desktopId = ObjectId.New();
        ObjectSnapshot New(string typeKey, ObjectId id, string name, ObjectId? parent) =>
            new(id, typeKey, name, parent, [],
                registry.Get(typeKey).Properties.ToImmutableSortedDictionary(p => p.Key, p => p.Value.DefaultValue, StringComparer.Ordinal),
                ImmutableSortedDictionary.Create<string, ObjectId>(StringComparer.Ordinal),
                ImmutableSortedDictionary.Create<string, BehaviorRecord>(StringComparer.Ordinal),
                Revision: 1) { TypeVersion = registry.Get(typeKey).SchemaVersion };
        var root = New(TypeKeys.World, rootId, "World", null) with { Children = [desktopId] };
        root = root with
        {
            Properties = root.Properties
                .SetItem(PropertyKeys.Title, WorldValue.Of(title))
                .SetItem(PropertyKeys.DesktopSize, WorldValue.Of(DesktopSizes.Stretch)),
        };
        var desktop = New(TypeKeys.Desktop, desktopId, "Desktop", rootId);
        // Designed at the window's size; it may shrink well below it before the canvas scrolls.
        desktop = desktop with
        {
            Properties = desktop.Properties
                .SetItem(PropertyKeys.Width, WorldValue.Of(width))
                .SetItem(PropertyKeys.Height, WorldValue.Of(height))
                .SetItem(PropertyKeys.MinWidth, WorldValue.Of(Math.Min(200.0, width)))
                .SetItem(PropertyKeys.MinHeight, WorldValue.Of(Math.Min(150.0, height))),
        };
        var objects = ImmutableDictionary<ObjectId, ObjectSnapshot>.Empty.Add(rootId, root).Add(desktopId, desktop);
        return new AppDocument(new WorldSnapshot(Guid.NewGuid(), rootId, desktopId, 1, objects));
    }

    /// <summary>Whether anything in the app has a behavior or an expression binding.</summary>
    public bool HasBehaviors => World.Objects.Values.Any(o => o.CodeCount > 0);

    /// <summary>The same app without its files' recycle bin, for a copy that goes elsewhere (Spec 41 §4).</summary>
    public AppDocument WithoutDeletedFiles() => this with { World = World with { Files = World.Files.WithoutDeleted() } };

    /// <summary>The same app with every behavior switched off, e.g. when it arrives from another world.</summary>
    public AppDocument WithBehaviorsDisabled() => this with
    {
        World = World with
        {
            Objects = World.Objects.ToImmutableDictionary(o => o.Key, o => o.Value.WithCodeEnabled(false)),
        },
    };

    /// <summary>
    /// Problems with this document as an app's world: the usual graph rules, plus no apps inside it and
    /// at most <see cref="MaxObjects"/> objects. References outside it fail as references to missing objects.
    /// </summary>
    public IReadOnlyList<string> Validate(TypeRegistry registry)
    {
        if (World.Objects.Count > MaxObjects)
            return [$"An app can have at most {MaxObjects} objects; this one has {World.Objects.Count}."];
        var errors = new List<string>(WorldGraphValidator.Validate(World, registry));
        if (World.Objects.Values.Any(o => o.TypeKey == TypeKeys.App || o.App is not null))
            errors.Add("An app can't contain another app.");
        return errors;
    }
}
