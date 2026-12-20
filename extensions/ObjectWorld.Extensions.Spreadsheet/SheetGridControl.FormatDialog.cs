namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Everything the Format cells dialog sets at once (Spec 40.8). <see cref="BorderKind"/> null leaves the borders as they are.</summary>
public sealed record FormatCellsSettings
{
    public string? NumFmt { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strike { get; init; }
    public double? Size { get; init; }
    public string? Color { get; init; }
    public string? Fill { get; init; }
    public string? Align { get; init; }
    public string? VAlign { get; init; }
    public int Indent { get; init; }
    public bool Wrap { get; init; }
    /// <summary>outline, all, none, top, bottom, left or right; null leaves borders alone.</summary>
    public string? BorderKind { get; init; }
    public string BorderWeight { get; init; } = "thin";
}

public sealed partial class SheetGridControl
{
    /// <summary>The format of the active cell, as the dialog starts out.</summary>
    public FormatCellsSettings CurrentFormat()
    {
        var style = _sheet.Owner.Styles[_sheet.Get(Selection.Active)?.Style ?? LineStyleAt(Selection.Active)];
        return new FormatCellsSettings
        {
            NumFmt = style.NumFmt, Bold = style.Bold, Italic = style.Italic, Underline = style.Underline, Strike = style.Strike, Size = style.Size,
            Color = style.Color, Fill = style.Fill, Align = style.Align, VAlign = style.VAlign, Indent = style.Indent ?? 0, Wrap = style.Wrap,
        };
    }

    /// <summary>Sets the whole format of the selection in one undo step (number, font, fill, alignment, wrap and, when asked, borders).</summary>
    public bool ApplyFormat(FormatCellsSettings settings)
    {
        Notice = null;
        var done = false;
        try
        {
            Log.Run(() =>
            {
                done = FormatCells((s, _, _) =>
                {
                    s.NumFmt = string.IsNullOrEmpty(settings.NumFmt) || string.Equals(settings.NumFmt, "General", StringComparison.OrdinalIgnoreCase) ? null : settings.NumFmt;
                    s.Bold = settings.Bold; s.Italic = settings.Italic; s.Underline = settings.Underline; s.Strike = settings.Strike;
                    s.Size = settings.Size is > 0 and <= 409 ? settings.Size : null;
                    s.Color = settings.Color; s.Fill = settings.Fill;
                    s.Align = settings.Align is "left" or "center" or "right" ? settings.Align : null;
                    s.VAlign = settings.VAlign is "top" or "middle" or "bottom" ? settings.VAlign : null;
                    s.Indent = settings.Indent > 0 ? Math.Min(settings.Indent, 250) : null;
                });
                if (done) done = SetWrap(settings.Wrap);
                if (done && settings.BorderKind is { } kind) done = SetBorders(kind, settings.BorderWeight);
            });
        }
        catch (WorkbookException ex)
        {
            Notice = ex.Message;
            return false;
        }
        return done;
    }
}
