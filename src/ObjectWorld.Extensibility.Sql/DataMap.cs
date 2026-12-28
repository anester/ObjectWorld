using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>A table or view by name.</summary>
public sealed record DataMapTableRef(string Schema, string Name)
{
    public override string ToString() => $"{Schema}.{Name}";
}

/// <summary>What the map says about one table or view.</summary>
public sealed record DataMapTable(DataMapTableRef Table)
{
    /// <summary>What people call one row of it, e.g. "Order".</summary>
    public string? Title { get; init; }

    /// <summary>The columns that name a row, such as <c>Name</c>.</summary>
    public IReadOnlyList<string> Label { get; init; } = [];

    /// <summary>Columns that aren't shown.</summary>
    public IReadOnlyList<string> Hidden { get; init; } = [];

    /// <summary>Columns shown before the others, in this order.</summary>
    public IReadOnlyList<string> First { get; init; } = [];

    /// <summary>The columns that identify a row, for a table or view that has no primary key.</summary>
    public IReadOnlyList<string> Key { get; init; } = [];

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Table.Name : Title;
}

public enum DataMapLinkOrigin
{
    /// <summary>A foreign key of the database.</summary>
    Declared,

    /// <summary>Made by a person.</summary>
    Added,

    /// <summary>Suggested from the names, and accepted by a person.</summary>
    Suggested,
}

/// <summary>A fixed condition of a link, on a column of the table it starts from: <c>EntityType = 'Order'</c>.</summary>
public sealed record DataMapCondition(string Column, string Value);

/// <summary>A link: <paramref name="FromColumns"/> hold the values of <paramref name="ToColumns"/>, pair by pair.</summary>
/// <param name="Id">Names the link in sections; unique in its map.</param>
public sealed record DataMapLink(
    string Id, DataMapTableRef From, IReadOnlyList<string> FromColumns, DataMapTableRef To, IReadOnlyList<string> ToColumns)
{
    public DataMapLinkOrigin Origin { get; init; } = DataMapLinkOrigin.Added;

    /// <summary>What the target is to the row that points at it, e.g. "Customer".</summary>
    public string? Name { get; init; }

    /// <summary>What the rows that point here are to the target, e.g. "Orders".</summary>
    public string? ReverseName { get; init; }

    public IReadOnlyList<DataMapCondition> Conditions { get; init; } = [];

    /// <summary>Says what the link connects, whatever it is called: two links with the same signature are the same link.</summary>
    [JsonIgnore]
    public string Signature => JsonSerializer.Serialize(new[]
    {
        [From.Schema, From.Name, To.Schema, To.Name],
        FromColumns.Zip(ToColumns).OrderBy(p => p.First, StringComparer.Ordinal).ThenBy(p => p.Second, StringComparer.Ordinal).SelectMany(p => new[] { p.First, p.Second }),
        Conditions.OrderBy(c => c.Column, StringComparer.Ordinal).SelectMany(c => new[] { c.Column, c.Value }),
    });

    public override string ToString() => $"{From} ({string.Join(", ", FromColumns)}) → {To} ({string.Join(", ", ToColumns)})";
}

/// <summary>The rows a drop-down offers.</summary>
/// <param name="Value">The column whose value is used.</param>
/// <param name="Label">The column shown; null for the value itself.</param>
public sealed record DataMapChoices(DataMapTableRef Table, string Value, string? Label = null);

/// <summary>One box of a starting point.</summary>
/// <param name="Name">The column it searches, or the parameter of the starting point's own query, without the @.</param>
public sealed record DataMapBox(string Name)
{
    public string? Label { get; init; }

    /// <summary>The type of a query's parameter, as the database calls it. For a column, its own type is used.</summary>
    public string? Type { get; init; }

    /// <summary>May stay empty: then it isn't searched by, or the query gets NULL.</summary>
    public bool Optional { get; init; }

    public DataMapChoices? Choices { get; init; }

    [JsonIgnore]
    public string DisplayLabel => string.IsNullOrWhiteSpace(Label) ? Name : Label;
}

/// <summary>A way to begin: values that find a row of <paramref name="Table"/>.</summary>
public sealed record DataMapStart(string Name, DataMapTableRef Table, IReadOnlyList<DataMapBox> Boxes)
{
    /// <summary>The user's own SELECT, which returns the key columns of the table; null to search the boxes' columns.</summary>
    public string? Sql { get; init; }
}

/// <param name="Link">The link's <see cref="DataMapLink.Id"/>.</param>
/// <param name="Back">Followed from its target to the rows that point at it.</param>
public sealed record DataMapStep(string Link, bool Back = false);

