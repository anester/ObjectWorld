using Avalonia.Input;

namespace ObjectWorld.Extensions.Spreadsheet;

// Keyboard and editing (Spec 37 §4). Everything goes through public methods that the key and text events call, so tests drive the same code.
public sealed partial class SheetGridControl
{
    private int _tabStartColumn;
    private bool _endMode;

    public bool ReadOnly { get; set; }
    public bool IsEditing { get; private set; }
    public string EditText { get; private set; } = "";
    public int EditCaret { get; private set; }

    public void SetEditCaret(int caret) { EditCaret = Math.Clamp(caret, 0, EditText.Length); InvalidateVisual(); }

    /// <summary>Why the last commit was refused (and the cell is still being edited), or null.</summary>
    public string? EditError { get; private set; }

    /// <summary>Now, replaceable so tests can pin today's date.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    /// <summary>Raised after cells were changed (so the owner saves the workbook).</summary>
    public event Action? CellsChanged;

    /// <summary>Raised when the edit text or edit mode changes.</summary>
    public event Action? EditChanged;

    public void BeginEdit(bool atEnd = true, string? text = null)
    {
        if (ReadOnly) return;
        IsEditing = true;
        EditError = null;
        _pointLength = 0;
        _pointSheet = _sheet;
        EditText = text ?? CellInput.EditText(_sheet.Get(Selection.Active), _sheet.Owner.Styles[_sheet.Get(Selection.Active)?.Style ?? 0].NumFmt);
        EditCaret = atEnd ? EditText.Length : 0;
        ScrollIntoView(Selection.Active);
        InvalidateVisual();
        EditChanged?.Invoke();
    }

    public void SetEditText(string text)
    {
        if (!IsEditing) BeginEdit(true, text);
        EditText = text;
        EditCaret = Math.Min(EditCaret, text.Length);
        InvalidateVisual();
        EditChanged?.Invoke();
    }

    /// <summary>Typing: replaces the active cell's contents and starts editing, or inserts at the caret while editing.</summary>
    public void TypeText(string text)
    {
        if (ReadOnly || text.Length == 0) return;
        if (!IsEditing) BeginEdit(true, "");
        EditText = EditText.Insert(EditCaret, text);
        EditCaret += text.Length;
        _pointLength = 0;
        EditError = null;
        InvalidateVisual();
        EditChanged?.Invoke();
    }

    public void CancelEdit()
    {
        if (!IsEditing) return;
        IsEditing = false;
        EditError = null;
        InvalidateVisual();
        EditChanged?.Invoke();
    }

    /// <summary>
    /// Ends the edit and stores the text in the active cell, then moves by (dRow, dColumn). A refusal (a limit) keeps the edit open with the
    /// reason in <see cref="EditError"/> and returns false.
    /// </summary>
    public bool Commit(int dRow = 0, int dColumn = 0)
    {
        if (!IsEditing) return true;
        try
        {
            var parsed = CellInput.Parse(EditText);
            Log.Run(() => SetCell(Selection.Active, parsed));
        }
        catch (WorkbookException ex)
        {
            EditError = ex.Message;
            EditChanged?.Invoke();
            return false;
        }
        IsEditing = false;
        EditError = null;
        CellsChanged?.Invoke();
        EditChanged?.Invoke();
        if (dRow != 0 || dColumn != 0) MoveActive(dRow, dColumn, false);
        else InvalidateVisual();
        return true;
    }

    /// <summary>Ctrl+Enter: the typed value goes into every cell of the selection.</summary>
    public bool CommitFill()
    {
        if (!IsEditing) return true;
        var parsed = CellInput.Parse(EditText);
        try
        {
            Log.Run(() =>
            {
                foreach (var range in Selection.Ranges)
                    foreach (var a in CellsIn(range)) SetCell(a, parsed);
            });
        }
        catch (WorkbookException ex)
        {
            EditError = ex.Message;
            EditChanged?.Invoke();
            return false;
        }
        IsEditing = false;
        CellsChanged?.Invoke();
        EditChanged?.Invoke();
        InvalidateVisual();
        return true;
    }

