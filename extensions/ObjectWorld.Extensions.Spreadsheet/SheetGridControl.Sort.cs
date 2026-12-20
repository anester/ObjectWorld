using System.Globalization;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>One column to sort by (an absolute column number) and its direction.</summary>
public readonly record struct SortKey(int Column, bool Descending);

// Sort (Spec 37 §8): stable, numbers before text, empty cells last, formulas move with their row.
public sealed partial class SheetGridControl
{
    /// <summary>
    /// The block of filled cells around a cell (what a sort works on when one cell is selected): the range grows over neighbours,
    /// diagonals included, as in Excel.
    /// </summary>
    public static CellRange CurrentRegion(Sheet sheet, CellAddress around)
    {
        var (r1, r2, c1, c2) = (around.Row, around.Row, around.Column, around.Column);
        var cells = sheet.Cells.Where(c => !c.Value.Value.IsEmpty || c.Value.Formula is not null).Select(c => c.Key).ToHashSet();
        bool Touches() =>
            cells.Any(a => (a.Row < r1 || a.Row > r2 || a.Column < c1 || a.Column > c2) && a.Row >= r1 - 1 && a.Row <= r2 + 1 && a.Column >= c1 - 1 && a.Column <= c2 + 1);
        while (Touches())
        {
            foreach (var a in cells.Where(a => a.Row >= r1 - 1 && a.Row <= r2 + 1 && a.Column >= c1 - 1 && a.Column <= c2 + 1).ToList())
            {
                r1 = Math.Min(r1, a.Row);
                r2 = Math.Max(r2, a.Row);
                c1 = Math.Min(c1, a.Column);
                c2 = Math.Max(c2, a.Column);
            }
        }
        return new CellRange(new CellAddress(r1, c1), new CellAddress(r2, c2));
    }

    /// <summary>True when the first row looks like column titles: all text, and below it some column holds something other than text.</summary>
    public static bool LooksLikeHeader(Sheet sheet, CellRange range)
    {
        if (range.LastRow == range.FirstRow) return false;
        var anyDifferent = false;
        for (var c = range.FirstColumn; c <= range.LastColumn; c++)
        {
            var title = sheet.Get(new CellAddress(range.FirstRow, c));
            if (title is null || title.Formula is not null || title.Value.Kind != CellValueKind.Text) return false;
            var below = sheet.Get(new CellAddress(range.FirstRow + 1, c));
            if (below is not null && !below.Value.IsEmpty && below.Value.Kind != CellValueKind.Text) anyDifferent = true;
        }
        return anyDifferent;
    }

    private static int Rank(Cell? cell)
    {
        if (cell is null || cell.Value.IsEmpty) return 4;
        return cell.Value.Kind switch { CellValueKind.Number => 0, CellValueKind.Text => 1, CellValueKind.Boolean => 2, _ => 3 };
    }

    /// <summary>Compares two cells for sorting. Empty cells are not compared here: they always go last.</summary>
    private static int Compare(Cell? a, Cell? b)
    {
        var (ra, rb) = (Rank(a), Rank(b));
        if (ra != rb) return ra.CompareTo(rb);
        return ra switch
        {
            0 => a!.Value.Number.CompareTo(b!.Value.Number),
            1 => string.Compare(a!.Value.Text, b!.Value.Text, StringComparison.OrdinalIgnoreCase) is var c and not 0 ? c : string.CompareOrdinal(a.Value.Text, b.Value.Text),
            2 => a!.Value.Flag.CompareTo(b!.Value.Flag),
            3 => string.CompareOrdinal(a!.Value.Text, b!.Value.Text),
            _ => 0,
        };
    }

    /// <summary>The cells a sort would work on: the selection, or the block of filled cells around the active cell when one cell is selected.</summary>
    public CellRange SortRange => Selection.Ranges.Count == 1 && !Selection.Last.IsSingleCell ? Clamped(Selection.Last) : CurrentRegion(_sheet, Selection.Active);

