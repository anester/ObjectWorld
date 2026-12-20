using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

/// <summary>Spec 40.8: what the dialogs apply to the grid (the dialogs themselves are checked in the Desktop tests).</summary>
public class DialogModelTests
{
    private static SheetGridControl NewGrid()
    {
        var book = Workbook.CreateEmpty();
        var grid = new SheetGridControl { MeasureText = t => t.Length * 7 };
        grid.Show(book.Sheets[0]);
        grid.Measure(new Size(646, 422));
        grid.Arrange(new Rect(0, 0, 646, 422));
        return grid;
    }

    private static CellAddress A(string a)
    {
        Assert.True(CellAddress.TryParse(a, out var address));
        return address;
    }

    [Fact]
    public void ApplyFormat_SetsNumberFontFillAlignmentAndBorders_AsOneUndoStep()
    {
        var g = NewGrid();
        g.Selection.Select(A("B2"));
        g.PutInputs([[new ParsedInput(CellValue.Of(1234.5))]], false);
        Assert.True(CellRange.TryParse("B2:C3", out var range));
        g.Selection.SelectRange(range, A("B2"));

        var settings = new FormatCellsSettings
        {
            NumFmt = "#,##0.00", Bold = true, Italic = true, Size = 14, Color = "#D93025", Fill = "#CFE2F3", Align = "right", VAlign = "middle", Indent = 2,
            Wrap = false, BorderKind = "outline", BorderWeight = "thick",
        };
        Assert.True(g.ApplyFormat(settings));
        var style = g.Sheet.Owner.Styles[g.Sheet.Get(A("B2"))!.Style];
        Assert.Equal(("#,##0.00", true, true, 14.0, "#D93025", "#CFE2F3", "right", "middle", 2), (style.NumFmt, style.Bold, style.Italic, style.Size, style.Color, style.Fill, style.Align, style.VAlign, style.Indent));
        Assert.Equal("thick", style.GetBorder("top"));
        Assert.Equal("thick", style.GetBorder("left"));
        Assert.Null(style.GetBorder("bottom")); // B2 is not on the bottom edge of B2:C3
        Assert.Equal("1,234.50", SheetGridControl.DisplayText(g.Sheet.Get(A("B2"))!.Value) is var _ ? NumberFormat.Format(g.Sheet.Get(A("B2"))!.Value, style.NumFmt).Text : "");

        g.Selection.Select(A("B2"));
        var read = g.CurrentFormat();
        Assert.Equal(("#,##0.00", true, "right"), (read.NumFmt, read.Bold, read.Align));

        g.Selection.SelectRange(range, A("B2"));
        Assert.True(g.Undo());
        var undone = g.Sheet.Owner.Styles[g.Sheet.Get(A("B2"))!.Style];
        Assert.Null(undone.NumFmt);
        Assert.False(undone.Bold);
        Assert.Null(undone.GetBorder("top"));
    }

    [Fact]
    public void ApplyFormat_WithoutBorderKind_LeavesBordersAlone_AndGeneralClearsTheNumberFormat()
    {
        var g = NewGrid();
        g.Selection.Select(A("A1"));
        Assert.True(g.SetBorders("all"));
        Assert.True(g.SetNumberFormat("0.0"));
        Assert.True(g.ApplyFormat(new FormatCellsSettings { NumFmt = "General", Bold = true }));
        var style = g.Sheet.Owner.Styles[g.Sheet.Get(A("A1"))?.Style ?? 0];
        Assert.Null(style.NumFmt);
        Assert.Equal("thin", style.GetBorder("top"));
    }

    [Fact]
    public void SortRange_IsTheSelectionOrTheRegion_AndTheHeaderIsFound()
    {
        var g = NewGrid();
        g.Selection.Select(A("B2"));
        g.PutInputs([[new ParsedInput(CellValue.Of("Name")), new ParsedInput(CellValue.Of("Qty"))], [new ParsedInput(CellValue.Of("b")), new ParsedInput(CellValue.Of(2))], [new ParsedInput(CellValue.Of("a")), new ParsedInput(CellValue.Of(1))]], false);
        g.Selection.Select(A("C3"));
        Assert.Equal("B2:C4", g.SortRange.ToString());
        Assert.True(g.SortRangeHasHeader);
        Assert.True(g.Sort([new SortKey(3, true), new SortKey(2, false)], g.SortRangeHasHeader));
        Assert.Equal("b", g.Sheet.Get(A("B3"))!.Value.Text);
    }

