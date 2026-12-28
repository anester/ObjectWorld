using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence;

/// <summary>
/// Converts between world snapshots and the versioned JSON world document. The format contains only
/// data and behavior source: no CLR type names, delegates, UI or timer state.
/// </summary>
/// <remarks>
/// Document shape (version 2):
/// <code>
/// { "format": "objectworld", "formatVersion": 2, "worldId", "rootId", "desktopId", "revision", "savedAt",
///   "requires": [ { "extension": "acme.data", "version": "1.2.0", "types": ["acme.sqlquery"] } ],
///   "metadata": { "workspace": "..." },
///   "objects": [ { "id", "type", "typeVersion", "name"?, "parentId"?, "children": [ids in z-order], "revision",
///                  "properties": { key: { "kind": "...", "value": ... } },
///                  "references": { name: id },
///                  "behaviors": { slot: { "source": "...", "enabled": true } } } ] }
/// </code>
/// Geometry is stored as the double properties x, y, width and height. Child order is z-order,
/// back to front. Runtime-only properties (<c>Persisted = false</c>) are not written.
/// Version 1 had no <c>requires</c> or <c>typeVersion</c>; it loads as version 2 with every type at version 1.
/// Version 3 (Spec 12) adds an optional <c>"app"</c> member to an App's record: its app document,
/// <c>{ "worldId", "rootId", "desktopId", "revision", "workspace", "objects": [...] }</c>, with objects
/// written like the world's own. Version 2 files load unchanged.
/// Version 4 (Spec 13) adds an optional <c>"code"</c> member to the world root's record (in the world
/// and in app documents): the shared code files, <c>[ { "name", "source" } ]</c>.
/// Version 5 (Spec 17) adds an optional <c>"bindings"</c> member to a record:
/// <c>{ "text" or "parameters.entry": { "text": "{Other.selected}", "enabled": true } }</c>.
/// Version 6 (Spec 41) adds an optional <c>"files"</c> member to the document and to an app: its files and folders
/// (<see cref="FileTreeJson"/>). Their contents are stored apart, by hash.
/// </remarks>
public static class WorldDocumentSerializer
{
    // Fixed "\n": the default is Environment.NewLine, which would make the same world serialize
    // differently on Windows and Linux.
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true, NewLine = "\n" };

    /// <summary>Upgrades older documents in place, one version step at a time.</summary>
    private static readonly Dictionary<int, Action<JsonObject>> Migrations = new()
    {
        // v1 → v2: absent "typeVersion" already reads as 1 and absent "requires" as none.
        [1] = _ => { },
        // v2 → v3: no App records existed before, so there is nothing to move.
        [2] = _ => { },
        // v3 → v4: no code files existed before.
        [3] = _ => { },
        // v4 → v5: no bindings existed before.
        [4] = _ => { },
        // v5 → v6: no files existed before.
        [5] = _ => { },
    };

    // ---------------- Writing ----------------

    /// <param name="registry">
    /// The world's type registry: identifies runtime-only properties to skip and which extensions to
    /// list under <c>requires</c>. Without it, every property is written and no requirements are listed.
    /// </param>
    /// <param name="inline">
    /// Where the contents of the world's files are, to write the small ones into the document (Spec 41 §4), so a sample is one readable file.
    /// </param>
    public static byte[] Serialize(WorldSnapshot snapshot, WorldMetadata metadata, DateTimeOffset savedAt, TypeRegistry? registry = null, Core.Files.IContentStore? inline = null) =>
        Serialize(snapshot, metadata, savedAt, registry, WorldFormat.CurrentVersion, inline);

    /// <param name="version">Another number to write, for a fingerprint that must not change with the format.</param>
    internal static byte[] Serialize(WorldSnapshot snapshot, WorldMetadata metadata, DateTimeOffset savedAt, TypeRegistry? registry, int version, Core.Files.IContentStore? inline = null)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            Write(writer, snapshot, metadata, savedAt, registry, version, inline);
        return buffer.WrittenSpan.ToArray();
    }

    private static void Write(Utf8JsonWriter w, WorldSnapshot snapshot, WorldMetadata metadata, DateTimeOffset savedAt, TypeRegistry? registry, int version, Core.Files.IContentStore? inline)
    {
        w.WriteStartObject();
        w.WriteString("format", WorldFormat.FormatName);
        w.WriteNumber("formatVersion", version);
        w.WriteString("worldId", snapshot.WorldId);
        w.WriteString("rootId", snapshot.RootId.Value);
        w.WriteString("desktopId", snapshot.DesktopId.Value);
        w.WriteNumber("revision", snapshot.Revision);
        w.WriteString("savedAt", savedAt.ToUniversalTime());

        // Which extensions provide the types in use, so a world opened without one can say what it needs.
        var worlds = snapshot.Objects.Values.Where(o => o.App is not null).Select(o => o.App!.World).Prepend(snapshot).ToList();
        var objectTypes = worlds.SelectMany(s => s.Objects.Values).Select(o => o.TypeKey).Distinct()
            .Select(key => (Key: key, Owner: registry?.OwnerOf(key))).Where(t => t.Owner is not null).ToLookup(t => t.Owner!, t => t.Key);
        var fileTypes = worlds.SelectMany(s => s.Files.Entries.Values).Select(e => e.TypeId).Distinct()
            .Select(id => registry?.FileType(id)).Where(t => t?.Owner is not null).ToLookup(t => t!.Owner!, t => t!);
        var requirements = objectTypes.Select(g => g.Key).Union(fileTypes.Select(g => g.Key)).OrderBy(o => o.ExtensionId, StringComparer.Ordinal);
        w.WriteStartArray("requires");
        foreach (var owner in requirements)
        {
            w.WriteStartObject();
            w.WriteString("extension", owner.ExtensionId);
            w.WriteString("version", owner.Version);
            w.WriteStartArray("types");
            foreach (var key in objectTypes[owner].Order(StringComparer.Ordinal))
                w.WriteStringValue(key);
            w.WriteEndArray();
            if (fileTypes.Contains(owner))
            {
                w.WriteStartObject("fileTypes");
                foreach (var type in fileTypes[owner].OrderBy(t => t.Id, StringComparer.Ordinal))
                    w.WriteString(type.Id, type.Name);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartObject("metadata");
        w.WriteString("workspace", metadata.WorkspaceText);
        w.WriteEndObject();

        // Pre-order from the root: parents before children, siblings in z-order. Stable diffs.
        w.WriteStartArray("objects");
        foreach (var obj in PreOrder(snapshot))
            WriteObject(w, obj, registry, inline);
        w.WriteEndArray();
        if (!snapshot.Files.IsEmpty)
            FileTreeJson.Write(w, snapshot.Files, inline);

        w.WriteEndObject();
    }

    private static IEnumerable<ObjectSnapshot> PreOrder(WorldSnapshot snapshot)
    {
        var stack = new Stack<ObjectId>([snapshot.RootId]);
        while (stack.TryPop(out var id))
        {
            var obj = snapshot.Objects[id];
            yield return obj;
            for (var i = obj.Children.Length - 1; i >= 0; i--)
                stack.Push(obj.Children[i]);
        }
    }

    private static void WriteObject(Utf8JsonWriter w, ObjectSnapshot obj, TypeRegistry? registry, Core.Files.IContentStore? inline)
    {
        var type = registry is not null && registry.TryGet(obj.TypeKey, out var t) ? t : null;
        w.WriteStartObject();
        w.WriteString("id", obj.Id.Value);
        w.WriteString("type", obj.TypeKey);
        w.WriteNumber("typeVersion", obj.TypeVersion);
        if (obj.Name is not null)
            w.WriteString("name", obj.Name);
        if (obj.ParentId is { } parent)
            w.WriteString("parentId", parent.Value);
        w.WriteStartArray("children");
        foreach (var child in obj.Children)
            w.WriteStringValue(child.Value);
        w.WriteEndArray();
        w.WriteNumber("revision", obj.Revision);

        w.WriteStartObject("properties");
        foreach (var (key, value) in obj.Properties)
        {
            if (type?.Properties.TryGetValue(key, out var definition) == true && !definition.Persisted)
                continue;
            // In the object's file (Spec 41 §10). An object that has none yet keeps everything here.
            if (type?.LinkedFile?.IsInFile(obj, key) == true)
                continue;
            w.WritePropertyName(key);
            WriteValue(w, value);
        }
        w.WriteEndObject();

        w.WriteStartObject("references");
        foreach (var (name, target) in obj.References)
            w.WriteString(name, target.Value);
        w.WriteEndObject();

        w.WriteStartObject("behaviors");
        foreach (var (slot, behavior) in obj.Behaviors)
        {
            w.WriteStartObject(slot);
            w.WriteString("source", behavior.Source);
            w.WriteBoolean("enabled", behavior.Enabled);
            w.WriteEndObject();
        }
        w.WriteEndObject();

        if (!obj.Bindings.IsEmpty)
        {
            w.WriteStartObject("bindings");
            foreach (var (key, binding) in obj.Bindings)
            {
                w.WriteStartObject(key);
                w.WriteString("text", binding.Text);
                w.WriteBoolean("enabled", binding.Enabled);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }

        if (!obj.Code.IsEmpty)
        {
            w.WriteStartArray("code");
            foreach (var file in obj.Code)
            {
                w.WriteStartObject();
                w.WriteString("name", file.Name);
                w.WriteString("source", file.Source);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        if (obj.App is { } app)
        {
            w.WriteStartObject("app");
            w.WriteString("worldId", app.World.WorldId);
            w.WriteString("rootId", app.World.RootId.Value);
            w.WriteString("desktopId", app.World.DesktopId.Value);
            w.WriteNumber("revision", app.World.Revision);
            w.WriteString("workspace", app.WorkspaceText);
            w.WriteStartArray("objects");
            foreach (var inner in PreOrder(app.World))
                WriteObject(w, inner, registry, inline);
            w.WriteEndArray();
            if (!app.World.Files.IsEmpty)
                FileTreeJson.Write(w, app.World.Files, inline);
            w.WriteEndObject();
        }

        w.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter w, WorldValue value)
    {
        w.WriteStartObject();
        w.WriteString("kind", KindName(value.Kind));
        switch (value)
        {
            case NullValue:
                break;
            case BoolValue b:
                w.WriteBoolean("value", b.Value);
                break;
            case IntValue i:
                w.WriteNumber("value", i.Value);
                break;
            case DoubleValue d:
                w.WriteNumber("value", d.Value);
                break;
            case StringValue s:
                w.WriteString("value", s.Value);
                break;
            case DateTimeValue t:
                w.WriteString("value", t.Value.ToString("O", CultureInfo.InvariantCulture));
                break;
            case ReferenceValue r:
                w.WriteString("value", r.Target.Value);
                break;
            case ListValue l:
                w.WriteStartArray("value");
                foreach (var item in l.Items)
                    WriteValue(w, item);
                w.WriteEndArray();
                break;
            case MapValue m:
                w.WriteStartObject("value");
                foreach (var (key, item) in m.Entries)
                {
                    w.WritePropertyName(key);
                    WriteValue(w, item);
                }
                w.WriteEndObject();
                break;
        }
        w.WriteEndObject();
    }

    private static string KindName(ValueKind kind) => kind switch
    {
        ValueKind.Null => "null",
        ValueKind.Bool => "bool",
        ValueKind.Int => "int",
        ValueKind.Double => "double",
        ValueKind.String => "string",
        ValueKind.DateTime => "dateTime",
        ValueKind.Reference => "reference",
        ValueKind.List => "list",
        ValueKind.Map => "map",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // ---------------- Reading ----------------

    /// <summary>
    /// Parses, migrates and validates a document. Unknown types become inert placeholders and unknown
    /// properties are kept, so nothing is silently dropped.
    /// </summary>
    /// <param name="registryFactory">
    /// Creates the type registry for the loaded world: built-ins plus loaded extensions. Unknown keys
    /// get placeholders added to it. Defaults to built-in types only.
    /// </param>
    /// <exception cref="WorldLoadException">The document is malformed, invalid or from a newer version.</exception>
    public static LoadedWorld Deserialize(ReadOnlySpan<byte> utf8Json, Func<TypeRegistry>? registryFactory = null)
    {
        if (utf8Json.Length > WorldFormat.MaxFileBytes)
            throw new WorldLoadException($"The file is larger than {WorldFormat.MaxFileBytes / (1024 * 1024)} MB.");

        JsonObject root;
        try
        {
            root = JsonNode.Parse(utf8Json, documentOptions: new JsonDocumentOptions { MaxDepth = WorldFormat.MaxJsonDepth }) as JsonObject
                ?? throw new WorldLoadException("The file is not a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new WorldLoadException($"The file is not valid JSON: {ex.Message}", inner: ex);
        }

        var reader = new DocumentReader(registryFactory ?? BuiltInTypes.CreateRegistry);
        try
        {
            return reader.Read(root);
        }
        catch (WorldLoadException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or WorldException or ArgumentException or OverflowException or KeyNotFoundException)
        {
            throw new WorldLoadException("The world document is malformed.", [.. reader.Errors, ex.Message], ex);
        }
    }

    private sealed class DocumentReader(Func<TypeRegistry> registryFactory)
    {
        public List<string> Errors { get; } = [];
        private readonly List<string> _warnings = [];
        private readonly List<byte[]> _inline = [];

        public LoadedWorld Read(JsonObject root)
        {
            if (Str(root, "format", required: false) is { } format && format != WorldFormat.FormatName)
                throw new WorldLoadException($"This is not an ObjectWorld document (format '{format}').");

            var version = (int)Int(root, "formatVersion");
            if (version > WorldFormat.CurrentVersion)
                throw new WorldLoadException(
                    $"This world was saved by a newer version of ObjectWorld (format {version}; this build reads up to {WorldFormat.CurrentVersion}). It was not opened or modified.");
            if (version < 1)
                throw new WorldLoadException($"Unsupported format version {version}.");
            for (var v = version; v < WorldFormat.CurrentVersion; v++)
            {
                if (!Migrations.TryGetValue(v, out var migrate))
                    throw new WorldLoadException($"No migration from format {v}.");
                migrate(root);
            }

            var worldId = Guid(root, "worldId");
            var rootId = new ObjectId(Guid(root, "rootId"));
            var desktopId = new ObjectId(Guid(root, "desktopId"));
            var revision = Int(root, "revision");
            var metadata = root["metadata"] is JsonObject meta
                ? new WorldMetadata(Str(meta, "workspace", required: false) ?? "")
                : WorldMetadata.Empty;

            var objectsNode = root["objects"] as JsonArray ?? throw Malformed("'objects' must be an array.");
            if (objectsNode.Count > WorldFormat.MaxObjects)
                throw new WorldLoadException($"The world has more than {WorldFormat.MaxObjects} objects.");

            // Pass 1: read every record. References are kept as IDs; nothing is resolved yet.
            var registry = registryFactory();
            var records = new Dictionary<ObjectId, ObjectSnapshot>();
            var unknownTypes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var node in objectsNode)
            {
                var obj = ReadObject(node as JsonObject ?? throw Malformed("Each object must be a JSON object."));
                if (!records.TryAdd(obj.Id, obj))
                    throw Malformed($"Object ID {obj.Id} appears more than once.");
            }

            // The world's records and each app document's (Spec 12) go through the same steps below.
            var sets = new List<Dictionary<ObjectId, ObjectSnapshot>> { records };
            var appSets = records.Values.Where(o => o.App is not null)
                .ToDictionary(o => o.Id, o => o.App!.World.Objects.ToDictionary(kv => kv.Key, kv => kv.Value));
            sets.AddRange(appSets.Values);
            foreach (var obj in sets.SelectMany(s => s.Values))
            {
                if (!registry.TryGet(obj.TypeKey, out _))
                    unknownTypes[obj.TypeKey] = unknownTypes.GetValueOrDefault(obj.TypeKey) + 1;
            }

            var requirements = ReadRequirements(root);
            var ownerOf = requirements.SelectMany(r => r.Types.Select(t => (Type: t, Owner: new TypeOwner(r.Extension, r.Version))))
                .GroupBy(t => t.Type).ToDictionary(g => g.Key, g => g.First().Owner, StringComparer.Ordinal);

            // Unknown types become inert placeholders; visual if they sit in a visual container. The
            // owning extension (from "requires") is kept, so saving writes the requirement back unchanged.
            foreach (var (typeKey, count) in unknownTypes)
            {
                var visual = sets.Any(set => set.Values.Any(o => o.TypeKey == typeKey && o.ParentId is { } p &&
                    set.TryGetValue(p, out var parent) && registry.TryGet(parent.TypeKey, out var pt) &&
                    pt.Containment == ContainmentKind.Visual));
                var owner = ownerOf.GetValueOrDefault(typeKey);
                registry.Register(ObjectTypeDefinition.Placeholder(typeKey, visual), owner);
                _warnings.Add(owner is null
                    ? $"{count} object(s) of unknown type '{typeKey}' were preserved read-only."
                    : $"{count} object(s) of type '{typeKey}' need extension '{owner.ExtensionId}' {owner.Version}, which is not loaded. They were preserved read-only.");
            }

            // File types of missing extensions keep their name and owner too (Spec 41 §6).
            foreach (var requirement in requirements)
            {
                var missing = requirement.FileTypes.Where(t => registry.FileType(t.Key) is null).ToList();
                foreach (var (id, name) in missing)
                    registry.RegisterFileType(id, name, new TypeOwner(requirement.Extension, requirement.Version));
                if (missing.Count > 0)
                    _warnings.Add($"Files of type {string.Join(", ", missing.Select(t => $"'{t.Value}'"))} need extension '{requirement.Extension}' {requirement.Version}, which is not loaded. They are kept unchanged.");
            }

            // Installed extensions older than the ones the world was saved with still load; say so.
            foreach (var requirement in requirements)
            {
                var installed = requirement.Types.Select(registry.OwnerOf).Concat(requirement.FileTypes.Select(t => registry.FileType(t.Key)?.Owner)).FirstOrDefault(o => o is not null && o.ExtensionId == requirement.Extension);
                if (installed is not null && CompareVersions(installed.Version, requirement.Version) < 0)
                    _warnings.Add($"This world was saved with extension '{requirement.Extension}' {requirement.Version}; {installed.Version} is installed.");
            }

            // Schema versions: migrate older records; a record newer than the installed type turns the
            // whole type into a read-only placeholder for this world rather than being down-converted.
            foreach (var newer in sets.SelectMany(s => s.Values)
                .Where(o => registry.Get(o.TypeKey) is { IsPlaceholder: false } t && o.TypeVersion > t.SchemaVersion)
                .GroupBy(o => o.TypeKey).ToList())
            {
                var type = registry.Get(newer.Key);
                registry.ReplaceWithPlaceholder(newer.Key);
                _warnings.Add($"{newer.Count()} object(s) of type '{newer.Key}' were saved by a newer version of its extension (schema {newer.Max(o => o.TypeVersion)}, installed {type.SchemaVersion}). They were preserved read-only.");
            }
            foreach (var set in sets)
                Normalize(set, registry);
            foreach (var (appId, set) in appSets)
            {
                var app = records[appId].App!;
                records[appId] = records[appId] with { App = app with { World = app.World with { Objects = set.ToImmutableDictionary() } } };
            }

            // Pass 2: resolve and validate references, hierarchy and values against the whole graph.
            var snapshot = new WorldSnapshot(worldId, rootId, desktopId, revision, records.ToImmutableDictionary()) { Files = FileTreeJson.Read(root["files"], _inline) };
            var errors = WorldGraphValidator.Validate(snapshot, registry);
            if (errors.Count > 0)
                throw new WorldLoadException("The world document is inconsistent.", errors);

            return new LoadedWorld(snapshot, registry, metadata, version, _warnings) { InlineContents = _inline };
        }

        /// <summary>Migrates older records and fills in properties added to schemas since the file was written.</summary>
        private void Normalize(Dictionary<ObjectId, ObjectSnapshot> set, TypeRegistry registry)
        {
            foreach (var (id, obj) in set.ToList())
            {
                var type = registry.Get(obj.TypeKey);
                if (type.IsPlaceholder || obj.TypeVersion >= type.SchemaVersion)
                    continue;
                if (type.MigrateProperties is null)
                    throw new WorldLoadException($"Object {id} ({obj.TypeKey}) uses schema version {obj.TypeVersion}, but the installed type (version {type.SchemaVersion}) provides no migration.");
                var properties = obj.Properties.ToDictionary(StringComparer.Ordinal);
                type.MigrateProperties(obj.TypeVersion, properties);
                set[id] = obj with
                {
                    Properties = properties.ToImmutableSortedDictionary(StringComparer.Ordinal),
                    TypeVersion = type.SchemaVersion,
                };
            }

            // Fill in properties added to schemas since the file was written (and runtime-only ones,
            // which are never written); keep extras.
            foreach (var (id, obj) in set.ToList())
            {
                var type = registry.Get(obj.TypeKey);
                if (type.IsPlaceholder)
                    continue;
                var properties = obj.Properties;
                foreach (var (key, definition) in type.Properties.Where(p => !obj.Properties.ContainsKey(p.Key)))
                    properties = properties.SetItem(key, definition.DefaultValue);
                var extras = obj.Properties.Keys.Where(k => !type.Properties.ContainsKey(k)).ToList();
                if (extras.Count > 0)
                    _warnings.Add($"Object {id} ({obj.TypeKey}) has unrecognized properties {string.Join(", ", extras)}; they were preserved.");
                if (properties != obj.Properties)
                    set[id] = obj with { Properties = properties };
            }
        }

        private sealed record Requirement(string Extension, string Version, IReadOnlyList<string> Types, IReadOnlyDictionary<string, string> FileTypes);

        private List<Requirement> ReadRequirements(JsonObject root)
        {
            if (root["requires"] is not JsonArray array)
                return [];
            return [.. array.Select(node =>
            {
                var entry = node as JsonObject ?? throw Malformed("Each 'requires' entry must be an object.");
                var types = (entry["types"] as JsonArray ?? []).Select(t => t?.GetValue<string>() ?? throw Malformed("Null type in 'requires'.")).ToList();
                return new Requirement(Str(entry, "extension")!, Str(entry, "version")!, types,
                    (entry["fileTypes"] as JsonObject ?? []).ToDictionary(t => t.Key, t => t.Value is JsonValue v && v.TryGetValue<string>(out var name) ? name : t.Key, StringComparer.Ordinal));
            })];
        }

        private static int CompareVersions(string a, string b) =>
            System.Version.TryParse(a.Split('-', '+')[0], out var va) && System.Version.TryParse(b.Split('-', '+')[0], out var vb)
                ? va.CompareTo(vb)
                : string.CompareOrdinal(a, b);

        private ObjectSnapshot ReadObject(JsonObject node, bool insideApp = false)
        {
            var id = new ObjectId(Guid(node, "id"));
            var typeKey = Str(node, "type")!;
            var parent = node["parentId"] is null ? (ObjectId?)null : new ObjectId(Guid(node, "parentId"));
            var children = (node["children"] as JsonArray ?? [])
                .Select(c => new ObjectId(System.Guid.Parse(c?.GetValue<string>() ?? throw Malformed($"Object {id} has a null child."))))
                .ToImmutableArray();

            var properties = ImmutableSortedDictionary.CreateBuilder<string, WorldValue>(StringComparer.Ordinal);
            foreach (var (key, value) in node["properties"] as JsonObject ?? [])
                properties[key] = ReadValue(value, $"object {id} property '{key}'", 0);

            var references = ImmutableSortedDictionary.CreateBuilder<string, ObjectId>(StringComparer.Ordinal);
            foreach (var (name, value) in node["references"] as JsonObject ?? [])
                references[name] = new ObjectId(System.Guid.Parse(value?.GetValue<string>() ?? throw Malformed($"Object {id} reference '{name}' is null.")));

            var behaviors = ImmutableSortedDictionary.CreateBuilder<string, BehaviorRecord>(StringComparer.Ordinal);
            foreach (var (slot, value) in node["behaviors"] as JsonObject ?? [])
            {
                var behavior = value as JsonObject ?? throw Malformed($"Object {id} behavior '{slot}' must be an object.");
                behaviors[slot] = new BehaviorRecord(
                    Str(behavior, "source")!,
                    behavior["enabled"]?.GetValue<bool>() ?? true);
            }

            var bindings = ImmutableSortedDictionary.CreateBuilder<string, BindingRecord>(StringComparer.Ordinal);
            foreach (var (key, value) in node["bindings"] as JsonObject ?? [])
            {
                var binding = value as JsonObject ?? throw Malformed($"Object {id} binding '{key}' must be an object.");
                bindings[key] = new BindingRecord(Str(binding, "text")!, binding["enabled"]?.GetValue<bool>() ?? true);
            }

            return new ObjectSnapshot(
                id, typeKey, Str(node, "name", required: false), parent, children,
                properties.ToImmutable(), references.ToImmutable(), behaviors.ToImmutable(),
                node["revision"] is null ? 1 : Int(node, "revision"))
            {
                TypeVersion = node["typeVersion"] is null ? 1 : checked((int)Int(node, "typeVersion")),
                Bindings = bindings.ToImmutable(),
                Code = node["code"] switch
                {
                    null => [],
                    JsonArray files => [.. files.Select(f => ReadCodeFile(f, id))],
                    _ => throw Malformed($"Object {id} 'code' must be an array."),
                },
                App = node["app"] switch
                {
                    null => null,
                    JsonObject _ when insideApp => throw Malformed($"Object {id}: an app can't contain another app."),
                    JsonObject app => ReadApp(app, id),
                    _ => throw Malformed($"Object {id} 'app' must be an object."),
                },
            };
        }

        private CodeFile ReadCodeFile(JsonNode? node, ObjectId owner)
        {
            var file = node as JsonObject ?? throw Malformed($"Object {owner}: each code file must be an object.");
            return new CodeFile(Str(file, "name")!, Str(file, "source")!);
        }

        /// <summary>An App's app document as written; migrations, defaults and validation follow with the world's.</summary>
        private AppDocument ReadApp(JsonObject node, ObjectId owner)
        {
            var objectsNode = node["objects"] as JsonArray ?? throw Malformed($"Object {owner}: the app's 'objects' must be an array.");
            if (objectsNode.Count > AppDocument.MaxObjects)
                throw new WorldLoadException($"The app in object {owner} has more than {AppDocument.MaxObjects} objects.");
            var objects = new Dictionary<ObjectId, ObjectSnapshot>();
            foreach (var item in objectsNode)
            {
                var obj = ReadObject(item as JsonObject ?? throw Malformed("Each object must be a JSON object."), insideApp: true);
                if (!objects.TryAdd(obj.Id, obj))
                    throw Malformed($"Object ID {obj.Id} appears more than once in the app in object {owner}.");
            }
            var world = new WorldSnapshot(Guid(node, "worldId"), new ObjectId(Guid(node, "rootId")), new ObjectId(Guid(node, "desktopId")),
                Int(node, "revision"), objects.ToImmutableDictionary()) { Files = FileTreeJson.Read(node["files"], _inline) };
            return new AppDocument(world, Str(node, "workspace", required: false) ?? "");
        }

        private WorldValue ReadValue(JsonNode? node, string where, int depth)
        {
            if (depth > ValueLimits.MaxDepth)
                throw Malformed($"Value nesting too deep at {where}.");
            var obj = node as JsonObject ?? throw Malformed($"Value at {where} must be a tagged object {{\"kind\", \"value\"}}.");
            var kind = Str(obj, "kind")!;
            var value = obj["value"];
            return kind switch
            {
                "null" => WorldValue.Null,
                "bool" => WorldValue.Of(Require(value, where).GetValue<bool>()),
                "int" => WorldValue.Of(Require(value, where).GetValue<long>()),
                "double" => WorldValue.Of(Require(value, where).GetValue<double>()),
                "string" => WorldValue.Of(Require(value, where).GetValue<string>()),
                "dateTime" => WorldValue.Of(DateTimeOffset.Parse(Require(value, where).GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)),
                "reference" => WorldValue.Of(new ObjectId(System.Guid.Parse(Require(value, where).GetValue<string>()))),
                "list" => new ListValue(((Require(value, where) as JsonArray) ?? throw Malformed($"List at {where} must be an array."))
                    .Select((item, i) => ReadValue(item, $"{where}[{i}]", depth + 1))),
                "map" => new MapValue(((Require(value, where) as JsonObject) ?? throw Malformed($"Map at {where} must be an object."))
                    .Select(e => new KeyValuePair<string, WorldValue>(e.Key, ReadValue(e.Value, $"{where}.{e.Key}", depth + 1)))),
                _ => throw Malformed($"Unknown value kind '{kind}' at {where}."),
            };
        }

        private JsonNode Require(JsonNode? value, string where) =>
            value ?? throw Malformed($"Value at {where} is missing.");

        private WorldLoadException Malformed(string message)
        {
            Errors.Add(message);
            return new WorldLoadException("The world document is malformed.", [message]);
        }

        private string? Str(JsonObject obj, string key, bool required = true) =>
            obj[key] is { } node ? node.GetValue<string>()
            : required ? throw Malformed($"Missing required field '{key}'.")
            : null;

        private long Int(JsonObject obj, string key) =>
            obj[key]?.GetValue<long>() ?? throw Malformed($"Missing required field '{key}'.");

        private Guid Guid(JsonObject obj, string key) =>
            System.Guid.TryParse(Str(obj, key), out var g) ? g : throw Malformed($"Field '{key}' is not a valid GUID.");
    }
}
