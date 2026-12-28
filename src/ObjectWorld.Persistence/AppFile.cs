using System.Buffers;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence;

/// <summary>A queue an app's code names, with the type it should have (Spec 16 §5).</summary>
public sealed record AppQueue(string Name, string Type);

/// <summary>An app file (<c>Notes.oapp.json</c>, Spec 16 §1) read back.</summary>
/// <param name="App">The App object as saved: properties, its app document and the shared code copied into it.</param>
/// <param name="Secrets">Names of the secrets the app uses; never their values.</param>
/// <param name="Extensions">Ids of the extensions that provide types the app uses.</param>
/// <param name="Warnings">Non-fatal findings, e.g. a missing extension.</param>
public sealed record AppFile(
    Guid AppId,
    int Version,
    string Title,
    DateTimeOffset SavedAt,
    ObjectSnapshot App,
    IReadOnlyList<string> Secrets,
    IReadOnlyList<AppQueue> Queues,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> Warnings,
    TypeRegistry Registry)
{
    /// <summary>Contents of the app's own files that the document carried itself (Spec 41 §4).</summary>
    public IReadOnlyList<byte[]> InlineContents { get; init; } = [];
}

/// <summary>
/// Reads and writes app files. The file is a small header (identity, version, what the app needs) around a
/// complete world document that holds just the App object, so the usual loading, migration and
/// validation, and the list of required extensions, are the world format's own.
/// </summary>
public static partial class AppFiles
{
    public const string FormatName = "objectworld-app";
    public const int CurrentVersion = 2;
    public const string FileExtension = ".oapp.json";

    /// <summary>An app with files of its own (Spec 41 §4): a zip of the app file and their contents.</summary>
    public const string ZipExtension = ".oapp.zip";

    internal const string PackageDocument = "app.json";

    private static readonly DateTimeOffset FixedDate = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [GeneratedRegex("""\bSecrets\s*\.\s*(?:Get|Has)\s*\(\s*"((?:[^"\\]|\\.)*)"\s*\)""")]
    private static partial Regex SecretCall();

    [GeneratedRegex("""\bBus\s*\.\s*(?:Publish|Subscribe)\s*\(\s*"((?:[^"\\]|\\.)*)"\s*[,)]""")]
    private static partial Regex QueueCall();

