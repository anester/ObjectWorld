using System.Text;
using Avalonia.Controls;
using Avalonia.Input.Platform;

using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

public enum PasteMode { All, Values, Formulas, Formats }

/// <summary>What the app's own Copy kept: the cells with their formulas and formats (the system clipboard only gets text).</summary>
public sealed class CellClip
{
    public required Sheet Source { get; init; }
    public required CellRange Range { get; init; }
    public required Cell?[,] Cells { get; init; }
    public required CellStyle[,] Styles { get; init; }
    public required bool IsCut { get; init; }
    public required string Text { get; init; }
    public int Rows => Cells.GetLength(0);
    public int Columns => Cells.GetLength(1);
}

// Clipboard, fill and undo (Spec 37 §6).
public sealed partial class SheetGridControl
{

    /// <summary>The last Copy or Cut made inside the app. Shared by all views, so a copy can be pasted into another spreadsheet.</summary>
    public static CellClip? AppClip { get; set; }

    public UndoLog Log => UndoLog.For(_sheet.Owner);

    /// <summary>Works out formulas for this workbook (made on first use).</summary>
    public WorkbookEngine Engine => WorkbookEngine.For(_sheet.Owner);

    /// <summary>The range with marching ants (copied or cut), or null.</summary>
    public CellRange? CopyOutline { get; private set; }

    /// <summary>A short message about why something was refused, or null.</summary>
    public string? Notice
    {
        get;
        private set
        {
            field = value;
            if (value is not null) NoticeChanged?.Invoke();
        }
    }

    /// <summary>Raised when a refusal or hint is available in <see cref="Notice"/>.</summary>
    public event Action? NoticeChanged;

    private void Put(CellAddress address, Cell cell) => Put(_sheet, address, cell);

    private void Put(Sheet sheet, CellAddress address, Cell cell)
    {
        Log.Capture(sheet, address);
        sheet.Set(address, cell);
    }

    private void ClearCopyOutline()
    {
        if (CopyOutline is null) return;
        CopyOutline = null;
        InvalidateVisual();
    }

    // ---- Undo and redo ----

    public bool Undo() => Step(Log.Undo);
    public bool Redo() => Step(Log.Redo);

    private bool Step(Func<bool> step)
    {
        if (ReadOnly) return false;
        if (IsEditing) CancelEdit();
        if (!step()) return false;
        CopyOutline = null;
        if (Log.LastStepHadEffects) Engine.RecalculateAll();
        SheetsChanged?.Invoke();
        CellsChanged?.Invoke();
        Refresh();
        return true;
    }

    // ---- Copy, cut ----

    private CellRange Clamped(CellRange range)
    {
        var used = _sheet.UsedRange();
        var lastRow = used is { } u ? Math.Min(range.LastRow, u.Row) : range.FirstRow;
        var lastColumn = used is { } v ? Math.Min(range.LastColumn, v.Column) : range.FirstColumn;
        return new CellRange(new CellAddress(range.FirstRow, range.FirstColumn),
            new CellAddress(Math.Max(range.FirstRow, lastRow), Math.Max(range.FirstColumn, lastColumn)));
    }

    /// <summary>Remembers the selection for pasting and returns its tab-separated text, or null when it can't be copied (the reason is in <see cref="Notice"/>).</summary>
    public string? Copy(bool cut = false)
    {
        Notice = null;
        if (Selection.Ranges.Count != 1) { Notice = "That can't be done with several ranges selected."; return null; }
        if (cut && ReadOnly) { Notice = "This sheet is read-only."; return null; }
        var range = Clamped(Selection.Last);
        var rows = range.LastRow - range.FirstRow + 1;
        var columns = range.LastColumn - range.FirstColumn + 1;
        var cells = new Cell?[rows, columns];
        var styles = new CellStyle[rows, columns];
        var text = new StringBuilder();
        for (var r = 0; r < rows; r++)
        {
            if (r > 0) text.Append("\r\n");
            for (var c = 0; c < columns; c++)
            {
                if (c > 0) text.Append('\t');
                var cell = _sheet.Get(new CellAddress(range.FirstRow + r, range.FirstColumn + c));
                cells[r, c] = cell?.Clone();
                styles[r, c] = _sheet.Owner.Styles[cell?.Style ?? 0].Clone();
                text.Append(Quote(cell is null ? "" : CellText(cell)));
            }
        }
        AppClip = new CellClip { Source = _sheet, Range = range, Cells = cells, Styles = styles, IsCut = cut, Text = text.ToString() };
        CopyOutline = range;
        InvalidateVisual();
        return AppClip.Text;
    }

