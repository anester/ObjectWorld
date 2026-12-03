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
/// Document shape (version 1):
/// <code>
/// { "format": "objectworld", "formatVersion": 1, "worldId", "rootId", "desktopId", "revision", "savedAt",
///   "metadata": { "workspace": "..." },
///   "objects": [ { "id", "type", "name"?, "parentId"?, "children": [ids in z-order], "revision",
///                  "properties": { key: { "kind": "...", "value": ... } },
///                  "references": { name: id },
///                  "behaviors": { slot: { "source": "...", "enabled": true } } } ] }
/// </code>
/// Geometry is stored as the double properties x, y, width and height. Child order is z-order,
/// back to front.
/// </remarks>
public static class WorldDocumentSerializer
{
    // Fixed "\n": the default is Environment.NewLine, which would make the same world serialize
    // differently on Windows and Linux.
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true, NewLine = "\n" };

    /// <summary>Upgrades older documents in place, one version step at a time. None exist yet.</summary>
    private static readonly Dictionary<int, Action<JsonObject>> Migrations = [];

    // ---------------- Writing ----------------

    public static byte[] Serialize(WorldSnapshot snapshot, WorldMetadata metadata, DateTimeOffset savedAt)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            Write(writer, snapshot, metadata, savedAt);
        return buffer.WrittenSpan.ToArray();
    }

    private static void Write(Utf8JsonWriter w, WorldSnapshot snapshot, WorldMetadata metadata, DateTimeOffset savedAt)
    {
        w.WriteStartObject();
        w.WriteString("format", WorldFormat.FormatName);
        w.WriteNumber("formatVersion", WorldFormat.CurrentVersion);
        w.WriteString("worldId", snapshot.WorldId);
        w.WriteString("rootId", snapshot.RootId.Value);
        w.WriteString("desktopId", snapshot.DesktopId.Value);
        w.WriteNumber("revision", snapshot.Revision);
        w.WriteString("savedAt", savedAt.ToUniversalTime());

        w.WriteStartObject("metadata");
        w.WriteString("workspace", metadata.WorkspaceText);
        w.WriteEndObject();

        // Pre-order from the root: parents before children, siblings in z-order. Stable diffs.
        w.WriteStartArray("objects");
        foreach (var obj in PreOrder(snapshot))
            WriteObject(w, obj);
        w.WriteEndArray();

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

    private static void WriteObject(Utf8JsonWriter w, ObjectSnapshot obj)
    {
        w.WriteStartObject();
        w.WriteString("id", obj.Id.Value);
        w.WriteString("type", obj.TypeKey);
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
                if (!registry.TryGet(obj.TypeKey, out _))
                    unknownTypes[obj.TypeKey] = unknownTypes.GetValueOrDefault(obj.TypeKey) + 1;
            }

            // Unknown types become inert placeholders; visual if they sit in a visual container.
            foreach (var (typeKey, count) in unknownTypes)
            {
                var visual = records.Values.Any(o => o.TypeKey == typeKey && o.ParentId is { } p &&
                    records.TryGetValue(p, out var parent) && registry.TryGet(parent.TypeKey, out var pt) &&
                    pt.Containment == ContainmentKind.Visual);
                registry.Register(ObjectTypeDefinition.Placeholder(typeKey, visual));
                _warnings.Add($"{count} object(s) of unknown type '{typeKey}' were preserved read-only.");
            }

            // Fill in properties added to built-in schemas since the file was written; keep extras.
            foreach (var (id, obj) in records.ToList())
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
                    records[id] = obj with { Properties = properties };
            }

            // Pass 2: resolve and validate references, hierarchy and values against the whole graph.
            var snapshot = new WorldSnapshot(worldId, rootId, desktopId, revision, records.ToImmutableDictionary());
            var errors = WorldGraphValidator.Validate(snapshot, registry);
            if (errors.Count > 0)
                throw new WorldLoadException("The world document is inconsistent.", errors);

            return new LoadedWorld(snapshot, registry, metadata, version, _warnings);
        }

        private ObjectSnapshot ReadObject(JsonObject node)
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

            return new ObjectSnapshot(
                id, typeKey, Str(node, "name", required: false), parent, children,
                properties.ToImmutable(), references.ToImmutable(), behaviors.ToImmutable(),
                node["revision"] is null ? 1 : Int(node, "revision"));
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
