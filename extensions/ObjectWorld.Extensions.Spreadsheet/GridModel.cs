namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A block of cells from one corner to the other (both inclusive, any order on input).</summary>
public readonly record struct CellRange
{
    public CellRange(CellAddress a, CellAddress b)
    {
        FirstRow = Math.Min(a.Row, b.Row);
        LastRow = Math.Max(a.Row, b.Row);
        FirstColumn = Math.Min(a.Column, b.Column);
        LastColumn = Math.Max(a.Column, b.Column);
    }

    public int FirstRow { get; }
    public int LastRow { get; }
    public int FirstColumn { get; }
    public int LastColumn { get; }

    public bool IsWholeColumns => FirstRow == 1 && LastRow == SpreadsheetLimits.MaxRows;
    public bool IsWholeRows => FirstColumn == 1 && LastColumn == SpreadsheetLimits.MaxColumns;
    public bool IsSingleCell => FirstRow == LastRow && FirstColumn == LastColumn;

    public bool Contains(CellAddress a) => a.Row >= FirstRow && a.Row <= LastRow && a.Column >= FirstColumn && a.Column <= LastColumn;

    /// <summary>B7, B7:D20, A:A, 3:3 or A1:XFD1048576 as "everything".</summary>
    public override string ToString()
    {
        if (IsWholeColumns && IsWholeRows) return $"A1:{new CellAddress(LastRow, LastColumn)}";
        if (IsWholeColumns) return FirstColumn == LastColumn ? $"{CellAddress.ColumnName(FirstColumn)}:{CellAddress.ColumnName(FirstColumn)}" : $"{CellAddress.ColumnName(FirstColumn)}:{CellAddress.ColumnName(LastColumn)}";
        if (IsWholeRows) return $"{FirstRow}:{LastRow}";
        return IsSingleCell ? new CellAddress(FirstRow, FirstColumn).ToString() : $"{new CellAddress(FirstRow, FirstColumn)}:{new CellAddress(LastRow, LastColumn)}";
    }

    /// <summary>Reads what the name box takes: B7, B7:D20, A:A, A:C, 3:3 or 3:9 (any case).</summary>
    public static bool TryParse(string? text, out CellRange range)
    {
        range = default;
        var t = text?.Trim().Replace("$", "");
        if (string.IsNullOrEmpty(t)) return false;
        var parts = t.Split(':');
        if (parts.Length == 1)
        {
            if (!CellAddress.TryParse(t, out var one)) return false;
            range = new CellRange(one, one);
            return true;
        }
        if (parts.Length != 2) return false;
        if (CellAddress.TryParse(parts[0], out var a) && CellAddress.TryParse(parts[1], out var b))
        {
            range = new CellRange(a, b);
            return true;
        }
        var ca = CellAddress.ParseColumn(parts[0]);
        var cb = CellAddress.ParseColumn(parts[1]);
        if (ca > 0 && cb > 0)
        {
            range = new CellRange(new CellAddress(1, ca), new CellAddress(SpreadsheetLimits.MaxRows, cb));
            return true;
        }
        if (int.TryParse(parts[0], out var ra) && int.TryParse(parts[1], out var rb)
            && ra is >= 1 and <= SpreadsheetLimits.MaxRows && rb is >= 1 and <= SpreadsheetLimits.MaxRows)
        {
            range = new CellRange(new CellAddress(ra, 1), new CellAddress(rb, SpreadsheetLimits.MaxColumns));
            return true;
        }
        return false;
    }
}

/// <summary>
/// Where things are on a sheet in pixels: every row and column has the default size unless the sheet overrides it
/// (or hides it, which makes it zero). Only the overrides are walked, so the whole 1,048,576 by 16,384 grid costs nothing.
/// </summary>
public sealed class GridGeometry(Sheet sheet)
{
    public double ColumnWidth(int column) => Size(sheet.Columns, column, SpreadsheetLimits.DefaultColumnWidth);
    public double RowHeight(int row) => Size(sheet.Rows, row, SpreadsheetLimits.DefaultRowHeight);

    private static double Size(SortedDictionary<int, LineInfo> lines, int index, double fallback) =>
        lines.TryGetValue(index, out var info) ? info.Hidden ? 0 : info.Size ?? fallback : fallback;

    /// <summary>The x of a column's left edge, from the left of column A.</summary>
    public double ColumnLeft(int column) => Offset(sheet.Columns, column, SpreadsheetLimits.DefaultColumnWidth);

    /// <summary>The y of a row's top edge, from the top of row 1.</summary>
    public double RowTop(int row) => Offset(sheet.Rows, row, SpreadsheetLimits.DefaultRowHeight);

    public double TotalWidth => ColumnLeft(SpreadsheetLimits.MaxColumns + 1);
    public double TotalHeight => RowTop(SpreadsheetLimits.MaxRows + 1);

