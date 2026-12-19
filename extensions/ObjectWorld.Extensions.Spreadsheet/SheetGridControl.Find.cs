namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What to look for (Spec 37 §8).</summary>
public sealed record FindOptions(string Text, bool MatchCase = false, bool WholeCell = false, bool InFormulas = false, bool WholeWorkbook = false);

/// <summary>A cell that matched.</summary>
public readonly record struct FoundCell(Sheet Sheet, CellAddress Address);

// Find and replace (Spec 37 §8).
public sealed partial class SheetGridControl
{
    /// <summary>Raised by Ctrl+F (false) and Ctrl+H (true) so the view can show its find panel.</summary>
    public event Action<bool>? FindRequested;

    private string SearchText(Cell cell, bool inFormulas) =>
        inFormulas ? (cell.Formula is { } f ? "=" + f : CellInput.EditText(cell)) : CellText(cell);

    private bool Matches(Cell cell, FindOptions options)
    {
        if (options.Text.Length == 0) return false;
        if (!options.InFormulas && cell.Formula is not null && cell.Value.IsEmpty) return false;
        var text = SearchText(cell, options.InFormulas);
        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return options.WholeCell ? string.Equals(text, options.Text, comparison) : text.Contains(options.Text, comparison);
    }

    /// <summary>Every match, sheet by sheet (the current sheet first when searching the workbook), row by row.</summary>
    public List<FoundCell> FindAll(FindOptions options)
    {
        var sheets = options.WholeWorkbook ? [_sheet, .. Book.Sheets.Where(s => !ReferenceEquals(s, _sheet))] : new List<Sheet> { _sheet };
        var result = new List<FoundCell>();
        foreach (var sheet in sheets)
            foreach (var (address, cell) in sheet.OrderedCells())
            {
                if (Matches(cell, options)) result.Add(new FoundCell(sheet, address));
            }
        return result;
    }

    /// <summary>The next match after the active cell (wrapping round), or null. In the workbook, matches on other sheets come after this sheet's.</summary>
    public FoundCell? FindNext(FindOptions options, bool backwards = false)
    {
        var all = FindAll(options);
        if (all.Count == 0) return null;
        var here = Selection.Active;
        if (!backwards)
        {
            foreach (var f in all)
                if (!ReferenceEquals(f.Sheet, _sheet) || f.Address.CompareTo(here) > 0) return f;
            return all[0];
        }
        for (var i = all.Count - 1; i >= 0; i--)
            if (ReferenceEquals(all[i].Sheet, _sheet) && all[i].Address.CompareTo(here) < 0) return all[i];
        return all[^1];
    }

    /// <summary>Selects the next match when it is on this sheet. Returns it (also when it is on another sheet, which the caller shows).</summary>
    public FoundCell? SelectNext(FindOptions options, bool backwards = false)
    {
        var found = FindNext(options, backwards);
        if (found is { } f && ReferenceEquals(f.Sheet, _sheet)) Selection.Select(f.Address);
        return found;
    }

    private static string ReplaceText(string text, FindOptions options, string replacement)
    {
        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (options.WholeCell) return replacement;
        var result = new System.Text.StringBuilder();
        var at = 0;
        while (at < text.Length)
        {
            var found = text.IndexOf(options.Text, at, comparison);
            if (found < 0) break;
            result.Append(text, at, found - at).Append(replacement);
            at = found + options.Text.Length;
        }
        return result.Append(text, at, text.Length - at).ToString();
    }

    private void ReplaceCell(Sheet sheet, CellAddress address, Cell cell, FindOptions options, string replacement)
    {
        var replaced = ReplaceText(SearchText(cell, options.InFormulas), options, replacement);
        var input = CellInput.Parse(replaced);
        var copy = cell.Clone();
        copy.Value = input.Value;
        copy.Formula = input.Formula;
        if (input.NumFmt is { } fmt && sheet.Owner.Styles[copy.Style].NumFmt is null or "General")
        {
            var style = sheet.Owner.Styles[copy.Style].Clone();
            style.NumFmt = fmt;
            copy.Style = sheet.Owner.InternStyle(style);
        }
        Put(sheet, address, copy);
    }

    /// <summary>Replaces in the active cell when it matches, then moves to the next match. Returns whether a replacement was made.</summary>
    public bool ReplaceCurrent(FindOptions options, string replacement)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return false; }
        var cell = _sheet.Get(Selection.Active);
        if (cell is null || !Matches(cell, options))
        {
            SelectNext(options);
            return false;
        }
        try
        {
            Log.Run(() => ReplaceCell(_sheet, Selection.Active, cell, options, replacement));
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        CellsChanged?.Invoke();
        SelectNext(options);
        InvalidateVisual();
        return true;
    }

    /// <summary>Replaces in every match, as one undo step. Returns how many cells changed.</summary>
    public int ReplaceAll(FindOptions options, string replacement)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return 0; }
        var matches = FindAll(options);
        if (matches.Count == 0) return 0;
        try
        {
            Log.Run(() =>
            {
                foreach (var (sheet, address) in matches)
                    if (sheet.Get(address) is { } cell) ReplaceCell(sheet, address, cell, options, replacement);
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return 0;
        }
        CellsChanged?.Invoke();
        InvalidateVisual();
        return matches.Count;
    }
}
