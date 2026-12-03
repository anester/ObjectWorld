using System.Globalization;
using System.Text;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.DataGrid;

/// <summary>
/// What the grid shows for a result and its settings: visible columns, row order and cell text.
/// Pure and immutable, so it is testable without a UI. Sorting reorders indices; the result is untouched.
/// </summary>
public sealed class GridModel
{
    private readonly int[] _columnIndexes;

    public GridModel(DataResult? result, string columns, string sortColumn, bool sortDescending)
    {
        Result = result;
        if (result is null)
        {
            _columnIndexes = [];
            RowOrder = [];
            return;
        }

        var requested = columns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _columnIndexes = requested.Length == 0
            ? [.. Enumerable.Range(0, result.Columns.Count)]
            : [.. requested.Select(name => IndexOf(result, name)).Where(i => i >= 0)];
        MissingColumns = [.. requested.Where(name => IndexOf(result, name) < 0)];

        var order = Enumerable.Range(0, result.RowCount).ToArray();
        var sortIndex = sortColumn.Length > 0 ? IndexOf(result, sortColumn) : -1;
        if (sortIndex >= 0)
        {
            // Stable sort, nulls last in both directions.
            var comparer = Comparer<int>.Create((a, b) =>
            {
                var x = result.GetValue(a, sortIndex);
                var y = result.GetValue(b, sortIndex);
                if (x.IsNull || y.IsNull)
                    return x.IsNull == y.IsNull ? 0 : x.IsNull ? 1 : -1;
                var c = Compare(x, y);
                return sortDescending ? -c : c;
            });
            order = [.. order.Order(comparer)];
            SortColumnIndex = Array.IndexOf(_columnIndexes, sortIndex);
        }
        RowOrder = order;
    }

    public DataResult? Result { get; }

    /// <summary>Row indexes into <see cref="Result"/>, in display order.</summary>
    public IReadOnlyList<int> RowOrder { get; }

    public IReadOnlyList<string> ColumnNames => [.. _columnIndexes.Select(i => Result!.Columns[i].Name)];

    /// <summary>Requested column names the result doesn't have.</summary>
    public IReadOnlyList<string> MissingColumns { get; } = [];

    /// <summary>Position of the sort column among the visible columns, or -1.</summary>
    public int SortColumnIndex { get; } = -1;

    public string CellText(int displayRow, int displayColumn) =>
        Format(Result!.GetValue(RowOrder[displayRow], _columnIndexes[displayColumn]));

    /// <summary>The source row (all columns, not just visible ones) as a map, for <c>RowSelected</c> event data.</summary>
    public WorldValue RowAsMap(int displayRow)
    {
        var row = RowOrder[displayRow];
        return WorldValue.Map(Result!.Columns.Select((c, i) => new KeyValuePair<string, WorldValue>(c.Name, Result.GetValue(row, i))));
    }

    /// <summary>Tab-separated text with a header line, for the clipboard (pastes into spreadsheets).</summary>
    public string ToTsv(IEnumerable<int> displayRows)
    {
        var text = new StringBuilder();
        text.AppendJoin('\t', ColumnNames.Select(Clean)).Append('\n');
        foreach (var r in displayRows)
            text.AppendJoin('\t', Enumerable.Range(0, _columnIndexes.Length).Select(c => Clean(CellText(r, c)))).Append('\n');
        return text.ToString();
    }

    public string Footer(DateTimeOffset? now = null)
    {
        if (Result is null)
            return "No data. Set this grid's source to a query or other data source, then run it.";
        var rows = $"{Result.RowCount:N0} row{(Result.RowCount == 1 ? "" : "s")}";
        var truncated = Result.Truncated ? " (truncated: the source has more)" : "";
        var missing = MissingColumns.Count > 0 ? $" · unknown columns: {string.Join(", ", MissingColumns)}" : "";
        return $"{rows}{truncated} · updated {Result.ProducedAt.ToLocalTime():HH:mm:ss}{missing}";
    }

    public static string Format(WorldValue value) => value switch
    {
        NullValue => "",
        StringValue s => s.Value,
        DoubleValue d => d.Value.ToString("G", CultureInfo.CurrentCulture),
        IntValue i => i.Value.ToString("N0", CultureInfo.CurrentCulture),
        DateTimeValue t => t.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture),
        _ => value.ToString() ?? "",
    };

    private static string Clean(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static int IndexOf(DataResult result, string name)
    {
        for (var i = 0; i < result.Columns.Count; i++)
        {
            if (string.Equals(result.Columns[i].Name, name, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static int Compare(WorldValue x, WorldValue y) => (x, y) switch
    {
        (IntValue a, IntValue b) => a.Value.CompareTo(b.Value),
        (IntValue or DoubleValue, IntValue or DoubleValue) => x.AsDouble().CompareTo(y.AsDouble()),
        (StringValue a, StringValue b) => string.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase),
        (DateTimeValue a, DateTimeValue b) => a.Value.CompareTo(b.Value),
        (BoolValue a, BoolValue b) => a.Value.CompareTo(b.Value),
        _ => x.Kind != y.Kind ? x.Kind.CompareTo(y.Kind) : string.CompareOrdinal(Format(x), Format(y)),
    };
}