    private static string Quote(string field) =>
        field.IndexOfAny(['\t', '\n', '\r', '"']) >= 0 ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;

    public async Task CopyToClipboardAsync(bool cut)
    {
        var text = Copy(cut);
        if (text is not null && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public async Task PasteFromClipboardAsync(PasteMode mode, bool transpose = false)
    {
        string? text = null;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            text = await clipboard.TryGetTextAsync();
        PasteText(text, mode, transpose);
    }

    /// <summary>Set by the view: opens the Paste Special dialog (Ctrl+Alt+V). Without it Ctrl+Alt+V pastes values.</summary>
    public Action? PasteSpecialRequested { get; set; }

    /// <summary>Set by the view: asks for a column width or row height for these lines (Column width… and Row height… in the menu).</summary>
    public Action<bool, int, int>? LineSizeRequested { get; set; }

    /// <summary>Set by the view: opens the Sort dialog.</summary>
    public Action? SortRequested { get; set; }

    /// <summary>Set by the view: opens the Format cells dialog (Ctrl+1).</summary>
    public Action? FormatCellsRequested { get; set; }

    // ---- Paste ----

    private static string Newlines(string? text) => (text ?? "").Replace("\r\n", "\n").TrimEnd('\n');

    /// <summary>
    /// Pastes at the active cell. When the text is what the app's own Copy produced, the cells come with their formulas (references adjusted) and formats;
    /// otherwise the text is tab-separated values. Refused whole (nothing changes) when it doesn't fit; the reason is in <see cref="Notice"/>.
    /// </summary>
    public bool PasteText(string? text, PasteMode mode = PasteMode.All, bool transpose = false)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        if (IsEditing) CancelEdit();
        var clip = AppClip;
        var useClip = clip is not null && (text is null || Newlines(text) == Newlines(clip.Text));
        if (!useClip && string.IsNullOrEmpty(text)) return false;
        CellRange target;
        try
        {
            target = default;
            Log.Run(() => target = useClip ? PasteClip(clip!, mode, transpose) : PasteGrid(transpose ? Transposed(ParseTabs(text!)) : ParseTabs(text!)));
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        if (useClip && clip!.IsCut && mode == PasteMode.All && !transpose)
        {
            AppClip = null;
            CopyOutline = null;
        }
        Selection.SelectRange(target, Selection.Active);
        CellsChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    private CellRange PasteClip(CellClip clip, PasteMode mode, bool transpose)
    {
        var cut = clip.IsCut && mode == PasteMode.All && !transpose;
        var h = transpose ? clip.Columns : clip.Rows;
        var w = transpose ? clip.Rows : clip.Columns;
        var origin = Selection.Active;
        var tilesDown = 1;
        var tilesAcross = 1;
        var selected = Selection.Last;
        var selectedRows = selected.LastRow - selected.FirstRow + 1;
        var selectedColumns = selected.LastColumn - selected.FirstColumn + 1;
        if (!cut && Selection.Ranges.Count == 1 && !selected.IsWholeColumns && !selected.IsWholeRows
            && selectedRows % h == 0 && selectedColumns % w == 0 && (selectedRows > h || selectedColumns > w))
        {
            origin = new CellAddress(selected.FirstRow, selected.FirstColumn);
            tilesDown = selectedRows / h;
            tilesAcross = selectedColumns / w;
        }
        var lastRow = origin.Row + tilesDown * h - 1;
        var lastColumn = origin.Column + tilesAcross * w - 1;
        if (lastRow > SpreadsheetLimits.MaxRows) throw new WorkbookException($"That doesn't fit: pasting here would run {lastRow - SpreadsheetLimits.MaxRows:N0} rows past the last row.");
        if (lastColumn > SpreadsheetLimits.MaxColumns) throw new WorkbookException($"That doesn't fit: pasting here would run {lastColumn - SpreadsheetLimits.MaxColumns:N0} columns past the last column.");

        if (cut)
        {
            foreach (var a in clip.Source.Cells.Select(c => c.Key).Where(clip.Range.Contains).ToList())
                Put(clip.Source, a, new Cell());
        }
        for (var tr = 0; tr < tilesDown; tr++)
            for (var tc = 0; tc < tilesAcross; tc++)
                for (var r = 0; r < clip.Rows; r++)
                    for (var c = 0; c < clip.Columns; c++)
                    {
                        var dest = transpose
                            ? new CellAddress(origin.Row + tr * h + c, origin.Column + tc * w + r)
                            : new CellAddress(origin.Row + tr * h + r, origin.Column + tc * w + c);
                        var from = new CellAddress(clip.Range.FirstRow + r, clip.Range.FirstColumn + c);
                        ApplyPaste(clip.Cells[r, c], clip.Styles[r, c], dest, from, mode, cut);
                    }
        if (cut && ReferenceEquals(clip.Source, _sheet))
            FollowMovedCells(clip.Range, origin.Row - clip.Range.FirstRow, origin.Column - clip.Range.FirstColumn);
        return new CellRange(origin, new CellAddress(lastRow, lastColumn));
    }

    private void ApplyPaste(Cell? source, CellStyle style, CellAddress dest, CellAddress from, PasteMode mode, bool keepFormula)
    {
        var cell = _sheet.Get(dest)?.Clone() ?? new Cell();
        if (mode is PasteMode.All or PasteMode.Formats) cell.Style = _sheet.Owner.InternStyle(style);
        if (mode is PasteMode.All or PasteMode.Values or PasteMode.Formulas)
        {
            cell.Value = source?.Value ?? default;
            cell.Formula = mode == PasteMode.Values || source?.Formula is not { } f ? null
                : keepFormula ? f : FormulaReferences.Shift(f, dest.Row - from.Row, dest.Column - from.Column);
        }
        Put(dest, cell);
    }

    /// <summary>After a cut and paste: formulas that pointed into the moved range now point at where the cells went.</summary>
    private void FollowMovedCells(CellRange moved, int rows, int columns)
    {
        foreach (var sheet in _sheet.Owner.Sheets)
            foreach (var (address, cell) in sheet.Cells.ToList())
            {
                if (cell.Formula is not { } formula) continue;
                var rewritten = FormulaReferences.Map(formula, r =>
                {
                    var onMovedSheet = string.Equals(r.Sheet ?? sheet.Name, _sheet.Name, StringComparison.OrdinalIgnoreCase);
                    return onMovedSheet && moved.Contains(new CellAddress(r.Row, r.Column)) ? (r.Column + columns, r.Row + rows) : (r.Column, r.Row);
                });
                if (rewritten == formula) continue;
                var copy = cell.Clone();
                copy.Formula = rewritten;
                Put(sheet, address, copy);
            }
    }

    /// <summary>Splits tab-separated text (quoted fields may hold tabs and newlines) into rows of fields.</summary>
    public static List<List<string>> ParseTabs(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var i = 0;
        var quoted = false;
        while (i < text.Length)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                if (ch == '"') { quoted = false; i++; continue; }
                field.Append(ch);
                i++;
                continue;
            }
            switch (ch)
            {
                case '"' when field.Length == 0: quoted = true; break;
                case '\t': row.Add(field.ToString()); field.Clear(); break;
                case '\r': break;
                case '\n': row.Add(field.ToString()); field.Clear(); rows.Add(row); row = []; break;
                default: field.Append(ch); break;
            }
            i++;
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }

    private static List<List<string>> Transposed(List<List<string>> rows)
    {
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        return [.. Enumerable.Range(0, width).Select(c => rows.Select(r => c < r.Count ? r[c] : "").ToList())];
    }

    private CellRange PasteGrid(List<List<string>> rows)
    {
        var origin = Selection.Active;
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        if (rows.Count == 0 || width == 0) throw new WorkbookException("There is nothing to paste.");
        if (origin.Row + rows.Count - 1 > SpreadsheetLimits.MaxRows) throw new WorkbookException($"That doesn't fit: pasting here would run {origin.Row + rows.Count - 1 - SpreadsheetLimits.MaxRows:N0} rows past the last row.");
        if (origin.Column + width - 1 > SpreadsheetLimits.MaxColumns) throw new WorkbookException($"That doesn't fit: pasting here would run {origin.Column + width - 1 - SpreadsheetLimits.MaxColumns:N0} columns past the last column.");
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < width; c++)
                SetCell(new CellAddress(origin.Row + r, origin.Column + c), CellInput.Parse(c < rows[r].Count ? rows[r][c] : ""), lenient: true);
        return new CellRange(origin, new CellAddress(origin.Row + rows.Count - 1, origin.Column + width - 1));
    }

    // ---- Fill ----

    public enum FillDirection { Down, Up, Right, Left }

    /// <summary>Ctrl+D: copies the top row of the selection down (a single row copies the row above it).</summary>
    public bool FillDown()
    {
        var range = Selection.Last;
        if (range.FirstRow == range.LastRow)
        {
            if (range.FirstRow == 1) return false;
            return Fill(new CellRange(new CellAddress(range.FirstRow - 1, range.FirstColumn), new CellAddress(range.FirstRow - 1, range.LastColumn)), FillDirection.Down, 1, true);
        }
        return Fill(new CellRange(new CellAddress(range.FirstRow, range.FirstColumn), new CellAddress(range.FirstRow, range.LastColumn)), FillDirection.Down, range.LastRow - range.FirstRow, true);
    }

    /// <summary>Ctrl+R: copies the left column of the selection to the right (a single column copies the column to its left).</summary>
    public bool FillRight()
    {
        var range = Selection.Last;
        if (range.FirstColumn == range.LastColumn)
        {
            if (range.FirstColumn == 1) return false;
            return Fill(new CellRange(new CellAddress(range.FirstRow, range.FirstColumn - 1), new CellAddress(range.LastRow, range.FirstColumn - 1)), FillDirection.Right, 1, true);
        }
        return Fill(new CellRange(new CellAddress(range.FirstRow, range.FirstColumn), new CellAddress(range.LastRow, range.FirstColumn)), FillDirection.Right, range.LastColumn - range.FirstColumn, true);
    }

    /// <summary>
    /// Fills from the selection out to <paramref name="target"/> (the fill handle's drop point). The longer overshoot decides the direction.
    /// A series is continued when the source looks like one; <paramref name="toggle"/> (Ctrl) swaps copy and series.
    /// </summary>
    public bool FillTo(CellAddress target, bool toggle = false)
    {
        var range = Selection.Last;
        var down = target.Row - range.LastRow;
        var up = range.FirstRow - target.Row;
        var right = target.Column - range.LastColumn;
        var left = range.FirstColumn - target.Column;
        var best = Math.Max(Math.Max(down, up), Math.Max(right, left));
        if (best <= 0) return false;
        var direction = best == down ? FillDirection.Down : best == up ? FillDirection.Up : best == right ? FillDirection.Right : FillDirection.Left;
        return Fill(range, direction, best, copyOnly: false, toggle: toggle);
    }

    /// <summary>Double-clicking the fill handle: fills down beside the neighbouring column's data.</summary>
    public bool AutoFillDown()
    {
        var range = Selection.Last;
        var column = range.FirstColumn > 1 ? range.FirstColumn - 1 : range.LastColumn + 1;
        if (column > SpreadsheetLimits.MaxColumns) return false;
        if (!HasData(new CellAddress(range.LastRow + 1, column)) && range.FirstColumn > 1 && range.LastColumn < SpreadsheetLimits.MaxColumns)
            column = range.LastColumn + 1;
        var row = range.LastRow;
        while (row < SpreadsheetLimits.MaxRows && HasData(new CellAddress(row + 1, column))) row++;
        return row > range.LastRow && FillTo(new CellAddress(row, range.FirstColumn));
    }

    private bool HasData(CellAddress a) => _sheet.Get(a) is { } c && (!c.Value.IsEmpty || c.Formula is not null);

    private bool Fill(CellRange source, FillDirection direction, int count, bool copyOnly, bool toggle = false)
    {
        Notice = null;
        if (ReadOnly || count <= 0) return false;
        if (IsEditing && !Commit()) return false;
        var vertical = direction is FillDirection.Down or FillDirection.Up;
        var forward = direction is FillDirection.Down or FillDirection.Right;
        var length = vertical ? source.LastRow - source.FirstRow + 1 : source.LastColumn - source.FirstColumn + 1;
        var lines = vertical ? source.LastColumn - source.FirstColumn + 1 : source.LastRow - source.FirstRow + 1;
        var limit = direction switch
        {
            FillDirection.Down => SpreadsheetLimits.MaxRows - source.LastRow,
            FillDirection.Up => source.FirstRow - 1,
            FillDirection.Right => SpreadsheetLimits.MaxColumns - source.LastColumn,
            _ => source.FirstColumn - 1,
        };
        count = Math.Min(count, limit);
        if (count <= 0) return false;
        CellAddress At(int line, int along)
        {
            // along: 0 is the source cell farthest from the fill, length-1 the nearest, length + k - 1 the k-th new cell
            return vertical
                ? new CellAddress(forward ? source.FirstRow + along : source.LastRow - along, source.FirstColumn + line)
                : new CellAddress(source.FirstRow + line, forward ? source.FirstColumn + along : source.LastColumn - along);
        }
        try
        {
            Log.Run(() =>
            {
                for (var line = 0; line < lines; line++)
                {
                    var cells = Enumerable.Range(0, length).Select(i => _sheet.Get(At(line, i))?.Clone()).ToList();
                    List<CellValue>? series = null;
                    if (!copyOnly && cells.All(c => c is { Formula: null }))
                    {
                        var values = cells.Select(c => c!.Value).ToList();
                        var singleNumber = values.Count == 1 && values[0].Kind == CellValueKind.Number && !IsDateLike(cells[0]!);
                        var useSeries = singleNumber ? toggle : !toggle;
                        if (useSeries) series = SeriesFill.Continue(values, count, true, true);
                    }
                    for (var k = 1; k <= count; k++)
                    {
                        var template = cells[(k - 1) % length];
                        var dest = At(line, length + k - 1);
                        var from = At(line, (k - 1) % length);
                        var cell = _sheet.Get(dest)?.Clone() ?? new Cell();
                        cell.Style = template?.Style ?? 0;
                        if (series is not null && template is not null) { cell.Value = series[k - 1]; cell.Formula = null; }
                        else
                        {
                            cell.Value = template?.Value ?? default;
                            cell.Formula = template?.Formula is { } f ? FormulaReferences.Shift(f, dest.Row - from.Row, dest.Column - from.Column) : null;
                        }
                        Put(dest, cell);
                    }
                }
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        var last = At(lines - 1, length + count - 1);
        var first = At(0, 0);
        Selection.SelectRange(new CellRange(first, last), first);
        ClearCopyOutline();
        CellsChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    private bool IsDateLike(Cell cell)
    {
        var format = _sheet.Owner.Styles[cell.Style].NumFmt;
        return format is not null && format.Contains('y', StringComparison.OrdinalIgnoreCase);
    }
}