    /// <summary>Stores typed content in one cell, keeping its format (and giving it the format the typing implies, such as % or a date, when it has none).</summary>
    private void SetCell(CellAddress address, ParsedInput input, bool lenient = false)
    {
        if (input.Formula is { } formula)
        {
            if (Formulas.FormulaParser.TryParse(formula, out var node, out var problem)) input = input with { Formula = Formulas.FormulaWriter.Write(node) };
            else if (lenient) input = new ParsedInput(CellValue.Of("=" + formula), null, null);
            else throw new WorkbookException("This formula can't be read: " + problem);
        }
        var old = _sheet.Get(address);
        var style = old?.Style ?? LineStyleAt(address);
        if (input.NumFmt is { } fmt && _sheet.Owner.Styles[style].NumFmt is null or "General")
        {
            var s = _sheet.Owner.Styles[style].Clone();
            s.NumFmt = fmt;
            style = _sheet.Owner.InternStyle(s);
        }
        var cell = new Cell { Value = input.Value, Formula = input.Formula, Style = style };
        if (old?.Extra is { } extra) cell.Extra = new SortedDictionary<string, System.Text.Json.Nodes.JsonNode?>(extra);
        Put(address, cell);
    }

    /// <summary>The cells of a range, but never more than the grid can hold in a sheet's worth; whole-column or whole-row ranges walk the stored cells only.</summary>
    private IEnumerable<CellAddress> CellsIn(CellRange range)
    {
        var area = (long)(range.LastRow - range.FirstRow + 1) * (range.LastColumn - range.FirstColumn + 1);
        if (area > SpreadsheetLimits.MaxCellsPerSheet)
        {
            foreach (var a in _sheet.Cells.Select(c => c.Key).Where(range.Contains).ToList()) yield return a;
            yield break;
        }
        for (var r = range.FirstRow; r <= range.LastRow; r++)
            for (var c = range.FirstColumn; c <= range.LastColumn; c++) yield return new CellAddress(r, c);
    }

