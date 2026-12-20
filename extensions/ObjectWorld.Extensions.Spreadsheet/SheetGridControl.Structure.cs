using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;

namespace ObjectWorld.Extensions.Spreadsheet;

// Rows and columns (Spec 37 §5): insert, delete, size, hide, autofit. Every operation is one undo step.
public sealed partial class SheetGridControl
{
    /// <summary>The sizes, hidden state and frozen panes of a sheet at one moment, so a step can be taken back.</summary>
    private sealed class LinesSnapshot
    {
        private readonly Dictionary<int, LineInfo> _rows;
        private readonly Dictionary<int, LineInfo> _columns;
        private readonly int _frozenRows;
        private readonly int _frozenColumns;

        private LinesSnapshot(Sheet sheet)
        {
            _rows = sheet.Rows.ToDictionary(e => e.Key, e => Copy(e.Value));
            _columns = sheet.Columns.ToDictionary(e => e.Key, e => Copy(e.Value));
            _frozenRows = sheet.FrozenRows;
            _frozenColumns = sheet.FrozenColumns;
        }

        public static LinesSnapshot Of(Sheet sheet) => new(sheet);

        public void Restore(Sheet sheet)
        {
            Fill(sheet.Rows, _rows);
            Fill(sheet.Columns, _columns);
            sheet.FrozenRows = _frozenRows;
            sheet.FrozenColumns = _frozenColumns;
        }

        private static LineInfo Copy(LineInfo i) => new()
        {
            Size = i.Size, Hidden = i.Hidden, Style = i.Style,
            Extra = i.Extra is null ? null : new SortedDictionary<string, JsonNode?>(i.Extra.ToDictionary(e => e.Key, e => e.Value?.DeepClone()), StringComparer.Ordinal),
        };

        private static void Fill(SortedDictionary<int, LineInfo> target, Dictionary<int, LineInfo> source)
        {
            target.Clear();
            foreach (var (k, v) in source) target[k] = Copy(v);
        }
    }

    /// <summary>The width of a text in pixels, as drawn. Replaceable so tests need no fonts.</summary>
    public Func<string, double>? MeasureText { get; set; }

    private double Measure(string text) => text.Length == 0 ? 0 : MeasureText is { } m ? m(text) : Text(text, 12, false, Avalonia.Media.Brushes.Black).Width;

    /// <summary>The height a row needs for its wrapped text, or null when nothing in it wraps (it then goes back to the default height).</summary>
    private double? RowFitHeight(int row)
    {
        var lines = 0;
        foreach (var (address, cell) in _sheet.Cells.Where(c => c.Key.Row == row && c.Value.Style != 0))
        {
            var style = _sheet.Owner.Styles[cell.Style];
            if (!style.Wrap || cell.Value.IsEmpty) continue;
            var available = Math.Max(10, _geometry.ColumnWidth(address.Column) - 6);
            var count = CellText(cell).Split('\n').Sum(part => Math.Max(1, (int)Math.Ceiling(Measure(part) / available)));
            lines = Math.Max(lines, count);
        }
        return lines <= 1 ? null : Math.Min(SpreadsheetLimits.MaxRowHeight, lines * 16 + 4);
    }

    private SortedDictionary<int, LineInfo> LinesOf(bool columns) => columns ? _sheet.Columns : _sheet.Rows;