    /// <summary>
    /// Writes an app file for <paramref name="app"/>. The world's shared code is copied into the app unless it
    /// carries its own, so it works in a world without that code (Spec 13 §5).
    /// </summary>
    /// <param name="queueType">The type of a queue by name in the app's world, or null when there is no such queue.</param>
    public static byte[] Write(
        ObjectSnapshot app, IReadOnlyList<CodeFile> worldCode, TypeRegistry registry, Guid appId, int version, DateTimeOffset savedAt,
        Func<string, string?>? queueType = null)
    {
        var document = app.App?.WithoutDeletedFiles() ?? throw new ArgumentException("Not an app.", nameof(app));
        if (document.World.Root.Code.IsEmpty && worldCode.Count > 0)
        {
            var root = document.World.Root with { Code = [.. worldCode] };
            document = document with { World = document.World with { Objects = document.World.Objects.SetItem(root.Id, root) } };
        }
        var contentHash = ContentHash(app, registry);
        var saved = app with
        {
            App = document,
            Properties = app.Properties
                .SetItem(PropertyKeys.LibraryId, WorldValue.Of(appId.ToString()))
                .SetItem(PropertyKeys.LibraryVersion, WorldValue.Of((long)version))
                .SetItem(PropertyKeys.LibraryHash, WorldValue.Of(contentHash)),
        };

        var skeleton = AppDocument.CreateEmpty(registry, 100, 100).World;
        var wrapper = saved with { Id = ObjectId.New(), ParentId = skeleton.RootId, Children = [], References = ImmutableSortedDictionary.Create<string, ObjectId>(StringComparer.Ordinal), Revision = 1 };
        var outerRoot = skeleton.Root with { Children = skeleton.Root.Children.Add(wrapper.Id) };
        var world = skeleton with { Objects = skeleton.Objects.SetItem(outerRoot.Id, outerRoot).Add(wrapper.Id, wrapper) };
        var worldBytes = WorldDocumentSerializer.Serialize(world, WorldMetadata.Empty, savedAt, registry);

        var secrets = UsedSecrets(document, registry);
        var queues = UsedQueues(document, queueType ?? (_ => null));
        var extensions = document.World.Objects.Values
            .Select(o => registry.OwnerOf(o.TypeKey)?.ExtensionId)
            .Concat(document.World.Files.Entries.Values.Select(e => registry.FileType(e.TypeId)?.Owner?.ExtensionId)).Where(id => id is not null).Select(id => id!)
            .Distinct().Order(StringComparer.Ordinal).ToList();

        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", FormatName);
            w.WriteNumber("formatVersion", CurrentVersion);
            w.WriteString("appId", appId);
            w.WriteNumber("version", version);
            w.WriteString("title", app.GetProperty(PropertyKeys.Title).AsString());
            w.WriteString("savedAt", savedAt.ToUniversalTime());
            w.WriteStartArray("extensions");
            foreach (var id in extensions)
                w.WriteStringValue(id);
            w.WriteEndArray();
            w.WriteStartArray("secrets");
            foreach (var name in secrets)
                w.WriteStringValue(name);
            w.WriteEndArray();
            w.WriteStartArray("queues");
            foreach (var q in queues)
            {
                w.WriteStartObject();
                w.WriteString("name", q.Name);
                w.WriteString("type", q.Type);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WritePropertyName("world");
            w.WriteRawValue(worldBytes, skipInputValidation: true);
            w.WriteEndObject();
        }
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Parses and validates an app file. Nothing in it is executed.</summary>
    /// <exception cref="WorldLoadException">The file is not a valid app file.</exception>
    public static AppFile Read(ReadOnlySpan<byte> utf8Json, Func<TypeRegistry>? registryFactory = null)
    {
        if (utf8Json.Length > WorldFormat.MaxFileBytes)
            throw new WorldLoadException($"The file is larger than {WorldFormat.MaxFileBytes / (1024 * 1024)} MB.");
        JsonObject root;
        try
        {
            root = JsonNode.Parse(utf8Json, documentOptions: new JsonDocumentOptions { MaxDepth = WorldFormat.MaxJsonDepth + 4 }) as JsonObject
                ?? throw new WorldLoadException("The file is not a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new WorldLoadException($"The file is not valid JSON: {ex.Message}", inner: ex);
        }
        if (root["format"]?.GetValue<string>() != FormatName)
            throw new WorldLoadException("This is not an ObjectWorld app file.");
        if ((root["formatVersion"] as JsonValue)?.TryGetValue<int>(out var formatVersion) != true || formatVersion > CurrentVersion)
            throw new WorldLoadException("This app file was saved by a newer version of ObjectWorld.");
        if (root["world"] is not JsonObject worldNode)
            throw new WorldLoadException("The app file has no app in it.");
        if (!Guid.TryParse(root["appId"]?.GetValue<string>(), out var appId))
            throw new WorldLoadException("The app file has no valid app ID.");
        var version = (root["version"] as JsonValue)?.TryGetValue<int>(out var v) == true && v >= 1 ? v
            : throw new WorldLoadException("The app file has no valid version.");

        var loaded = WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(worldNode.ToJsonString()), registryFactory);
        var apps = loaded.Snapshot.Objects.Values.Where(o => o.TypeKey == TypeKeys.App && o.App is not null).ToList();
        if (apps.Count != 1)
            throw new WorldLoadException("An app file must hold exactly one app.");
        var app = apps[0];
        if (app.App!.Validate(loaded.Registry) is { Count: > 0 } problems)
            throw new WorldLoadException("The app in the file is not valid.", problems);

        static List<string> Strings(JsonNode? node) =>
            node is JsonArray a ? [.. a.Select(n => n?.GetValue<string>()).Where(s => !string.IsNullOrEmpty(s)).Select(s => s!)] : [];
        var queues = root["queues"] is JsonArray qs
            ? qs.OfType<JsonObject>().Select(o => new AppQueue(o["name"]?.GetValue<string>() ?? "", o["type"]?.GetValue<string>() ?? QueueTypes.Standard))
                .Where(q => q.Name.Length > 0).ToList()
            : [];
        return new AppFile(
            appId, version, root["title"]?.GetValue<string>() ?? app.GetProperty(PropertyKeys.Title).AsString(),
            DateTimeOffset.TryParse(root["savedAt"]?.GetValue<string>(), out var at) ? at : DateTimeOffset.MinValue,
            app, Strings(root["secrets"]), queues, Strings(root["extensions"]), loaded.Warnings, loaded.Registry) { InlineContents = loaded.InlineContents };
    }

    /// <summary>
    /// A fingerprint of an app's contents (objects, behaviors, workspace), to tell whether a copy was edited
    /// after it was saved or inserted. Revisions, whether behaviors are on and the app's own shared code are left out.
    /// </summary>
    public static string ContentHash(ObjectSnapshot app, TypeRegistry registry)
    {
        var document = app.App?.WithoutDeletedFiles() ?? throw new ArgumentException("Not an app.", nameof(app));
        var objects = document.World.Objects.ToImmutableDictionary(o => o.Key, o => WithoutFileContents(o.Value, registry).WithCodeEnabled(true) with
        {
            Revision = 0,
            Code = o.Key == document.World.RootId ? [] : o.Value.Code,
        });
        var world = document.World with { WorldId = Guid.Empty, Revision = 0, Objects = objects };
        // An app without files keeps the fingerprint it had before there were files, so it doesn't count as edited.
        var bytes = WorldDocumentSerializer.Serialize(world, new WorldMetadata(document.WorkspaceText), FixedDate, null, world.Files.IsEmpty ? 5 : 6);
        return Convert.ToHexString(SHA256.HashData(bytes))[..32];
    }

    /// <summary>
    /// What an object that links to a file has of its own: the file tree says the rest (Spec 41 §10). One without a file yet counts as it did
    /// before there were files, so an older copy isn't taken for an edited one.
    /// </summary>
    private static ObjectSnapshot WithoutFileContents(ObjectSnapshot obj, TypeRegistry registry)
    {
        if (!registry.TryGet(obj.TypeKey, out var type) || type.LinkedFile is not { } link)
            return obj;
        var properties = obj.Properties.Remove(LinkedFileDefinition.StatusProperty);
        return LinkedFileDefinition.IsLinked(obj)
            ? obj with { Properties = properties.RemoveRange(link.Keys.Where(k => link.IsInFile(obj, k))) }
            : obj with { Properties = properties.Remove(LinkedFileDefinition.FileProperty), TypeVersion = type.SchemaVersion - 1 };
    }

    /// <summary>The secrets an app uses: names in code, and values of secret properties.</summary>
    public static IReadOnlyList<string> UsedSecrets(AppDocument document, TypeRegistry registry)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in Sources(document))
            foreach (Match m in SecretCall().Matches(source))
                names.Add(m.Groups[1].Value);
        foreach (var o in document.World.Objects.Values)
        {
            if (!registry.TryGet(o.TypeKey, out var type))
                continue;
            foreach (var p in type.Properties.Values.Where(p => p.Secret))
                if (o.Properties.TryGetValue(p.Name, out var value) && value.Kind == ValueKind.String && value.AsString() is { Length: > 0 } name)
                    names.Add(name);
        }
        return [.. names];
    }

    /// <summary>The queues an app's code names, with their types where the world has such a queue.</summary>
    public static IReadOnlyList<AppQueue> UsedQueues(AppDocument document, Func<string, string?> queueType)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in Sources(document))
            foreach (Match m in QueueCall().Matches(source))
                names.Add(m.Groups[1].Value);
        return [.. names.Select(n => new AppQueue(n, queueType(n) ?? QueueTypes.Standard))];
    }

    private static IEnumerable<string> Sources(AppDocument document) =>
        document.World.Objects.Values.SelectMany(o => o.Behaviors.Values.Select(b => b.Source)
                .Concat(o.Bindings.Values.Select(b => b.Text)).Concat(o.Code.Select(c => c.Source)))
            .Append(document.WorkspaceText);
}