    /// <summary>Whether the first row of <see cref="SortRange"/> looks like titles.</summary>
    public bool SortRangeHasHeader => LooksLikeHeader(_sheet, SortRange);

    /// <summary>
    /// Sorts the selected range (or the region around the active cell when one cell is selected) by the keys, in one undo step.
    /// <paramref name="hasHeader"/> says whether the first row is titles that stay put; null looks at the cells.
    /// </summary>
    public bool Sort(IReadOnlyList<SortKey> keys, bool? hasHeader = null)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        if (keys.Count == 0) return false;
        if (IsEditing && !Commit()) return false;
        var range = SortRange;
        if (range.IsSingleCell) { Notice = "There is nothing to sort here."; return false; }
        var header = hasHeader ?? LooksLikeHeader(_sheet, range);
        var first = range.FirstRow + (header ? 1 : 0);
        var count = range.LastRow - first + 1;
        if (count < 2) return true;
        foreach (var key in keys)
            if (key.Column < range.FirstColumn || key.Column > range.LastColumn)
            {
                Notice = $"Column {CellAddress.ColumnName(key.Column)} is not in the range {range} that is being sorted.";
                return false;
            }
        var rows = Enumerable.Range(0, count).Select(i => first + i).ToList();
        var width = range.LastColumn - range.FirstColumn + 1;
        var snapshot = rows.ToDictionary(r => r, r => Enumerable.Range(0, width).Select(c => _sheet.Get(new CellAddress(r, range.FirstColumn + c))?.Clone()).ToArray());
        int Order(int x, int y)
        {
            foreach (var key in keys)
            {
                var a = snapshot[x][key.Column - range.FirstColumn];
                var b = snapshot[y][key.Column - range.FirstColumn];
                var (ea, eb) = (Rank(a) == 4, Rank(b) == 4);
                if (ea || eb)
                {
                    if (ea && eb) continue;
                    return ea ? 1 : -1;
                }
                var c = Compare(a, b);
                if (c != 0) return key.Descending ? -c : c;
            }
            return 0;
        }
        var sorted = rows.Select((r, i) => (Row: r, Index: i)).OrderBy(t => t, Comparer<(int Row, int Index)>.Create((x, y) => Order(x.Row, y.Row) is var c and not 0 ? c : x.Index.CompareTo(y.Index))).Select(t => t.Row).ToList();
        try
        {
            Log.Run(() =>
            {
                for (var i = 0; i < count; i++)
                {
                    var from = sorted[i];
                    var to = first + i;
                    for (var c = 0; c < width; c++)
                    {
                        var address = new CellAddress(to, range.FirstColumn + c);
                        var cell = snapshot[from][c];
                        if (cell is null) { Put(address, new Cell()); continue; }
                        if (cell.Formula is { } f && from != to) cell.Formula = FormulaReferences.Shift(f, to - from, 0);
                        Put(address, cell);
                    }
                }
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        CellsChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    /// <summary>A to Z or Z to A by the active cell's column.</summary>
    public bool SortByActiveColumn(bool descending) => Sort([new SortKey(Selection.Active.Column, descending)]);

    /// <summary>Reads <c>B, C desc, A</c> into keys (column letters, optional <c>asc</c> or <c>desc</c>), or null when it makes no sense.</summary>
    public static List<SortKey>? ParseSortSpec(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var keys = new List<SortKey>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var column = CellAddress.ParseColumn(words[0]);
            if (column == 0 || words.Length > 2) return null;
            var descending = false;
            if (words.Length == 2)
            {
                if (words[1].Equals("desc", StringComparison.OrdinalIgnoreCase)) descending = true;
                else if (!words[1].Equals("asc", StringComparison.OrdinalIgnoreCase)) return null;
            }
            keys.Add(new SortKey(column, descending));
        }
        return keys.Count == 0 ? null : keys;
    }
}
