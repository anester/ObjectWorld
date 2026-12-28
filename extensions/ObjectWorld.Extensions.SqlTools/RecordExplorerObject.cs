using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Script handle of a Record explorer: open a row by a starting point or by its key, and follow what it shows.</summary>
public sealed class RecordExplorerObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>The key of this type.</summary>
    public const string Type = "sqltools.record";
    /// <summary>The event raised when a record was opened, with its table and key.</summary>
    public const string RecordOpened = "RecordOpened";
    /// <summary>The event raised when a lookup or a key found no row.</summary>
    public const string NotFound = "NotFound";
    /// <summary>The event raised when something went wrong, with a message that has no values from the database.</summary>
    public const string Failed = "Failed";

    internal static ObjectTypeDefinition Definition { get; } = new(Type, "Record explorer", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(720, 520),
            new PropertyDefinition("map", ValueKind.String, WorldValue.Of(""))
            {
                WorldFile = true, WorldFileTypes = [DataMap.TypeId],
                Description = "The data map: tables, links, starting points and sections. Make one with New in the Files pane.",
            },
            new PropertyDefinition("startingPoint", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "The starting point chosen at first, by its name in the map; empty for the first one.",
            },
            new PropertyDefinition("sections", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(4000))
            {
                Description = "Comma-separated names of the sections to show, in order. Empty shows all.",
            },
            new PropertyDefinition("loadAll", ValueKind.Bool, WorldValue.Of(false)) { Description = "Load every section with the record, instead of each when it is opened." },
            new PropertyDefinition("table", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The table of the open record; not saved." },
            new PropertyDefinition("key", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The key of the open record as text; not saved." },
            new PropertyDefinition("row", ValueKind.Map, WorldValue.Null, allowNull: true, persisted: false) { Description = "The open record, for bindings and scripts, e.g. {Explorer.row.Id}; not saved." },
        ],
        [RecordOpened, NotFound, Failed])
    {
        Category = "Data",
        Icon = "DatabaseSearch",
        ReferenceSlots = [new ReferenceSlotDefinition("connection") { Description = "The database to look in.", TargetCapability = SqlTypes.ConnectionCapability }],
    };

    private RecordExplorerRuntime Explorer => World.GetRuntime<RecordExplorerRuntime>(Id);

    /// <summary>The connection, or null.</summary>
    public ObjectId? Connection => TryGetReference("connection");

    /// <summary>The starting point chosen at first; empty for the first of the map.</summary>
    public string StartingPoint
    {
        get => GetString("startingPoint");
        set => Set("startingPoint", WorldValue.Of(value));
    }

    /// <summary>Comma-separated names of the sections to show; empty shows all.</summary>
    public string Sections
    {
        get => GetString("sections");
        set => Set("sections", WorldValue.Of(value));
    }

    /// <summary>Load every section with the record.</summary>
    public bool LoadAll
    {
        get => GetBool("loadAll");
        set => Set("loadAll", WorldValue.Of(value));
    }

    /// <summary>The open record's table; empty when none is open.</summary>
    public string Table => GetString("table");

    /// <summary>The open record's key as text.</summary>
    public string Key => GetString("key");

    /// <summary>The open record as column name → value, or null.</summary>
    public MapValue? Row => GetProperty("row") as MapValue;

    /// <summary>
    /// Looks up a row with a starting point, by the names of its boxes, and opens it. False when nothing was found or it failed:
    /// the explorer shows why, and raises NotFound or Failed.
    /// </summary>
    public Task<bool> Open(string startingPoint, IReadOnlyDictionary<string, object?> values) =>
        Explorer.OpenAsync(startingPoint, values.ToDictionary(v => v.Key, v => Text(v.Value), StringComparer.Ordinal));

    /// <summary>The same for a starting point with one box.</summary>
    public Task<bool> Open(string startingPoint, object value) => OpenOneAsync(startingPoint, Text(value));

    private async Task<bool> OpenOneAsync(string startingPoint, string value) =>
        await Explorer.PrepareAsync() && await Explorer.OpenAsync(startingPoint, new Dictionary<string, string>
        {
            [Explorer.Database!.Starts.FirstOrDefault(s => string.Equals(s.Name, startingPoint, StringComparison.OrdinalIgnoreCase))?.Boxes.FirstOrDefault()?.Name ?? ""] = value,
        });

    /// <summary>Opens a row by its table and the values of its key, in order.</summary>
    public Task<bool> OpenRecord(string table, params object[] key) => Explorer.OpenRecordAsync(table, [.. key.Select(Text)]);

    /// <summary>Goes back to the record before. False when there is none.</summary>
    public Task<bool> Back() => Explorer.BackAsync();

    /// <summary>Reads the record and its open sections again.</summary>
    public Task<bool> Refresh() => Explorer.RefreshAsync();

    private static string Text(object? value) => value switch
    {
        null => "",
        NullValue => "",
        StringValue v => v.Value,
        IntValue v => Text(v.Value),
        DoubleValue v => Text(v.Value),
        DateTimeValue v => Text(v.Value),
        BoolValue v => Text(v.Value),
        DateTimeOffset time => time.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", System.Globalization.CultureInfo.InvariantCulture),
        DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", System.Globalization.CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
