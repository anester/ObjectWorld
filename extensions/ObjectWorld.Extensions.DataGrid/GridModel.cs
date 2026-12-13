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
    private readonly IReadOnlyList<ColorRule> _rules = [];

    /// <param name="filter">Keeps rows where some visible cell matches (see <see cref="Matches"/>).</param>
    /// <param name="columnFilters">By column name: keeps rows where that column's cell matches.</param>
    /// <param name="colorRules">One rule per line, see <see cref="ColorRule"/>.</param>
    public GridModel(DataResult? result, string columns, string sortColumn, bool sortDescending,
        string filter = "", IReadOnlyDictionary<string, string>? columnFilters = null, string colorRules = "")
    {
        Result = result;
        _rules = ColorRule.Parse(colorRules);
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

        var perColumn = (columnFilters ?? new Dictionary<string, string>())
            .Select(f => (Index: IndexOf(result, f.Key), Text: f.Value))
            .Where(f => f.Index >= 0 && f.Text.Length > 0)
            .ToList();
        var order = Enumerable.Range(0, result.RowCount)
            .Where(r => perColumn.All(f => Matches(Format(result.GetValue(r, f.Index)), f.Text)))
            .Where(r => filter.Length == 0 || MatchesRow(result, r, filter))
            .ToArray();
        IsFiltered = perColumn.Count > 0 || filter.Length > 0;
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

    public bool IsFiltered { get; }

    private bool MatchesRow(DataResult result, int row, string filter)
    {
        var cells = _columnIndexes.Select(c => Format(result.GetValue(row, c)));
        // "Not containing" must hold for every cell, the others for any.
        return filter.StartsWith('!') ? cells.All(c => Matches(c, filter)) : cells.Any(c => Matches(c, filter));
    }

    /// <summary>
    /// Whether a cell passes a filter: it contains the text, ignoring case; <c>=text</c> is the whole
    /// cell and <c>!text</c> means it doesn't contain it.
    /// </summary>
    public static bool Matches(string cell, string filter) => filter switch
    {
        ['=', .. var whole] => string.Equals(cell, whole, StringComparison.CurrentCultureIgnoreCase),
        ['!', .. var part] => part.Length == 0 || !cell.Contains(part, StringComparison.CurrentCultureIgnoreCase),
        _ => cell.Contains(filter, StringComparison.CurrentCultureIgnoreCase),
    };

    /// <summary>The colour of the first rule the row matches, or null.</summary>
    public string? RowColor(int displayRow)
    {
        var row = RowOrder[displayRow];
        foreach (var rule in _rules)
        {
            var column = IndexOf(Result!, rule.Column);
            if (column >= 0 && rule.Applies(Result!.GetValue(row, column)))
                return rule.Color;
        }
        return null;
    }

    /// <summary>
    /// The column that identifies a row from one result to the next: the one asked for, else
    /// <c>id</c>, else <c>name</c>, else the first.
    /// </summary>
    public string? KeyColumn(string requested)
    {
        if (Result is null || Result.Columns.Count == 0)
            return null;
        foreach (var name in new[] { requested, "id", "name" })
        {
            if (name.Length > 0 && IndexOf(Result, name) is var i and >= 0)
                return Result.Columns[i].Name;
        }
        return Result.Columns[0].Name;
    }

    /// <summary>The row's value in the key column.</summary>
    public WorldValue KeyOf(int displayRow, string keyColumn) => Result!.GetValue(RowOrder[displayRow], IndexOf(Result!, keyColumn));

    /// <summary>The display row with that key, or -1.</summary>
    public int FindRow(string keyColumn, WorldValue key)
    {
        for (var r = 0; r < RowOrder.Count; r++)
        {
            if (KeyOf(r, keyColumn).Equals(key))
                return r;
        }
        return -1;
    }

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
        var shown = IsFiltered ? $"{RowOrder.Count:N0} of " : "";
        var rows = $"{shown}{Result.RowCount:N0} row{(Result.RowCount == 1 ? "" : "s")}";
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
