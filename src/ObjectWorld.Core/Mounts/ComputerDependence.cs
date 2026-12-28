using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Mounts;

/// <summary>What of a world stays on this computer when the world goes to another one (Spec 42 §7).</summary>
/// <param name="Files">The objects with a path of this computer, such as <c>Logo (Image)</c>.</param>
/// <param name="Mounts">The folders it asks for, as whoever gets it will be asked.</param>
public sealed record ComputerDependence(IReadOnlyList<string> Files, IReadOnlyList<string> Mounts)
{
    /// <summary>Whether this property has a path of this computer now. A file of the world that is chosen as well goes before it.</summary>
    public static bool Uses(ObjectSnapshot obj, ObjectTypeDefinition type, PropertyDefinition property) =>
        property.PathHint != PathHint.None && Text(obj, property.Name).Trim().Length > 0
        && !type.Properties.Values.Any(p => p.WorldFile && Text(obj, p.Name).Length > 0);

    public static ComputerDependence Of(IEnumerable<ObjectSnapshot> objects, TypeRegistry types)
    {
        var (files, mounts) = (new List<string>(), new List<string>());
        Look(objects, types, "", files, mounts);
        return new ComputerDependence(files, mounts);
    }

    private static void Look(IEnumerable<ObjectSnapshot> objects, TypeRegistry types, string where, List<string> files, List<string> mounts)
    {
        foreach (var obj in objects)
        {
            if (types.TryGet(obj.TypeKey, out var type) && type.Properties.Values.Any(p => Uses(obj, type, p)))
                files.Add($"{obj.Name} ({type.DisplayName}){where}");
            var inside = obj.App is null ? where : $" in the app '{Text(obj, PropertyKeys.Title)}'";
            foreach (var mount in MountDeclarations.Parse(Text(obj, PropertyKeys.Mounts), out _))
                mounts.Add($"{mount.Name}{(mount.Required ? " (required)" : "")}{inside}{(mount.Purpose.Length > 0 ? $": {mount.Purpose}" : "")}");
            if (obj.App is { } app)
                Look(app.World.Objects.Values, types, inside, files, mounts);
        }
    }

    /// <summary>Both lists in words for an export, or null when there is nothing to say.</summary>
    public string? Describe()
    {
        var parts = new List<string>();
        if (Files.Count > 0)
            parts.Add($"{(Files.Count == 1 ? "1 object uses a file or folder" : $"{Files.Count} objects use files or folders")} on this computer that won't travel:\n{List(Files)}");
        if (Mounts.Count > 0)
            parts.Add($"Whoever gets it will be asked for {(Mounts.Count == 1 ? "a folder" : "folders")} of their own:\n{List(Mounts)}");
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    private static string List(IReadOnlyList<string> items) =>
        string.Join('\n', items.Take(10).Select(i => "  • " + i)) + (items.Count > 10 ? $"\n  and {items.Count - 10} more" : "");

    private static string Text(ObjectSnapshot obj, string key) => obj.Properties.TryGetValue(key, out var value) ? value.AsStringOrNull() ?? "" : "";
}