    private static double Offset(SortedDictionary<int, LineInfo> lines, int index, double fallback)
    {
        var total = (index - 1) * fallback;
        foreach (var (i, info) in lines)
        {
            if (i >= index) break;
            total += (info.Hidden ? 0 : info.Size ?? fallback) - fallback;
        }
        return total;
    }

    /// <summary>The column holding x (clamped to the grid), skipping hidden ones.</summary>
    public int ColumnAt(double x) => Find(sheet.Columns, x, SpreadsheetLimits.DefaultColumnWidth, SpreadsheetLimits.MaxColumns);

    public int RowAt(double y) => Find(sheet.Rows, y, SpreadsheetLimits.DefaultRowHeight, SpreadsheetLimits.MaxRows);

    private static int Find(SortedDictionary<int, LineInfo> lines, double position, double fallback, int max)
    {
        if (position <= 0) return 1;
        // Walk the overrides in order, jumping over the stretches of default size between them.
        var start = 0.0; // position of the start of `index`
        var index = 1;
        foreach (var (i, info) in lines)
        {
            if (i > max) break;
            var gap = i - index;
            if (gap > 0)
            {
                var end = start + gap * fallback;
                if (position < end) return index + (int)Math.Floor((position - start) / fallback);
                start = end;
                index = i;
            }
            var size = info.Hidden ? 0 : info.Size ?? fallback;
            if (position < start + size) return index;
            start += size;
            index = i + 1;
        }
        if (index > max) return max;
        return (int)Math.Min(max, index + Math.Floor((position - start) / fallback));
    }

    public bool IsHiddenRow(int row) => sheet.Rows.TryGetValue(row, out var i) && i.Hidden;
    public bool IsHiddenColumn(int column) => sheet.Columns.TryGetValue(column, out var i) && i.Hidden;
}

/// <summary>One active cell plus any number of ranges, as in Excel. The active cell is inside the last range.</summary>
public sealed class GridSelection
{
    private readonly List<CellRange> _ranges = [new CellRange(new CellAddress(1, 1), new CellAddress(1, 1))];
    private CellAddress _anchor = new(1, 1);

    public CellAddress Active { get; private set; } = new(1, 1);
    public IReadOnlyList<CellRange> Ranges => _ranges;
    public CellRange Last => _ranges[^1];

    /// <summary>The corner of the last range opposite the anchor: the cell Shift+Arrow moves.</summary>
    public CellAddress ExtentEnd => new(
        Last.FirstRow == _anchor.Row ? Last.LastRow : Last.FirstRow,
        Last.FirstColumn == _anchor.Column ? Last.LastColumn : Last.FirstColumn);

    public event Action? Changed;

    /// <summary>Selects one cell, dropping other ranges.</summary>
    public void Select(CellAddress cell)
    {
        Active = _anchor = Clamp(cell);
        _ranges.Clear();
        _ranges.Add(new CellRange(Active, Active));
        Changed?.Invoke();
    }

    /// <summary>Makes the last range run from where the selection started to <paramref name="to"/>.</summary>
    public void Extend(CellAddress to)
    {
        _ranges[^1] = new CellRange(_anchor, Clamp(to));
        Changed?.Invoke();
    }

    /// <summary>Starts another range (Ctrl+click) with this cell active.</summary>
    public void AddRange(CellAddress cell)
    {
        Active = _anchor = Clamp(cell);
        _ranges.Add(new CellRange(Active, Active));
        Changed?.Invoke();
    }

    public void SelectRange(CellRange range, CellAddress? active = null, bool add = false)
    {
        if (!add) _ranges.Clear();
        _ranges.Add(range);
        Active = _anchor = active is { } a && range.Contains(a) ? a : new CellAddress(range.FirstRow, range.FirstColumn);
        Changed?.Invoke();
    }

    public void SelectColumns(int from, int to, bool add = false) =>
        SelectRange(new CellRange(new CellAddress(1, from), new CellAddress(SpreadsheetLimits.MaxRows, to)), new CellAddress(1, Math.Min(from, to)), add);

    public void SelectRows(int from, int to, bool add = false) =>
        SelectRange(new CellRange(new CellAddress(from, 1), new CellAddress(to, SpreadsheetLimits.MaxColumns)), new CellAddress(Math.Min(from, to), 1), add);

    public void SelectAll() =>
        SelectRange(new CellRange(new CellAddress(1, 1), new CellAddress(SpreadsheetLimits.MaxRows, SpreadsheetLimits.MaxColumns)), Active);

    public bool IsSelected(CellAddress cell)
    {
        foreach (var r in _ranges) if (r.Contains(cell)) return true;
        return false;
    }

    /// <summary>What the name box shows: the active cell for one cell, the last range otherwise.</summary>
    public string NameBoxText => Last.IsSingleCell ? Active.ToString() : Last.ToString();

    private static CellAddress Clamp(CellAddress a) => new(Math.Clamp(a.Row, 1, SpreadsheetLimits.MaxRows), Math.Clamp(a.Column, 1, SpreadsheetLimits.MaxColumns));
}