    /// <summary>Delete: clears the contents of the selection and keeps the format.</summary>
    public void ClearContents()
    {
        if (ReadOnly) return;
        var changed = false;
        Log.Run(() =>
        {
            foreach (var (address, cell) in _sheet.Cells.ToList())
            {
                if (!Selection.IsSelected(address) || (cell.Value.IsEmpty && cell.Formula is null)) continue;
                Put(address, new Cell { Style = cell.Style, Extra = cell.Extra });
                changed = true;
            }
        });
        if (changed) CellsChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Ctrl+B, I, U (and S for strikethrough): sets the style on the selection to the opposite of what the active cell has.</summary>
    public void ToggleStyle(char which)
    {
        var current = _sheet.Owner.Styles[_sheet.Get(Selection.Active)?.Style ?? 0];
        var turnOn = which switch { 'B' => !current.Bold, 'I' => !current.Italic, 'S' => !current.Strike, _ => !current.Underline };
        FormatCells((s, _, _) =>
        {
            if (which == 'B') s.Bold = turnOn;
            else if (which == 'I') s.Italic = turnOn;
            else if (which == 'S') s.Strike = turnOn;
            else s.Underline = turnOn;
        });
    }

    private void EnterNow(bool time)
    {
        if (ReadOnly) return;
        var now = Clock();
        var input = time
            ? new ParsedInput(CellValue.Of(now.TimeOfDay.TotalDays), null, "h:mm AM/PM")
            : new ParsedInput(CellValue.Of(CellInput.ToSerial(now.Date)), null, "m/d/yyyy");
        Log.Run(() => SetCell(Selection.Active, input));
        CellsChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>After Tab-ing along a row, Enter goes back to the column the row was started in, as in Excel.</summary>
    private void ReturnToTabStart(int column)
    {
        _tabStartColumn = 0;
        if (column > 0) Selection.Select(new CellAddress(Selection.Active.Row, column));
    }

    private void MoveActive(int dRow, int dColumn, bool extend)
    {
        var from = extend ? Selection.ExtentEnd : Selection.Active;
        var to = GridNavigator.SkipHidden(_sheet, GridNavigator.Step(from, dRow, dColumn), dRow, dColumn);
        MoveTo(to, extend);
    }

    private void MoveTo(CellAddress to, bool extend)
    {
        if (extend) Selection.Extend(to);
        else Selection.Select(to);
    }

    private int PageRows => Math.Max(1, (int)(ViewportHeight / SpreadsheetLimits.DefaultRowHeight) - 1);
    private int PageColumns => Math.Max(1, (int)(ViewportWidth / SpreadsheetLimits.DefaultColumnWidth) - 1);

    /// <summary>One key press. Returns true when the grid used it.</summary>
    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        var ctrl = modifiers.HasFlag(KeyModifiers.Control);
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var alt = modifiers.HasFlag(KeyModifiers.Alt);
        return IsEditing ? HandleEditKey(key, ctrl, shift, alt) : HandleGridKey(key, ctrl, shift, alt);
    }

    private bool HandleEditKey(Key key, bool ctrl, bool shift, bool alt)
    {
        switch (key)
        {
            case Key.Enter when ctrl: CommitFill(); return true;
            case Key.Enter when alt: TypeText("\n"); return true;
            case Key.Enter:
                {
                    var column = _tabStartColumn;
                    if (Commit(shift ? -1 : 1, 0)) ReturnToTabStart(column);
                    return true;
                }
            case Key.Tab:
                {
                    var start = _tabStartColumn == 0 ? Selection.Active.Column : _tabStartColumn;
                    if (Commit(0, shift ? -1 : 1)) _tabStartColumn = start;
                    return true;
                }
            case Key.Escape: CancelEdit(); return true;
            case Key.F4: return CycleReference();
            case Key.Up when PointMove(-1, 0, shift): return true;
            case Key.Down when PointMove(1, 0, shift): return true;
            case Key.Left when PointMove(0, -1, shift): return true;
            case Key.Right when PointMove(0, 1, shift): return true;
            case Key.Left: EditCaret = Math.Max(0, EditCaret - 1); InvalidateVisual(); return true;
            case Key.Right: EditCaret = Math.Min(EditText.Length, EditCaret + 1); InvalidateVisual(); return true;
            case Key.Home: EditCaret = 0; InvalidateVisual(); return true;
            case Key.End: EditCaret = EditText.Length; InvalidateVisual(); return true;
            case Key.Back when EditCaret > 0:
                EditText = EditText.Remove(EditCaret - 1, 1);
                EditCaret--;
                EditChanged?.Invoke();
                InvalidateVisual();
                return true;
            case Key.Delete when EditCaret < EditText.Length:
                EditText = EditText.Remove(EditCaret, 1);
                EditChanged?.Invoke();
                InvalidateVisual();
                return true;
            case Key.Back or Key.Delete: return true;
        }
        return false;
    }

    private bool HandleGridKey(Key key, bool ctrl, bool shift, bool alt)
    {
        var active = Selection.Active;
        var extend = shift;
        var from = extend ? Selection.ExtentEnd : active;
        bool Jump(int dr, int dc)
        {
            _tabStartColumn = 0;
            MoveTo(GridNavigator.Jump(_sheet, from, dr, dc), extend);
            _endMode = false;
            return true;
        }
        bool Arrow(int dr, int dc)
        {
            _tabStartColumn = 0;
            if (ctrl || _endMode) return Jump(dr, dc);
            MoveActive(dr, dc, extend);
            return true;
        }
        switch (key)
        {
            case Key.Up: return Arrow(-1, 0);
            case Key.Down: return Arrow(1, 0);
            case Key.Left: return Arrow(0, -1);
            case Key.Right: return Arrow(0, 1);
            case Key.Home when ctrl: MoveTo(new CellAddress(1, 1), extend); return true;
            case Key.Home: MoveTo(new CellAddress(from.Row, 1), extend); return true;
            case Key.End when ctrl: MoveTo(GridNavigator.LastUsed(_sheet), extend); return true;
            case Key.End: _endMode = true; return true;
            case Key.PageDown when ctrl: SheetSwitchRequested?.Invoke(1); return true;
            case Key.PageUp when ctrl: SheetSwitchRequested?.Invoke(-1); return true;
            case Key.PageDown when alt: MoveTo(GridNavigator.Step(from, 0, PageColumns), extend); return true;
            case Key.PageUp when alt: MoveTo(GridNavigator.Step(from, 0, -PageColumns), extend); return true;
            case Key.PageDown: MoveTo(GridNavigator.Step(from, PageRows, 0), extend); return true;
            case Key.PageUp: MoveTo(GridNavigator.Step(from, -PageRows, 0), extend); return true;
            case Key.A when ctrl:
                {
                    var used = _sheet.UsedRange();
                    var usedRange = used is { } u ? new CellRange(new CellAddress(1, 1), u) : (CellRange?)null;
                    if (usedRange is { } r && !(Selection.Ranges.Count == 1 && Selection.Last == r)) Selection.SelectRange(r, active);
                    else Selection.SelectAll();
                    return true;
                }
            case Key.Space when ctrl: Selection.SelectColumns(active.Column, active.Column); Selection.SelectRange(Selection.Last, active); return true;
            case Key.Space when shift: Selection.SelectRows(active.Row, active.Row); Selection.SelectRange(Selection.Last, active); return true;
            case Key.F2: BeginEdit(); return true;
            case Key.Enter:
                {
                    _endMode = false;
                    var column = _tabStartColumn;
                    MoveActive(shift ? -1 : 1, 0, false);
                    ReturnToTabStart(column);
                    return true;
                }
            case Key.Tab:
                {
                    var start = _tabStartColumn == 0 ? active.Column : _tabStartColumn;
                    MoveActive(0, shift ? -1 : 1, false);
                    _tabStartColumn = start;
                    return true;
                }
            case Key.Delete: ClearContents(); return true;
            case Key.Back: if (!ReadOnly) BeginEdit(true, ""); return true;
            case Key.Escape: _endMode = false; ClearCopyOutline(); return true;
            case Key.C when ctrl: _ = CopyToClipboardAsync(false); return true;
            case Key.X when ctrl: _ = CopyToClipboardAsync(true); return true;
            case Key.V when ctrl && alt:
                if (PasteSpecialRequested is { } pasteSpecial) pasteSpecial();
                else _ = PasteFromClipboardAsync(PasteMode.Values);
                return true;
            case Key.D1 when ctrl && FormatCellsRequested is { } formatCells: formatCells(); return true;
            case Key.V when ctrl: _ = PasteFromClipboardAsync(PasteMode.All); return true;
            case Key.Z when ctrl: Undo(); return true;
            case Key.Y when ctrl: Redo(); return true;
            case Key.F when ctrl: FindRequested?.Invoke(false); return true;
            case Key.H when ctrl: FindRequested?.Invoke(true); return true;
            case Key.D when ctrl: FillDown(); return true;
            case Key.R when ctrl: FillRight(); return true;
            case Key.OemPlus or Key.Add when ctrl: InsertForSelection(); return true;
            case Key.OemMinus or Key.Subtract when ctrl: DeleteForSelection(); return true;
            case Key.D9 when ctrl: HideForSelection(false, shift); return true;
            case Key.D0 when ctrl: HideForSelection(true, shift); return true;
            case Key.B when ctrl: ToggleStyle('B'); return true;
            case Key.I when ctrl: ToggleStyle('I'); return true;
            case Key.U when ctrl: ToggleStyle('U'); return true;
            case Key.D5 when ctrl: ToggleStyle('S'); return true;
            case Key.OemSemicolon when ctrl: EnterNow(shift); return true;
        }
        return false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (HandleKey(e.Key, e.KeyModifiers)) e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (!string.IsNullOrEmpty(e.Text) && !char.IsControl(e.Text[0])) { TypeText(e.Text); e.Handled = true; }
    }
}
