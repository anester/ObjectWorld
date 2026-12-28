using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Persistence;

/// <summary>
/// A file tree as the <c>"files"</c> array of a world document, an app document or a recovery index (Spec 41 §2, §3):
/// <c>{ "id", "parentId"?, "name", "folder": true | "hash" + "size", "type"?, "created", "modified", "readOnly"?, "deletedAt"? }</c>.
/// Folders come before what they hold, by name; the recycle bin comes last. When read, a file may carry its contents as
/// <c>"text"</c> or <c>"base64"</c> instead of the hash and size (§4).
/// </summary>
internal static class FileTreeJson
{
    /// <summary>The most a file entry may carry inline, in bytes.</summary>
    public const int MaxInlineBytes = 256 * 1024;

    /// <param name="inline">Where the contents are, to write small files whole, without their dates; for samples.</param>
    public static void Write(Utf8JsonWriter w, FileTree files, IContentStore? inline = null)
    {
        w.WriteStartArray("files");
        foreach (var entry in Ordered(files))
        {
            w.WriteStartObject();
            w.WriteString("id", entry.Id.Value);
            if (entry.ParentId is { } parent)
                w.WriteString("parentId", parent.Value);
            w.WriteString("name", entry.Name);
            var carried = inline is not null && entry.Content is { Size: <= MaxInlineBytes };
            if (carried)
            {
                var bytes = inline!.ReadAll(entry.Content!.Value);
                if (TextFormat.TryRead(bytes, out var text, out var format) && format == TextFormat.Utf8)
                    w.WriteString("text", text);
                else
                    w.WriteBase64String("base64", bytes);
            }
            else if (entry.Content is { } content)
            {
                w.WriteString("hash", content.Hash);
                w.WriteNumber("size", content.Size);
            }
            else
                w.WriteBoolean("folder", true);
            if (entry.TypeId is not null)
                w.WriteString("type", entry.TypeId);
            if (inline is null)
            {
                w.WriteString("created", entry.Created.ToUniversalTime());
                w.WriteString("modified", entry.Modified.ToUniversalTime());
            }
            if (entry.ReadOnly)
                w.WriteBoolean("readOnly", true);
            if (entry.DeletedAt is { } deleted)
                w.WriteString("deletedAt", deleted.ToUniversalTime());
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static IEnumerable<FileEntry> Ordered(FileTree files)
    {
        IEnumerable<FileEntry> Inside(FileId? folder)
        {
            foreach (var child in files.Children(folder).OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                yield return child;
                foreach (var deeper in Inside(child.Id))
                    yield return deeper;
            }
        }
        return Inside(null).Concat(files.RecycleBin.OrderBy(e => e.DeletedAt).ThenBy(e => e.Id.Value)
            .SelectMany(e => Inside(e.Id).Prepend(e)));
    }

    /// <param name="inline">Receives contents carried in the entries themselves.</param>
    /// <exception cref="WorldLoadException">The entries aren't valid.</exception>
    public static FileTree Read(JsonNode? node, List<byte[]> inline)
    {
        if (node is null)
            return FileTree.Empty;
        if (node is not JsonArray array)
            throw Malformed("'files' must be an array.");
        if (array.Count > WorldFormat.MaxFileEntries)
            throw Malformed($"There are more than {WorldFormat.MaxFileEntries} files and folders.");
        var entries = array.Select(n => ReadEntry(n as JsonObject ?? throw Malformed("Each file must be an object."), inline)).ToList();
        return FileTree.TryCreate(entries, out var errors) ?? throw new WorldLoadException("The world's files are not valid.", errors);
    }

    private static FileEntry ReadEntry(JsonObject node, List<byte[]> inline)
    {
        var name = Text(node, "name") ?? throw Malformed("A file has no name.");
        try
        {
            return new FileEntry(
                Id(node, "id") ?? throw Malformed($"File '{name}' has no ID."), Id(node, "parentId"), name,
                node["folder"]?.GetValue<bool>() == true ? null : ReadContent(node, name, inline))
            {
                TypeId = Text(node, "type"),
                Created = Time(node, "created") ?? DateTimeOffset.UnixEpoch,
                Modified = Time(node, "modified") ?? DateTimeOffset.UnixEpoch,
                ReadOnly = node["readOnly"]?.GetValue<bool>() ?? false,
                DeletedAt = Time(node, "deletedAt"),
            };
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        {
            throw Malformed($"File '{name}': {ex.Message}");
        }
    }

    private static ContentRef ReadContent(JsonObject node, string name, List<byte[]> inline)
    {
        if (Text(node, "hash") is { } hash)
            return new ContentRef(hash, node["size"]?.GetValue<long>() ?? throw Malformed($"File '{name}' has no size."));
        var text = Text(node, "text");
        var bytes = text is not null ? Encoding.UTF8.GetBytes(text)
            : Text(node, "base64") is { } base64 ? Convert.FromBase64String(base64)
            : throw Malformed($"File '{name}' has no contents.");
        if (bytes.Length > MaxInlineBytes)
            throw Malformed($"File '{name}' carries more than {MaxInlineBytes / 1024} KB in the world file.");
        inline.Add(bytes);
        return ContentRef.Of(bytes);
    }

    private static string? Text(JsonObject node, string key) => node[key]?.GetValue<string>();

    private static FileId? Id(JsonObject node, string key) => Text(node, key) is { } text ? new FileId(Guid.Parse(text)) : null;

    private static DateTimeOffset? Time(JsonObject node, string key) =>
        Text(node, key) is { } text ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : null;

    private static WorldLoadException Malformed(string message) => new("The world's files are not valid.", [message]);

    /// <summary>
    /// Every content hash mentioned anywhere in a saved document: the world's files, its apps' and its recycle
    /// bin. It looks at every text rather than at what it understands, so clean-up can only err towards keeping.
    /// </summary>
    /// <exception cref="WorldLoadException">It isn't a whole world document that this version can read.</exception>
    public static void CollectHashes(ReadOnlySpan<byte> document, HashSet<string> into)
    {
        string? property = null;
        var (isWorld, version, hasObjects) = (false, 0L, false);
        try
        {
            var reader = new Utf8JsonReader(document, new JsonReaderOptions { MaxDepth = WorldFormat.MaxJsonDepth + 8 });
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    property = reader.GetString();
                    if (ContentRef.IsHash(property))
                        into.Add(property!);
                    hasObjects |= reader.CurrentDepth == 1 && property == "objects";
                }
                else if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } text)
                {
                    if (ContentRef.IsHash(text))
                        into.Add(text);
                    isWorld |= reader.CurrentDepth == 1 && property == "format" && text == WorldFormat.FormatName;
                }
                else if (reader.TokenType == JsonTokenType.Number && reader.CurrentDepth == 1 && property == "formatVersion")
                    version = reader.GetInt64();
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new WorldLoadException($"It is damaged: {ex.Message}", inner: ex);
        }
        if (!isWorld || !hasObjects || version < 1)
            throw new WorldLoadException("It is not a whole world document.");
        if (version > WorldFormat.CurrentVersion)
            throw new WorldLoadException("It was saved by a newer version of ObjectWorld.");
    }
}
