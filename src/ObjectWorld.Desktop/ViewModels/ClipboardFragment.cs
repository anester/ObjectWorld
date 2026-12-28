using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// A copied subtree as text (spec 1 §7.3). The objects travel as a small world document in the normal
/// file format (root, desktop, the subtree), wrapped with the source world's ID and the references that
/// point outside the subtree, which a world document cannot hold.
/// </summary>
public sealed record ClipboardFragment(
    Guid SourceWorld,
    WorldSnapshot World,
    ObjectId Root,
    IReadOnlyList<(ObjectId Source, string Name, ObjectId Target)> ExternalReferences)
{
    public const string Format = "objectworld-fragment";

    /// <summary>Captures <paramref name="root"/> and its descendants; null for the world root or desktop.</summary>
    /// <param name="types">Knows which objects are links to files: the copy carries what is in the file instead, and gets a file of its own.</param>
    public static ClipboardFragment? Capture(WorldSnapshot snapshot, ObjectId root, Core.Schema.TypeRegistry types)
    {
        if (root == snapshot.RootId || root == snapshot.DesktopId || !snapshot.Objects.TryGetValue(root, out var top))
            return null;
        var ids = new List<ObjectId>();
        void Walk(ObjectId id)
        {
            ids.Add(id);
            foreach (var child in snapshot.Objects[id].Children)
                Walk(child);
        }
        Walk(root);
        var inside = ids.ToHashSet();

        var external = new List<(ObjectId, string, ObjectId)>();
        var objects = ImmutableDictionary.CreateBuilder<ObjectId, ObjectSnapshot>();
        foreach (var id in ids)
        {
            var obj = snapshot.Objects[id];
            foreach (var (name, target) in obj.References.Where(r => !inside.Contains(r.Value)))
                external.Add((id, name, target));
            objects[id] = Core.Files.LinkedFiles.Detach(obj, types) with { References = obj.References.RemoveRange(obj.References.Where(r => !inside.Contains(r.Value)).Select(r => r.Key)) };
        }

        // Visual subtrees sit on the desktop, nonvisual ones under the root, as in any world.
        var visual = top.ParentId is { } p && IsUnderDesktop(snapshot, p);
        var parent = visual ? snapshot.DesktopId : snapshot.RootId;
        objects[root] = objects[root] with { ParentId = parent };
        objects[snapshot.DesktopId] = snapshot.Desktop with { Children = visual ? [root] : [] };
        objects[snapshot.RootId] = snapshot.Root with { Children = visual ? [snapshot.DesktopId] : [snapshot.DesktopId, root] };
        var world = snapshot with { Objects = objects.ToImmutable(), Files = Core.Files.FileTree.Empty };
        return new ClipboardFragment(snapshot.WorldId, world, root, external);
    }

    private static bool IsUnderDesktop(WorldSnapshot snapshot, ObjectId id)
    {
        for (ObjectId? cursor = id; cursor is { } current; cursor = snapshot.Objects[current].ParentId)
        {
            if (current == snapshot.DesktopId)
                return true;
        }
        return false;
    }

    public string Serialize(Core.Schema.TypeRegistry registry)
    {
        var document = JsonNode.Parse(WorldDocumentSerializer.Serialize(World, WorldMetadata.Empty, DateTimeOffset.UnixEpoch, registry))!;
        var wrapper = new JsonObject
        {
            ["format"] = Format,
            ["version"] = 1,
            ["sourceWorld"] = SourceWorld.ToString("D"),
            ["root"] = Root.ToString(),
            ["externalReferences"] = new JsonArray([.. ExternalReferences.Select(r => (JsonNode)new JsonObject
            {
                ["source"] = r.Source.ToString(),
                ["name"] = r.Name,
                ["target"] = r.Target.ToString(),
            })]),
            ["world"] = document,
        };
        return wrapper.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    /// <summary>Reads clipboard text; null when it isn't a fragment (any other text is ignored).</summary>
    public static ClipboardFragment? TryParse(string? text, Func<Core.Schema.TypeRegistry> registryFactory)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('{'))
            return null;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject wrapper || (string?)wrapper["format"] != Format || wrapper["world"] is not JsonObject document)
                return null;
            var loaded = WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(document.ToJsonString()), registryFactory);
            var external = (wrapper["externalReferences"] as JsonArray ?? [])
                .OfType<JsonObject>()
                .Select(r => (ObjectId.Parse((string)r["source"]!), (string)r["name"]!, ObjectId.Parse((string)r["target"]!)))
                .ToList();
            return new ClipboardFragment(Guid.Parse((string)wrapper["sourceWorld"]!), loaded.Snapshot, ObjectId.Parse((string)wrapper["root"]!), external);
        }
        catch (Exception ex) when (ex is JsonException or WorldLoadException or FormatException or InvalidOperationException or NullReferenceException)
        {
            return null;
        }
    }
}
