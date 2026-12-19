namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What the status bar shows for a selection: Sum, Average and Count of its numeric cells (counted once even if ranges overlap).</summary>
public readonly record struct SelectionStats(int Count, double Sum)
{
    public double? Average => Count == 0 ? null : Sum / Count;

    public static SelectionStats Of(Sheet sheet, GridSelection selection)
    {
        var count = 0;
        var sum = 0.0;
        foreach (var (address, cell) in sheet.Cells)
        {
            if (cell.Value.Kind != CellValueKind.Number || !selection.IsSelected(address)) continue;
            count++;
            sum += cell.Value.Number;
        }
        return new SelectionStats(count, sum);
    }
}
