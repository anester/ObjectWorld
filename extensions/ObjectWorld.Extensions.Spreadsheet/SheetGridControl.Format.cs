namespace ObjectWorld.Extensions.Spreadsheet;

// Formatting (Spec 37 §7): every change goes through FormatCells, one undo step each.
public sealed partial class SheetGridControl
{
    private CellStyle? _painter;

    /// <summary>The style a typed cell gets when its column (or else its row) has been formatted as a whole.</summary>
    private int LineStyleAt(CellAddress address)
    {
        if (_sheet.Columns.TryGetValue(address.Column, out var column) && column.Style != 0) return column.Style;
        return _sheet.Rows.TryGetValue(address.Row, out var row) ? row.Style : 0;
    }

    /// <summary>
    /// Changes the style of every selected cell. A selection of whole rows or columns changes the style of the line (so cells typed there later
    /// get it) and of the cells already in it. <paramref name="change"/> gets a copy of the cell's style, the cell and the range it is in.
    /// </summary>
    public bool FormatCells(Action<CellStyle, CellAddress, CellRange> change, bool cellsOnly = false)
    {
        return Structural(() =>
        {
            var styles = _sheet.Owner.Styles;
            int Mutate(int index, CellAddress address, CellRange range)
            {
                var copy = styles[index].Clone();
                change(copy, address, range);
                return _sheet.Owner.InternStyle(copy);
            }
            foreach (var range in Selection.Ranges)
            {
                if (range.IsWholeColumns || range.IsWholeRows)
                {
                    if (cellsOnly) throw new WorkbookException("Select cells, not whole rows or columns, for this.");
                    var columns = !range.IsWholeRows || range.IsWholeColumns;
                    if (range.IsWholeColumns && range.IsWholeRows) columns = true;
                    var (first, last) = columns ? (range.FirstColumn, range.LastColumn) : (range.FirstRow, range.LastRow);
                    if (last - first >= 100_000) throw new WorkbookException("Format at most 100,000 rows or columns at a time.");
                    var lines = LinesOf(columns);
                    for (var i = first; i <= last; i++)
                    {
                        var line = Line(lines, i);
                        line.Style = Mutate(line.Style, columns ? new CellAddress(1, i) : new CellAddress(i, 1), range);
                        Tidy(lines, i);
                    }
                    foreach (var (address, cell) in _sheet.Cells.Where(c => range.Contains(c.Key)).ToList())
                    {
                        var copy = cell.Clone();
                        copy.Style = Mutate(cell.Style, address, range);
                        Put(address, copy);
                    }
                    continue;
                }
                foreach (var address in CellsIn(range))
                {
                    var old = _sheet.Get(address);
                    var copy = old?.Clone() ?? new Cell();
                    copy.Style = Mutate(old?.Style ?? LineStyleAt(address), address, range);
                    Put(address, copy);
                }
            }
        });
    }

    public bool SetNumberFormat(string? format) =>
        FormatCells((s, _, _) => s.NumFmt = string.IsNullOrEmpty(format) || string.Equals(format, "General", StringComparison.OrdinalIgnoreCase) ? null : format);

    public bool SetFontSize(double? size) => FormatCells((s, _, _) => s.Size = size is > 0 and <= 409 ? size : null);
    public bool SetFontColor(string? color) => FormatCells((s, _, _) => s.Color = color);
    public bool SetFill(string? color) => FormatCells((s, _, _) => s.Fill = color);
    public bool SetAlign(string? align) => FormatCells((s, _, _) => s.Align = align is "left" or "center" or "right" ? align : null);
    public bool SetVAlign(string? align) => FormatCells((s, _, _) => s.VAlign = align is "top" or "middle" or "bottom" ? align : null);
    public bool SetIndent(int indent) => FormatCells((s, _, _) => s.Indent = indent > 0 ? Math.Min(indent, 250) : null);

    /// <summary>Wraps or unwraps text; wrapped rows grow to fit (a row goes back to the default height when nothing in it wraps).</summary>
    public bool SetWrap(bool wrap)
    {
        if (!FormatCells((s, _, _) => s.Wrap = wrap)) return false;
        var rows = Selection.Ranges.Where(r => !r.IsWholeRows && !r.IsWholeColumns).ToList();
        foreach (var range in rows)
            if (range.LastRow - range.FirstRow < 1000)
                AutoFit(false, range.FirstRow, range.LastRow);
        return true;
    }

    /// <summary>Borders on the selected cells: <c>outline</c>, <c>all</c>, <c>none</c>, or one of <c>top</c>, <c>bottom</c>, <c>left</c>, <c>right</c>; weight <c>thin</c> or <c>thick</c>.</summary>
    public bool SetBorders(string kind, string weight = "thin")
    {
        if (weight is not ("thin" or "thick")) weight = "thin";
        return FormatCells((s, a, range) =>
        {
            void Side(string side, bool on) { if (on) s.SetBorder(side, weight); }
            switch (kind)
            {
                case "none": foreach (var side in new[] { "top", "bottom", "left", "right" }) s.SetBorder(side, null); break;
                case "all": foreach (var side in new[] { "top", "bottom", "left", "right" }) Side(side, true); break;
                case "outline":
                    Side("top", a.Row == range.FirstRow);
                    Side("bottom", a.Row == range.LastRow);
                    Side("left", a.Column == range.FirstColumn);
                    Side("right", a.Column == range.LastColumn);
                    break;
                case "top" or "bottom" or "left" or "right":
                    Side(kind, kind switch { "top" => a.Row == range.FirstRow, "bottom" => a.Row == range.LastRow, "left" => a.Column == range.FirstColumn, _ => a.Column == range.LastColumn });
                    break;
            }
        }, cellsOnly: true);
    }

    /// <summary>Clears every format of the selection (the values stay).</summary>
    public bool ClearFormats() => FormatCells((s, _, _) => s.CopyFrom(new CellStyle()));

    // ---- Format painter ----

    public bool FormatPainterActive => _painter is not null;

    /// <summary>Takes the format of the active cell; the next click or range selected gets it.</summary>
    public void BeginFormatPainter() => _painter = _sheet.Owner.Styles[_sheet.Get(Selection.Active)?.Style ?? LineStyleAt(Selection.Active)].Clone();

    public void CancelFormatPainter() => _painter = null;

    /// <summary>Paints the held format onto the selection.</summary>
    public bool PaintFormat()
    {
        var style = _painter;
        _painter = null;
        return style is not null && FormatCells((s, _, _) => s.CopyFrom(style));
    }
}
