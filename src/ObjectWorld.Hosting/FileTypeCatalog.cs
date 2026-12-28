using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>Every file type that is loaded, and which one a file name means (Spec 41 §6).</summary>
public sealed class FileTypeCatalog
{
    private readonly Dictionary<string, (FileTypeDefinition Type, string ExtensionId, bool BuiltIn)> _types = new(StringComparer.Ordinal);

    /// <summary>All types, by name.</summary>
    public IEnumerable<FileTypeDefinition> All => _types.Values.Select(t => t.Type).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);

    public FileTypeDefinition? Find(string? id) => id is not null && _types.TryGetValue(id, out var found) ? found.Type : null;

    /// <summary>The ID of the extension that registered a type.</summary>
    public string? OwnerOf(string id) => _types.TryGetValue(id, out var found) ? found.ExtensionId : null;

    public bool IsBuiltIn(string id) => _types.TryGetValue(id, out var found) && found.BuiltIn;

    internal bool Contains(string id) => _types.ContainsKey(id);

    internal void Add(FileTypeDefinition type, string extensionId, bool builtIn) => _types.Add(type.Id, (type, extensionId, builtIn));

    /// <summary>The types that claim a file name's extension, the one that wins first: a built-in one, then by ID.</summary>
    public IReadOnlyList<FileTypeDefinition> Claiming(string fileName)
    {
        var extension = WorldPath.ExtensionOf(fileName);
        return extension.Length == 0 ? [] : [.. _types.Values.Where(t => t.Type.Extensions.Contains(extension, StringComparer.Ordinal))
            .OrderByDescending(t => t.BuiltIn).ThenBy(t => t.Type.Id, StringComparer.Ordinal).Select(t => t.Type)];
    }

    /// <summary>The type a new or renamed file gets from its name; null when no loaded type claims it.</summary>
    public string? TypeIdFor(string fileName) => Claiming(fileName) is [var first, ..] ? first.Id : null;

    /// <summary>
    /// The type after a rename. When the extension stays the same the type does too, also when nothing here knows it or
    /// another one was chosen with Open with….
    /// </summary>
    public string? TypeIdAfterRename(FileEntry entry, string newName) =>
        entry.IsFolder ? null
        : WorldPath.ExtensionOf(entry.Name) == WorldPath.ExtensionOf(newName) ? entry.TypeId
        : TypeIdFor(newName);
}
