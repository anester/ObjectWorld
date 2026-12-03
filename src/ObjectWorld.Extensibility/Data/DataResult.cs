using System.Globalization;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Data;

/// <param name="Kind">The kind every non-null cell has, or <see cref="ValueKind.Null"/> when mixed or all null.</param>
public sealed record DataColumn(string Name, ValueKind Kind);

/// <summary>
/// An immutable table of tagged world values: the shared result type for queries, commands and API
/// calls (extensibility spec §5.1). Results are transient: they live in runtimes and data sources, and
/// are never saved with the world unless a script stores <see cref="ToWorldValue"/> in a property.
/// </summary>
public sealed class DataResult
{
    public const int DefaultMaxRows = 100_000;
    public const int MaxColumns = 1_000;

    private readonly WorldValue[] _cells;

    internal DataResult(IReadOnlyList<DataColumn> columns, WorldValue[] cells, int rowCount, bool truncated, DateTimeOffset producedAt)
    {
        Columns = columns;
        _cells = cells;
        RowCount = rowCount;
        Truncated = truncated;
        ProducedAt = producedAt;
    }

    public static DataResult Empty { get; } = new([], [], 0, false, DateTimeOffset.UnixEpoch);

    public IReadOnlyList<DataColumn> Columns { get; }
    public int RowCount { get; }

    /// <summary>True when the source had more rows than the cap; only the first rows are kept.</summary>
    public bool Truncated { get; }

    public DateTimeOffset ProducedAt { get; }

    public WorldValue GetValue(int row, int column)
    {
        if ((uint)row >= (uint)RowCount)
            throw new ArgumentOutOfRangeException(nameof(row));
        if ((uint)column >= (uint)Columns.Count)
            throw new ArgumentOutOfRangeException(nameof(column));
        return _cells[row * Columns.Count + column];
    }

    public WorldValue GetValue(int row, string column) => GetValue(row, IndexOf(column));

    public int IndexOf(string column)
    {
        for (var i = 0; i < Columns.Count; i++)
        {
            if (string.Equals(Columns[i].Name, column, StringComparison.Ordinal))
                return i;
        }
        throw new KeyNotFoundException($"No column named '{column}'.");
    }

    public IReadOnlyList<WorldValue> GetRow(int row) => [.. Enumerable.Range(0, Columns.Count).Select(c => GetValue(row, c))];

    /// <summary>
    /// The first <paramref name="maxRows"/> rows as a list of maps (column name → value), for storing a
    /// small result in a property or passing it in event data. Bounded by the normal value limits.
    /// </summary>
    public WorldValue ToWorldValue(int maxRows = 1000) =>
        WorldValue.List(Enumerable.Range(0, Math.Min(RowCount, Math.Min(maxRows, ValueLimits.MaxCollectionCount)))
            .Select(r => WorldValue.Map(Columns.Select((c, i) => new KeyValuePair<string, WorldValue>(c.Name, GetValue(r, i))))));

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{RowCount} row{(RowCount == 1 ? "" : "s")} × {Columns.Count} column{(Columns.Count == 1 ? "" : "s")}{(Truncated ? " (truncated)" : "")}");

    /// <summary>
    /// Builds a result from rows of named values, e.g. a JSON array of objects. Columns appear in
    /// first-seen order; a row missing a column gets null.
    /// </summary>
    public static DataResult FromRows(IEnumerable<IReadOnlyDictionary<string, WorldValue>> rows, DateTimeOffset producedAt, int maxRows = DefaultMaxRows)
    {
        var materialized = new List<IReadOnlyDictionary<string, WorldValue>>();
        var truncated = false;
        foreach (var row in rows)
        {
            if (materialized.Count >= maxRows)
            {
                truncated = true;
                break;
            }
            materialized.Add(row);
        }

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in materialized.SelectMany(r => r.Keys))
        {
            if (seen.Add(name))
                names.Add(name);
        }

        var builder = new DataResultBuilder(names.Select(n => new DataColumn(n, ValueKind.Null)), maxRows);
        foreach (var row in materialized)
            builder.AddRow([.. names.Select(n => row.TryGetValue(n, out var v) ? v : WorldValue.Null)]);
        return builder.Build(producedAt, truncated);
    }
}

/// <summary>Accumulates rows for a <see cref="DataResult"/>, enforcing the row cap.</summary>
public sealed class DataResultBuilder
{
    private readonly List<DataColumn> _columns;
    private readonly ValueKind?[] _observedKinds;
    private readonly List<WorldValue> _cells = [];
    private readonly int _maxRows;
    private int _rows;
    private bool _truncated;

    /// <param name="columns">Column names; declared kinds are refined from the data when Null.</param>
    public DataResultBuilder(IEnumerable<DataColumn> columns, int maxRows = DataResult.DefaultMaxRows)
    {
        _columns = [.. columns];
        if (_columns.Count > DataResult.MaxColumns)
            throw new ArgumentException($"A result can have at most {DataResult.MaxColumns} columns.", nameof(columns));
        if (_columns.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != _columns.Count)
            throw new ArgumentException("Column names must be unique.", nameof(columns));
        _observedKinds = new ValueKind?[_columns.Count];
        _maxRows = maxRows > 0 ? maxRows : throw new ArgumentOutOfRangeException(nameof(maxRows));
    }

    public int RowCount => _rows;
    public bool IsFull => _rows >= _maxRows;

    /// <summary>Adds a row. Returns false, and marks the result truncated, once the cap is reached.</summary>
    public bool AddRow(params WorldValue[] values)
    {
        if (values.Length != _columns.Count)
            throw new ArgumentException($"Expected {_columns.Count} values, got {values.Length}.", nameof(values));
        if (IsFull)
        {
            _truncated = true;
            return false;
        }
        for (var i = 0; i < values.Length; i++)
        {
            var value = values[i] ?? WorldValue.Null;
            if (!value.IsNull)
                _observedKinds[i] = Merge(_observedKinds[i], value.Kind);
            _cells.Add(value);
        }
        _rows++;
        return true;
    }

    /// <summary>
    /// Column kind so far plus a new cell's kind. Integers and doubles together make a Double column
    /// (JSON writes 99.0 as 99; SQL decimals may be whole); any other mix is Null (mixed).
    /// </summary>
    private static ValueKind Merge(ValueKind? seen, ValueKind next) => seen switch
    {
        null => next,
        _ when seen == next => next,
        ValueKind.Int when next == ValueKind.Double => ValueKind.Double,
        ValueKind.Double when next == ValueKind.Int => ValueKind.Double,
        _ => ValueKind.Null,
    };

    public DataResult Build(DateTimeOffset producedAt, bool truncated = false)
    {
        var columns = _columns.Select((c, i) => c.Kind != ValueKind.Null ? c : c with { Kind = _observedKinds[i] ?? ValueKind.Null }).ToList();
        return new DataResult(columns, [.. _cells], _rows, _truncated || truncated, producedAt);
    }
}