    [Fact]
    public void LineSize_ReportsTheDrawnSize_AndSetLineSizeChangesIt()
    {
        var g = NewGrid();
        Assert.Equal(SpreadsheetLimits.DefaultColumnWidth, g.LineSize(true, 2));
        Assert.True(g.SetLineSize(true, 2, 3, 120));
        Assert.Equal(120, g.LineSize(true, 3));
        Assert.True(g.Undo());
        Assert.Equal(SpreadsheetLimits.DefaultColumnWidth, g.LineSize(true, 3));
    }

    [Fact]
    public void PasteSpecial_UsesTheRequestHandler_AndTransposeReachesPasteText()
    {
        var g = NewGrid();
        var asked = 0;
        g.PasteSpecialRequested = () => asked++;
        Assert.True(g.HandleKey(Avalonia.Input.Key.V, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Alt));
        Assert.Equal(1, asked);

        g.Selection.Select(A("A1"));
        Assert.True(g.PasteText("a\tb\tc", PasteMode.All, transpose: false));
        g.Selection.Select(A("A5"));
        Assert.True(g.PasteText("1\t2\n3\t4", PasteMode.Values, transpose: true));
        Assert.Equal(3, g.Sheet.Get(A("B5"))!.Value.Number); // rows became columns
    }
}

/// <summary>Spec 40.9: names that follow rows and columns, theme colours and drag-scroll.</summary>
public class GridDetailTests
{
    private static SheetGridControl NewGrid(double width = 646, double height = 422)
    {
        var book = Workbook.CreateEmpty();
        var grid = new SheetGridControl { MeasureText = t => t.Length * 7 };
        grid.Show(book.Sheets[0]);
        grid.Measure(new Size(width, height));
        grid.Arrange(new Rect(0, 0, width, height));
        return grid;
    }

    private static CellAddress A(string a)
    {
        Assert.True(CellAddress.TryParse(a, out var address));
        return address;
    }

    [Fact]
    public void DefinedNames_FollowInsertedAndDeletedRowsAndColumns_AndUndo()
    {
        var g = NewGrid();
        g.Selection.Select(A("C4"));
        Assert.True(g.DefineName("Total"));
        var book = g.Sheet.Owner;
        Assert.Equal("Sheet1!$C$4", book.Names["Total"]);

        Assert.True(g.InsertLines(false, 2, 3));
        Assert.Equal("Sheet1!$C$7", book.Names["Total"]);
        Assert.True(g.InsertLines(true, 1));
        Assert.Equal("Sheet1!$D$7", book.Names["Total"]);
        Assert.True(g.DeleteLines(false, 1, 2));
        Assert.Equal("Sheet1!$D$5", book.Names["Total"]);

        Assert.True(g.Undo());
        Assert.Equal("Sheet1!$D$7", book.Names["Total"]);

        // Deleting the row it points at breaks it, visibly.
        Assert.True(g.DeleteLines(false, 7));
        Assert.Contains("#REF!", book.Names["Total"]);
        Assert.True(g.Undo());
        Assert.Equal("Sheet1!$D$7", book.Names["Total"]);
    }

    [Fact]
    public void Colours_FollowTheThemeOrTheOverride()
    {
        var g = NewGrid();
        Assert.Same(SheetGridControl.GridColours.Light, g.Colours);
        g.DarkOverride = true;
        Assert.Same(SheetGridControl.GridColours.Dark, g.Colours);
        Assert.NotEqual(((Avalonia.Media.ISolidColorBrush)g.Colours.Back).Color, ((Avalonia.Media.ISolidColorBrush)SheetGridControl.GridColours.Light.Back).Color);
        g.DarkOverride = false;
        Assert.Same(SheetGridControl.GridColours.Light, g.Colours);
    }

    [Fact]
    public void DragPastTheEdge_KeepsScrollingOnTheTimer_UntilReleased()
    {
        var g = NewGrid(300, 200);
        g.Press(new Point(SheetGridControl.RowHeaderWidth + 5, SheetGridControl.ColumnHeaderHeight + 5));
        var below = new Point(SheetGridControl.RowHeaderWidth + 5, 260);
        g.Drag(below);
        Assert.True(g.IsAutoScrolling);
        var first = g.ScrollY;
        Assert.True(first > 0);
        g.TickAutoScroll();
        g.TickAutoScroll();
        Assert.True(g.ScrollY > first); // scrolled again without the pointer moving
        Assert.True(g.Selection.Last.LastRow > 10);

        g.Drag(new Point(SheetGridControl.RowHeaderWidth + 5, 100)); // back inside: stops
        Assert.False(g.IsAutoScrolling);
        g.Drag(below);
        Assert.True(g.IsAutoScrolling);
        g.Release();
        Assert.False(g.IsAutoScrolling);
    }
}
