namespace ObjectWorld.Extensions.Spreadsheet;

public sealed partial class SheetGridControl
{
    /// <summary>
    /// Puts CSV text on the sheet with its top left at the active cell, as one undo step (Spec 40.5). Refused whole, with the reason in <see cref="Notice"/>,
    /// when it doesn't fit. The header row, when there is one, is made bold. Returns the number of rows put.
    /// </summary>
    public int ImportCsvText(string text, CsvImportSettings settings)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return 0; }
        if (IsEditing) CancelEdit();
        var rows = CsvImport.Rows(text, settings);
        return PutInputs([.. rows.Select(r => r.Select((f, c) => CsvImport.Input(f, settings.TextColumns.Contains(c + 1))).ToList())], settings.HasHeader);
    }

    /// <summary>Puts a table of typed values at the active cell as one undo step (the first row bold when <paramref name="boldHeader"/>); refused whole when it doesn't fit. Returns the rows put.</summary>
    public int PutInputs(List<List<ParsedInput>> rows, bool boldHeader)
    {
        Notice = null;
        if (ReadOnly) { Notice = "This sheet is read-only."; return 0; }
        if (IsEditing) CancelEdit();
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        if (rows.Count == 0 || width == 0) { Notice = "There is nothing to put on the sheet."; return 0; }
        var origin = Selection.Active;
        if (origin.Row + rows.Count - 1 > SpreadsheetLimits.MaxRows) { Notice = $"That doesn't fit: it would run {origin.Row + rows.Count - 1 - SpreadsheetLimits.MaxRows:N0} rows past the last row."; return 0; }
        if (origin.Column + width - 1 > SpreadsheetLimits.MaxColumns) { Notice = $"That doesn't fit: it would run {origin.Column + width - 1 - SpreadsheetLimits.MaxColumns:N0} columns past the last column."; return 0; }
        if ((long)rows.Count * width > SpreadsheetLimits.MaxCellsPerSheet) { Notice = SpreadsheetLimits.TooMany("cells", (long)rows.Count * width, SpreadsheetLimits.MaxCellsPerSheet); return 0; }
        try
        {
            Log.Run(() =>
            {
                for (var r = 0; r < rows.Count; r++)
                    for (var c = 0; c < width; c++)
                    {
                        var address = new CellAddress(origin.Row + r, origin.Column + c);
                        SetCell(address, c < rows[r].Count ? rows[r][c] : new ParsedInput(CellValue.Empty), lenient: true);
                        if (r == 0 && boldHeader && _sheet.Get(address) is { } cell)
                        {
                            var style = _sheet.Owner.Styles[cell.Style].Clone();
                            style.Bold = true;
                            Put(address, new Cell { Value = cell.Value, Formula = cell.Formula, Style = _sheet.Owner.InternStyle(style), Extra = cell.Extra });
                        }
                    }
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return 0;
        }
        Selection.SelectRange(new CellRange(origin, new CellAddress(origin.Row + rows.Count - 1, origin.Column + width - 1)), origin);
        CellsChanged?.Invoke();
        InvalidateVisual();
        return rows.Count;
    }
}
