namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Where the keys move the active cell (Spec 37 §4). Pure functions of the sheet, so each one is tested without a window.</summary>
public static class GridNavigator
{
    public static bool IsFilled(Sheet sheet, CellAddress a) => sheet.Get(a) is { } c && (!c.Value.IsEmpty || c.Formula is not null);

    /// <summary>One step, stopping at the grid's edge.</summary>
    public static CellAddress Step(CellAddress from, int dRow, int dColumn) =>
        new(Math.Clamp(from.Row + dRow, 1, SpreadsheetLimits.MaxRows), Math.Clamp(from.Column + dColumn, 1, SpreadsheetLimits.MaxColumns));

    /// <summary>
    /// Ctrl+Arrow: if the cell and the next one are filled, to the end of that run; otherwise to the next filled cell; otherwise to the edge.
    /// </summary>
    public static CellAddress Jump(Sheet sheet, CellAddress from, int dRow, int dColumn)
    {
        var vertical = dRow != 0;
        var step = vertical ? dRow : dColumn;
        var max = vertical ? SpreadsheetLimits.MaxRows : SpreadsheetLimits.MaxColumns;
        var at = vertical ? from.Row : from.Column;
        var filled = new HashSet<int>();
        foreach (var (a, c) in sheet.Cells)
        {
            if ((vertical ? a.Column == from.Column : a.Row == from.Row) && (!c.Value.IsEmpty || c.Formula is not null))
                filled.Add(vertical ? a.Row : a.Column);
        }
        var next = at + step;
        int target;
        if (next < 1 || next > max) target = at;
        else if (filled.Contains(at) && filled.Contains(next))
        {
            target = next;
            while (target + step >= 1 && target + step <= max && filled.Contains(target + step)) target += step;
        }
        else
        {
            target = step > 0 ? max : 1;
            var best = int.MaxValue;
            foreach (var p in filled)
            {
                var distance = (p - at) * step;
                if (distance > 0 && distance < best)
                {
                    best = distance;
                    target = p;
                }
            }
        }
        return vertical ? new CellAddress(target, from.Column) : new CellAddress(from.Row, target);
    }

    /// <summary>Ctrl+End: the last used cell (A1 on an empty sheet).</summary>
    public static CellAddress LastUsed(Sheet sheet) => sheet.UsedRange() ?? new CellAddress(1, 1);

    /// <summary>The first unhidden line at or after the start, going in the given direction.</summary>
    public static CellAddress SkipHidden(Sheet sheet, CellAddress from, int dRow, int dColumn)
    {
        var a = from;
        while (true)
        {
            var hidden = dRow != 0
                ? sheet.Rows.TryGetValue(a.Row, out var r) && r.Hidden
                : sheet.Columns.TryGetValue(a.Column, out var c) && c.Hidden;
            if (!hidden) return a;
            var next = Step(a, dRow, dColumn);
            if (next == a) return from;
            a = next;
        }
    }
}