/// <param name="Step">Which table of the path: 1 for the one the first step reaches.</param>
public sealed record DataMapSectionColumn(int Step, string Column);

public sealed record DataMapFilter(string Column, SqlComparison Comparison, string? Value = null);

public sealed record DataMapSort(string Column, bool Descending = false);

/// <summary>Rows shown with every record of <paramref name="Table"/>: those a path of links leads to, or the user's own query.</summary>
public sealed record DataMapSection(string Name, DataMapTableRef Table)
{
    /// <summary>At most this many links one after the other.</summary>
    public const int MaxSteps = 6;

    public string? Tab { get; init; }
    public IReadOnlyList<DataMapStep> Path { get; init; } = [];

    /// <summary>Columns of tables on the way, shown with those of the last one.</summary>
    public IReadOnlyList<DataMapSectionColumn> Columns { get; init; } = [];

    public IReadOnlyList<DataMapFilter> Filters { get; init; } = [];
    public IReadOnlyList<DataMapSort> Sort { get; init; } = [];

    /// <summary>The user's own SELECT, with the record's key columns as parameters; null to follow <see cref="Path"/>.</summary>
    public string? Sql { get; init; }
}

/// <summary>
/// What a person said once about a database (Spec 44 §2): friendly names, links, starting points and sections. It holds names
/// only, never rows or secrets, and doesn't say which connection it is for.
/// </summary>
public sealed record DataMap
{
    public const string TypeId = "sqltools.datamap";
    public const string Extension = "owdatamap";

    /// <summary>Larger files aren't read.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    private const string Format = "objectworld.datamap";
    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Something this version doesn't know would be lost by the next save, so such a file isn't opened.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public IReadOnlyList<DataMapTable> Tables { get; init; } = [];
    public IReadOnlyList<DataMapLink> Links { get; init; } = [];
    public IReadOnlyList<DataMapStart> Starts { get; init; } = [];
    public IReadOnlyList<DataMapSection> Sections { get; init; } = [];

    /// <summary>Signatures of links that aren't wanted: dismissed suggestions, and foreign keys taken out.</summary>
    public IReadOnlyList<string> Dismissed { get; init; } = [];

    public DataMapTable? Find(DataMapTableRef table) => Tables.FirstOrDefault(t => t.Table == table);

    public DataMapLink? FindLink(string id) => Links.FirstOrDefault(l => l.Id == id);

    /// <summary>An ID for a new link that says what it connects, and adds it to those in use.</summary>
    public static string FreeLinkId(HashSet<string> used, DataMapTableRef from, IReadOnlyList<string> columns, DataMapTableRef to)
    {
        var name = $"{from.Name}.{string.Join("+", columns)}>{to.Name}";
        var id = name;
        for (var n = 2; !used.Add(id); n++)
            id = $"{name} {n}";
        return id;
    }

    private sealed record Document(string Format, int Version, DataMap Map);

    public byte[] Write() => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Document(Format, Version, this), Options) + "\n");

    /// <summary>Null, with the reason, when the file isn't a whole map this version understands: it must then not be changed.</summary>
    public static DataMap? Read(ReadOnlyMemory<byte> bytes, out string? error)
    {
        error = null;
        try
        {
            if (bytes.Length > MaxBytes)
                throw new FormatException("it is too large");
            if (bytes.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
                bytes = bytes[3..];
            using (var json = JsonDocument.Parse(bytes))
            {
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != Format)
                    throw new FormatException("it isn't an ObjectWorld data map");
                if (!root.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number) || number > Version)
                    throw new FormatException("it was made by a newer version of ObjectWorld");
            }
            var map = JsonSerializer.Deserialize<Document>(bytes.Span, Options)!.Map;
            return map.Check() is { } problem ? throw new FormatException(problem) : map;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            error = $"The data map can't be read: {ex.Message}";
            return null;
        }
    }

    /// <summary>What makes the map impossible, whatever the database; null when it is sound.</summary>
    public string? Check()
    {
        if (Tables.GroupBy(t => t.Table).FirstOrDefault(g => g.Count() > 1) is { } table)
            return $"the table {table.Key} is there twice";
        if (Links.GroupBy(l => l.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } id)
            return $"two links have the ID '{id.Key}'";
        if (Links.FirstOrDefault(l => l.FromColumns.Count == 0 || l.FromColumns.Count != l.ToColumns.Count) is { } link)
            return $"the link '{link.Id}' needs as many columns on both sides";
        if (Sections.FirstOrDefault(s => s.Path.Count > DataMapSection.MaxSteps) is { } section)
            return $"the section '{section.Name}' has more than {DataMapSection.MaxSteps} steps";
        return null;
    }
}