    /// <summary>Runs a change to sizes and cells as one undo step, with the lines put back if it is undone.</summary>
    private bool Structural(Action change)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        if (IsEditing && !Commit()) return false;
        var sheet = _sheet;
        try
        {
            Log.Run(() =>
            {
                var before = LinesSnapshot.Of(sheet);
                change();
                var after = LinesSnapshot.Of(sheet);
                Log.Record(() => before.Restore(sheet), () => after.Restore(sheet));
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        CopyOutline = null;
        Refresh();
        CellsChanged?.Invoke();
        return true;
    }

    private static void Tidy(SortedDictionary<int, LineInfo> lines, int index)
    {
        if (lines.TryGetValue(index, out var info) && info is { Size: null, Hidden: false, Style: 0 } && (info.Extra is null || info.Extra.Count == 0)) lines.Remove(index);
    }

    private static LineInfo Line(SortedDictionary<int, LineInfo> lines, int index)
    {
        if (!lines.TryGetValue(index, out var info)) lines[index] = info = new LineInfo();
        return info;
    }

    // ---- Insert and delete ----

    /// <summary>Inserts <paramref name="count"/> empty rows or columns before <paramref name="at"/>; the cells below or to the right move, and formulas follow.</summary>
    public bool InsertLines(bool columns, int at, int count = 1)
    {
        var max = columns ? SpreadsheetLimits.MaxColumns : SpreadsheetLimits.MaxRows;
        if (count < 1 || at < 1 || at > max) return false;
        return Structural(() =>
        {
            int Index(CellAddress a) => columns ? a.Column : a.Row;
            CellAddress At(CellAddress a, int i) => columns ? new CellAddress(a.Row, i) : new CellAddress(i, a.Column);
            var moving = _sheet.Cells.Where(c => Index(c.Key) >= at).OrderByDescending(c => Index(c.Key)).Select(c => (c.Key, c.Value)).ToList();
            if (moving.Count > 0 && Index(moving[0].Key) + count > max)
                throw new WorkbookException($"Can't insert here: filled cells would be pushed past the last {(columns ? "column" : "row")}.");
            foreach (var (address, cell) in moving)
            {
                var copy = cell.Clone();
                Put(address, new Cell());
                Put(At(address, Index(address) + count), copy);
            }
            var lines = LinesOf(columns);
            var shifted = lines.Where(l => l.Key >= at).ToList();
            foreach (var (k, _) in shifted) lines.Remove(k);
            foreach (var (k, v) in shifted) if (k + count <= max) lines[k + count] = v;
            if (columns) { if (at <= _sheet.FrozenColumns) _sheet.FrozenColumns += count; }
            else if (at <= _sheet.FrozenRows) _sheet.FrozenRows += count;
            FollowStructure(columns, at, count, insert: true);
        }) && SelectInserted(columns, at, count);
    }

    private bool SelectInserted(bool columns, int at, int count)
    {
        var last = at + count - 1;
        if (columns) Selection.SelectColumns(at, last);
        else Selection.SelectRows(at, last);
        return true;
    }

    /// <summary>Deletes rows or columns; the cells after them move up or left, and references into the deleted ones become #REF!.</summary>
    public bool DeleteLines(bool columns, int at, int count = 1)
    {
        var max = columns ? SpreadsheetLimits.MaxColumns : SpreadsheetLimits.MaxRows;
        if (count < 1 || at < 1 || at > max) return false;
        count = Math.Min(count, max - at + 1);
        var end = at + count - 1;
        return Structural(() =>
        {
            int Index(CellAddress a) => columns ? a.Column : a.Row;
            CellAddress At(CellAddress a, int i) => columns ? new CellAddress(a.Row, i) : new CellAddress(i, a.Column);
            foreach (var (address, _) in _sheet.Cells.Where(c => Index(c.Key) >= at && Index(c.Key) <= end).ToList()) Put(address, new Cell());
            foreach (var (address, cell) in _sheet.Cells.Where(c => Index(c.Key) > end).OrderBy(c => Index(c.Key)).Select(c => (c.Key, c.Value)).ToList())
            {
                var copy = cell.Clone();
                Put(address, new Cell());
                Put(At(address, Index(address) - count), copy);
            }
            var lines = LinesOf(columns);
            var moved = lines.Where(l => l.Key >= at).ToList();
            foreach (var (k, _) in moved) lines.Remove(k);
            foreach (var (k, v) in moved) if (k > end) lines[k - count] = v;
            var frozen = columns ? _sheet.FrozenColumns : _sheet.FrozenRows;
            var inFrozen = Math.Max(0, Math.Min(end, frozen) - at + 1);
            if (columns) _sheet.FrozenColumns -= inFrozen; else _sheet.FrozenRows -= inFrozen;
            FollowStructure(columns, at, count, insert: false);
        });
    }

    /// <summary>Rewrites every formula of the workbook for rows or columns that were inserted or deleted on this sheet.</summary>
    private void FollowStructure(bool columns, int at, int count, bool insert)
    {
        var end = at + count - 1;
        int Of(FormulaReference r) => columns ? r.Column : r.Row;
        FormulaReference With(FormulaReference r, int i) => columns ? r with { Column = i } : r with { Row = i };
        (FormulaReference, FormulaReference?)? Move(FormulaReference first, FormulaReference? second)
        {
            if (insert)
                return (Of(first) >= at ? With(first, Of(first) + count) : first, second is { } s ? Of(s) >= at ? With(s, Of(s) + count) : s : null);
            if (second is not { } other)
            {
                var c = Of(first);
                if (c < at) return (first, null);
                return c <= end ? null : (With(first, c - count), null);
            }
            var c1 = Of(first);
            var c2 = Of(other);
            var lo = Math.Min(c1, c2);
            var hi = Math.Max(c1, c2);
            if (lo >= at && hi <= end) return null;
            var newLo = lo < at ? lo : lo <= end ? at : lo - count;
            var newHi = hi < at ? hi : hi <= end ? at - 1 : hi - count;
            return c1 <= c2 ? (With(first, newLo), With(other, newHi)) : (With(first, newHi), With(other, newLo));
        }
        foreach (var sheet in _sheet.Owner.Sheets)
            foreach (var (address, cell) in sheet.Cells.ToList())
            {
                if (cell.Formula is not { } formula) continue;
                var rewritten = FormulaReferences.Rewrite(formula, (first, second) =>
                    string.Equals(first.Sheet ?? sheet.Name, _sheet.Name, StringComparison.OrdinalIgnoreCase) ? Move(first, second) : (first, second));
                if (rewritten == formula) continue;
                var copy = cell.Clone();
                copy.Formula = rewritten;
                Put(sheet, address, copy);
            }
        // Defined names point at cells too: an unqualified reference in a name means the sheet being shown (as when the name is used).
        var namesBefore = _sheet.Owner.Names.ToDictionary(n => n.Key, n => n.Value);
        foreach (var (name, text) in namesBefore)
        {
            var rewritten = FormulaReferences.Rewrite(text, (first, second) =>
                string.Equals(first.Sheet ?? _sheet.Name, _sheet.Name, StringComparison.OrdinalIgnoreCase) ? Move(first, second) : (first, second));
            if (rewritten != text) _sheet.Owner.Names[name] = rewritten;
        }
        var namesAfter = _sheet.Owner.Names.ToDictionary(n => n.Key, n => n.Value);
        if (namesAfter.Count != namesBefore.Count || namesAfter.Any(n => namesBefore[n.Key] != n.Value))
        {
            var book = _sheet.Owner;
            void Set(Dictionary<string, string> names)
            {
                book.Names.Clear();
                foreach (var (k, v) in names) book.Names[k] = v;
            }
            Log.Record(() => Set(namesBefore), () => Set(namesAfter));
        }
    }

    // ---- Size, hide, autofit ----

    /// <summary>The width of a column or the height of a row, as drawn.</summary>
    public double LineSize(bool columns, int index) => columns ? _geometry.ColumnWidth(index) : _geometry.RowHeight(index);

    public bool SetLineSize(bool columns, int first, int last, double size)
    {
        var (min, max) = (SpreadsheetLimits.MinLineSize, columns ? SpreadsheetLimits.MaxColumnWidth : SpreadsheetLimits.MaxRowHeight);
        if (!(size >= min && size <= max))
        {
            Notice = $"A {(columns ? "width" : "height")} is between {min:0} and {max:0}.";
            return false;
        }
        if (last - first >= 100_000)
        {
            Notice = "Size at most 100,000 rows or columns at a time.";
            return false;
        }
        return Structural(() =>
        {
            var lines = LinesOf(columns);
            for (var i = first; i <= last; i++)
            {
                Line(lines, i).Size = size;
                Tidy(lines, i);
            }
        });
    }

    public bool SetHidden(bool columns, int first, int last, bool hidden) => Structural(() =>
    {
        var lines = LinesOf(columns);
        if (!hidden)
        {
            foreach (var i in lines.Keys.Where(k => k >= first && k <= last).ToList())
            {
                lines[i].Hidden = false;
                Tidy(lines, i);
            }
            return;
        }
        if (last - first >= 100_000) throw new WorkbookException("Hide at most 100,000 rows or columns at a time.");
        for (var i = first; i <= last; i++) Line(lines, i).Hidden = true;
    });

    /// <summary>Sizes columns to their widest text (a row goes back to the default height).</summary>
    public bool AutoFit(bool columns, int first, int last) => Structural(() =>
    {
        var lines = LinesOf(columns);
        for (var i = first; i <= Math.Min(last, first + 16_384); i++)
        {
            if (!columns)
            {
                var fit = RowFitHeight(i);
                if (fit is null) { if (lines.TryGetValue(i, out var row)) { row.Size = null; Tidy(lines, i); } }
                else Line(lines, i).Size = fit;
                continue;
            }
            var widest = _sheet.Cells.Where(c => c.Key.Column == i && !c.Value.Value.IsEmpty && !_sheet.Owner.Styles[c.Value.Style].Wrap)
                .Select(c => Measure(CellText(c.Value))).DefaultIfEmpty(0).Max();
            var width = widest == 0 ? SpreadsheetLimits.DefaultColumnWidth : Math.Clamp(Math.Ceiling(widest) + 12, 20, SpreadsheetLimits.MaxColumnWidth);
            Line(lines, i).Size = width;
            Tidy(lines, i);
        }
    });

    /// <summary>What the selection covers when it is whole rows or whole columns.</summary>
    public bool SelectedLines(out bool columns, out int first, out int last)
    {
        columns = false;
        first = last = 0;
        if (Selection.Ranges.Count != 1) return false;
        var r = Selection.Last;
        if (r.IsWholeColumns) { columns = true; first = r.FirstColumn; last = r.LastColumn; return true; }
        if (r.IsWholeRows) { first = r.FirstRow; last = r.LastRow; return true; }
        return false;
    }

    private bool WithSelectedLines(Func<bool, int, int, bool> action)
    {
        if (!SelectedLines(out var columns, out var first, out var last))
        {
            Notice = "Select whole rows or whole columns first (click their headers).";
            return false;
        }
        return action(columns, first, last);
    }

    public bool InsertSelected() => WithSelectedLines((c, f, l) => InsertLines(c, f, l - f + 1));
    public bool DeleteSelected() => WithSelectedLines((c, f, l) => DeleteLines(c, f, l - f + 1));
    public bool HideSelected() => WithSelectedLines((c, f, l) => SetHidden(c, f, l, true));
    public bool UnhideSelected() => WithSelectedLines((c, f, l) => SetHidden(c, Math.Max(1, f - 1), Math.Min(c ? SpreadsheetLimits.MaxColumns : SpreadsheetLimits.MaxRows, l + 1), false));
    public bool AutoFitSelected() => WithSelectedLines(AutoFit);

    // ---- Keys, freeze panes, resizing with the pointer, context menu ----

    private (bool Columns, int First, int Last) LinesForSelection()
    {
        if (SelectedLines(out var columns, out var first, out var last)) return (columns, first, last);
        var r = Selection.Last;
        return (false, r.FirstRow, r.LastRow);
    }

    /// <summary>Ctrl+Plus: inserts before the selected whole rows or columns; with plain cells selected, before the selected rows.</summary>
    public bool InsertForSelection()
    {
        var (columns, first, last) = LinesForSelection();
        return InsertLines(columns, first, last - first + 1);
    }

    public bool DeleteForSelection()
    {
        var (columns, first, last) = LinesForSelection();
        return DeleteLines(columns, first, last - first + 1);
    }

    /// <summary>Ctrl+9 hides the selected rows, Ctrl+0 the selected columns; with Shift they are unhidden (the neighbouring hidden ones too).</summary>
    public bool HideForSelection(bool columns, bool unhide)
    {
        var r = Selection.Last;
        var (first, last) = columns ? (r.FirstColumn, r.LastColumn) : (r.FirstRow, r.LastRow);
        if (!unhide) return SetHidden(columns, first, last, true);
        var max = columns ? SpreadsheetLimits.MaxColumns : SpreadsheetLimits.MaxRows;
        return SetHidden(columns, Math.Max(1, first - 1), Math.Min(max, last + 1), false);
    }

    public bool Freeze(int rows, int columns)
    {
        if (rows < 0 || columns < 0 || rows > 1000 || columns > 100)
        {
            Notice = "Freeze at most 1,000 rows and 100 columns.";
            return false;
        }
        return Structural(() =>
        {
            _sheet.FrozenRows = rows;
            _sheet.FrozenColumns = columns;
        });
    }

    /// <summary>Freezes the rows above and the columns left of the active cell.</summary>
    public bool FreezeAtActive() => Freeze(Selection.Active.Row - 1, Selection.Active.Column - 1);

    private LinesSnapshot? _resizeBefore;
    private bool _resizeColumns;
    private int _resizeIndex;
    private double _resizeStart;
    private double _resizeStartSize;
    private bool _resizeMoved;

    private void BeginResize(Point point, bool columns, int index)
    {
        _resizeBefore = LinesSnapshot.Of(_sheet);
        _resizeColumns = columns;
        _resizeIndex = index;
        _resizeStart = columns ? point.X : point.Y;
        _resizeStartSize = columns ? _geometry.ColumnWidth(index) : _geometry.RowHeight(index);
        _resizeMoved = false;
    }

    /// <summary>The lines a resize applies to: all the selected ones when the resized line is one of several selected, else just it.</summary>
    private (int First, int Last) ResizeTargets(bool columns, int index)
    {
        if (SelectedLines(out var selectedColumns, out var first, out var last) && selectedColumns == columns && index >= first && index <= last && last - first < 100_000)
            return (first, last);
        return (index, index);
    }

    private void ResizeTo(Point point)
    {
        if (_resizeBefore is null || ReadOnly) return;
        var delta = (_resizeColumns ? point.X : point.Y) - _resizeStart;
        var size = Math.Clamp(_resizeStartSize + delta, SpreadsheetLimits.MinLineSize, _resizeColumns ? SpreadsheetLimits.MaxColumnWidth : SpreadsheetLimits.MaxRowHeight);
        var lines = LinesOf(_resizeColumns);
        var (first, last) = ResizeTargets(_resizeColumns, _resizeIndex);
        for (var i = first; i <= last; i++) Line(lines, i).Size = size;
        _resizeMoved = true;
        _geometry = new GridGeometry(_sheet);
        InvalidateVisual();
        ScrollChanged?.Invoke();
    }

    private void EndResize()
    {
        var before = _resizeBefore;
        _resizeBefore = null;
        if (before is null || !_resizeMoved) return;
        var sheet = _sheet;
        var lines = LinesOf(_resizeColumns);
        foreach (var i in lines.Keys.ToList()) Tidy(lines, i);
        var after = LinesSnapshot.Of(sheet);
        Log.Run(() => Log.Record(() => before.Restore(sheet), () => after.Restore(sheet)));
        Refresh();
        CellsChanged?.Invoke();
    }

    private void AutoFitBorder(bool columns)
    {
        _resizeBefore = null;
        var index = columns ? _resizeIndex : _resizeIndex;
        var (first, last) = ResizeTargets(columns, index);
        AutoFit(columns, first, last);
    }

    private void PrepareContextMenu(Point point)
    {
        var hit = HitTest(point, out var cell);
        if (hit is GridHit.Cell && !Selection.IsSelected(cell)) Press(point);
        if (hit is GridHit.ColumnHeader && !Selection.Ranges.Any(r => r.IsWholeColumns && cell.Column >= r.FirstColumn && cell.Column <= r.LastColumn)) Press(point);
        if (hit is GridHit.RowHeader && !Selection.Ranges.Any(r => r.IsWholeRows && cell.Row >= r.FirstRow && cell.Row <= r.LastRow)) Press(point);
        Release();
        var wholeLines = SelectedLines(out _, out _, out _);
        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled && !ReadOnly };
            item.Click += (_, _) => action();
            return item;
        }
        var menu = new ContextMenu();
        if (wholeLines)
        {
            menu.Items.Add(Item("Insert", () => InsertSelected()));
            menu.Items.Add(Item("Delete", () => DeleteSelected()));
            menu.Items.Add(Item("Hide", () => HideSelected()));
            menu.Items.Add(Item("Unhide", () => UnhideSelected()));
            menu.Items.Add(Item("Autofit", () => AutoFitSelected()));
            menu.Items.Add(new Separator());
        }
        if (LineSizeRequested is { } askSize && SelectedLines(out var sizeColumns, out var sizeFirst, out var sizeLast))
        {
            menu.Items.Add(Item(sizeColumns ? "Column width…" : "Row height…", () => askSize(sizeColumns, sizeFirst, sizeLast)));
            menu.Items.Add(new Separator());
        }
        if (PasteSpecialRequested is { } pasteSpecial) menu.Items.Add(Item("Paste special…", pasteSpecial));
        if (FormatCellsRequested is { } formatCells) menu.Items.Add(Item("Format cells…", formatCells));
        if (PasteSpecialRequested is not null || FormatCellsRequested is not null) menu.Items.Add(new Separator());
        menu.Items.Add(Item("Freeze panes above and left of this cell", () => FreezeAtActive()));
        menu.Items.Add(Item("Freeze top row", () => Freeze(1, 0)));
        menu.Items.Add(Item("Freeze first column", () => Freeze(0, 1)));
        menu.Items.Add(Item("Unfreeze panes", () => Freeze(0, 0), _sheet.FrozenRows > 0 || _sheet.FrozenColumns > 0));
        if (InsertChartRequested is { } insertChart && Selection.Last is { } range)
        {
            menu.Items.Add(new Separator());
            var chart = new MenuItem { Header = "Insert chart from selection" };
            chart.Click += (_, _) => insertChart(range);
            menu.Items.Add(chart);
        }
        ContextMenu = menu;
    }

    /// <summary>Set by the view: makes a chart next to it bound to this range (Spec 40.4). No menu item without it.</summary>
    public Action<CellRange>? InsertChartRequested { get; set; }
}
