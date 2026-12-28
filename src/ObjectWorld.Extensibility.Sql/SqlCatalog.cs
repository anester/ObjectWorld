using System.Globalization;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

/// <param name="DataType">The type's name without its length, e.g. <c>nvarchar</c>.</param>
public sealed record SqlColumnInfo(string Name, string DataType)
{
    /// <summary>Longest text (in characters) or binary value (in bytes); null when the type has none, or no limit.</summary>
    public int? MaxLength { get; init; }

    /// <summary>All digits of an exact number.</summary>
    public int? Precision { get; init; }

    /// <summary>Digits after the decimal point, of a number or of a time's seconds.</summary>
    public int? Scale { get; init; }

    public bool Nullable { get; init; } = true;

    public bool Computed { get; init; }

    /// <summary>The type as people write it: <c>nvarchar(50)</c>, <c>decimal(10,2)</c>.</summary>
    public string DisplayType =>
        MaxLength is { } length ? $"{DataType}({length})"
        : Precision is { } precision ? $"{DataType}({precision},{Scale ?? 0})"
        : Scale is { } scale ? $"{DataType}({scale})"
        : DataType;
}

/// <summary>A primary key, unique key or index, with its columns in order.</summary>
/// <param name="IsUnique">No two rows have the same values. False for an index that covers only some rows.</param>
public sealed record SqlKeyInfo(string Name, IReadOnlyList<string> Columns, bool IsUnique);

public sealed record SqlTableInfo(string Schema, string Name, bool IsView, IReadOnlyList<SqlColumnInfo> Columns)
{
    public string DisplayName => $"{Schema}.{Name}";

    public SqlKeyInfo? PrimaryKey { get; init; }

    /// <summary>Unique keys and indexes, without the primary key.</summary>
    public IReadOnlyList<SqlKeyInfo> Indexes { get; init; } = [];

    /// <summary>Whether an index, or the primary key, begins with these columns, in any order.</summary>
    public bool IsIndexed(IReadOnlyCollection<string> columns) =>
        Indexes.Concat(PrimaryKey is null ? [] : [PrimaryKey]).Any(i => i.Columns.Count >= columns.Count && i.Columns.Take(columns.Count).All(columns.Contains));
}

/// <summary>A foreign key: <paramref name="Columns"/> point at <paramref name="TargetColumns"/>, pair by pair.</summary>
public sealed record SqlForeignKeyInfo(
    string Name, string Schema, string Table, IReadOnlyList<string> Columns,
    string TargetSchema, string TargetTable, IReadOnlyList<string> TargetColumns);

/// <param name="Truncated">More than <see cref="SqlConnectionRuntime.MaxSchemaColumns"/> columns; the last tables are missing.</param>
public sealed record SqlSchema(IReadOnlyList<SqlTableInfo> Tables, bool Truncated)
{
    public IReadOnlyList<SqlForeignKeyInfo> ForeignKeys { get; init; } = [];

    /// <summary>What is missing and why, in sentences for people.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public SqlTableInfo? Find(string schema, string table) => Tables.FirstOrDefault(t => t.Schema == schema && t.Name == table);
}

/// <summary>Reads a database's catalog with the dialect's queries. Only the columns must succeed; what else fails becomes a note.</summary>
public static class SqlCatalog
{
    public static async Task<SqlSchema> ReadAsync(SqlDialect dialect, SqlSettings settings, TimeProvider time, CancellationToken cancellationToken)
    {
        settings = settings with { ReadOnly = true, MaxRows = SqlConnectionRuntime.MaxSchemaColumns };
        var notes = new List<string>();

        var columns = await Query(dialect.SchemaQuery).ConfigureAwait(false);
        var keys = await Part(dialect.KeysQuery, "Keys and indexes").ConfigureAwait(false);
        var links = await Part(dialect.ForeignKeysQuery, "Foreign keys").ConfigureAwait(false);
        if (dialect.CatalogNotesQuery is not null)
            notes.AddRange((await Part(dialect.CatalogNotesQuery, "Notes").ConfigureAwait(false)).Select(r => Text(r, 0)));

        var keysByTable = keys.ToLookup(r => (Text(r, 0), Text(r, 1)));
        var tables = new List<SqlTableInfo>();
        foreach (var group in Rows(columns).GroupBy(r => (Schema: Text(r, 0), Name: Text(r, 1))))
        {
            var tableKeys = keysByTable[group.Key].GroupBy(r => (Name: Text(r, 2), Kind: Text(r, 3)))
                .Select(k => (k.Key.Kind, Key: new SqlKeyInfo(k.Key.Name, [.. k.Select(r => Text(r, 4))], k.Key.Kind is "PRIMARY" or "UNIQUE")))
                .ToList();
            tables.Add(new SqlTableInfo(group.Key.Schema, group.Key.Name, Text(group.First(), 2).Contains("VIEW", StringComparison.OrdinalIgnoreCase), [.. group.Select(Column)])
            {
                PrimaryKey = tableKeys.Where(k => k.Kind == "PRIMARY").Select(k => k.Key).FirstOrDefault(),
                Indexes = [.. tableKeys.Where(k => k.Kind != "PRIMARY").Select(k => k.Key)],
            });
        }

        var foreignKeys = links
            .GroupBy(r => (Name: Text(r, 0), Schema: Text(r, 1), Table: Text(r, 2), TargetSchema: Text(r, 4), TargetTable: Text(r, 5)))
            .Select(g => new SqlForeignKeyInfo(g.Key.Name, g.Key.Schema, g.Key.Table, [.. g.Select(r => Text(r, 3))], g.Key.TargetSchema, g.Key.TargetTable, [.. g.Select(r => Text(r, 6))]));
        return new SqlSchema(tables, columns.Truncated) { ForeignKeys = [.. foreignKeys], Notes = notes };

        async Task<DataResult> Query(string sql) =>
            (await SqlExecutor.QueryAsync(dialect, settings, sql, new Dictionary<string, WorldValue>(), time, cancellationToken).ConfigureAwait(false)).Result;

        async Task<IReadOnlyList<IReadOnlyList<WorldValue>>> Part(string? sql, string what)
        {
            if (sql is null)
            {
                notes.Add($"{what} are not read from {dialect.Name}.");
                return [];
            }
            try
            {
                var result = await Query(sql).ConfigureAwait(false);
                if (result.Truncated)
                    notes.Add($"{what}: only the first {settings.MaxRows:N0} rows were read.");
                return [.. Rows(result)];
            }
            catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                notes.Add($"{what} could not be read: {ex.Message}");
                return [];
            }
        }
    }

    private static IEnumerable<IReadOnlyList<WorldValue>> Rows(DataResult result) => Enumerable.Range(0, result.RowCount).Select(result.GetRow);

    /// <summary>The first five values are always there; a dialect may leave out the rest.</summary>
    private static SqlColumnInfo Column(IReadOnlyList<WorldValue> row) => new(Text(row, 3), Text(row, 4))
    {
        MaxLength = Number(row, 5) is > 0 and var length ? length : null,
        Precision = Number(row, 6),
        Scale = Number(row, 7),
        Nullable = Number(row, 8) != 0,
        Computed = Number(row, 9) is not (null or 0),
    };

    private static string Text(IReadOnlyList<WorldValue> row, int i) => i < row.Count && row[i] is StringValue s ? s.Value : "";

    private static int? Number(IReadOnlyList<WorldValue> row, int i) => i >= row.Count ? null : row[i] switch
    {
        IntValue n => (int)n.Value,
        DoubleValue d => (int)d.Value,
        BoolValue b => b.Value ? 1 : 0,
        StringValue s when int.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };
}
