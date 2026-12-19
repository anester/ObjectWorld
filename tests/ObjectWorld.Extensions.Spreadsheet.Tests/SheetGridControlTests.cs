using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

// The grid draws itself, so nothing here renders: these drive the model and the input methods the pointer events call.
public class SheetGridControlTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null, double width = 646, double height = 422)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        fill?.Invoke(sheet);
        var grid = new SheetGridControl();
        grid.Show(sheet);
        grid.Measure(new Size(width, height));
        grid.Arrange(new Rect(0, 0, width, height));
        return grid;
    }

    private static Point CellPoint(int row, int column) =>
        new(SheetGridControl.RowHeaderWidth + (column - 1) * 64 + 5, SheetGridControl.ColumnHeaderHeight + (row - 1) * 20 + 5);

    [Fact]
    public void Hit_test_tells_cells_from_headers()
    {
        var g = NewGrid();
        Assert.Equal(GridHit.Cell, g.HitTest(CellPoint(3, 2), out var cell));
        Assert.Equal(new CellAddress(3, 2), cell);
        Assert.Equal(GridHit.ColumnHeader, g.HitTest(new Point(SheetGridControl.RowHeaderWidth + 70, 5), out cell));
        Assert.Equal(2, cell.Column);
        Assert.Equal(GridHit.RowHeader, g.HitTest(new Point(5, SheetGridControl.ColumnHeaderHeight + 45), out cell));
        Assert.Equal(3, cell.Row);
        Assert.Equal(GridHit.Corner, g.HitTest(new Point(5, 5), out _));
    }

    [Fact]
    public void Click_drag_and_ctrl_click_select_as_in_a_sheet()
    {
        var g = NewGrid();
        g.Press(CellPoint(2, 2));
        g.Drag(CellPoint(4, 3));
        g.Release();
        Assert.Equal("B2:C4", g.Selection.NameBoxText);
        g.Press(CellPoint(10, 5), ctrl: true);
        g.Release();
        Assert.Equal(2, g.Selection.Ranges.Count);
        Assert.Equal(new CellAddress(10, 5), g.Selection.Active);
        g.Press(CellPoint(8, 8), shift: true);
        g.Release();
        Assert.Equal("E8:H10", g.Selection.Last.ToString());
        Assert.Equal(2, g.Selection.Ranges.Count);
    }

    [Fact]
    public void Header_clicks_select_whole_columns_and_rows_and_drag_across_headers()
    {
        var g = NewGrid();
        g.Press(new Point(SheetGridControl.RowHeaderWidth + 70, 5)); // column B
        g.Drag(new Point(SheetGridControl.RowHeaderWidth + 200, 5)); // to column D
        g.Release();
        Assert.Equal("B:D", g.Selection.NameBoxText);
        g.Press(new Point(5, SheetGridControl.ColumnHeaderHeight + 45)); // row 3
        g.Drag(new Point(5, SheetGridControl.ColumnHeaderHeight + 85)); // to row 5
        g.Release();
        Assert.Equal("3:5", g.Selection.NameBoxText);
        g.Press(new Point(5, 5));
        Assert.Equal(string.Concat("A1:XFD", SpreadsheetLimits.MaxRows), g.Selection.NameBoxText);
    }

    [Fact]
    public void Scrolling_reaches_the_last_row_and_column_without_adding_anything()
    {
        var g = NewGrid(s => s.Set(new CellAddress(3, 3), new Cell { Value = CellValue.Of(1) }));
        Assert.Equal(0, g.ScrollY);
        g.ScrollBy(0, 1e12);
        Assert.Equal(g.Geometry.TotalHeight - g.ViewportHeight, g.ScrollY);
        Assert.Equal(SpreadsheetLimits.MaxRows, g.VisibleRange.LastRow);
        g.ScrollBy(1e12, 0);
        Assert.Equal(SpreadsheetLimits.MaxColumns, g.VisibleRange.LastColumn);
        g.ScrollBy(-1e12, -1e12);
        Assert.Equal(0, g.ScrollX);
        Assert.Equal(1, g.VisibleRange.FirstRow);
    }

    [Fact]
    public void Scroll_extent_is_the_used_range_plus_a_screenful_and_grows_as_you_scroll()
    {
        var g = NewGrid(s => s.Set(new CellAddress(100, 4), new Cell { Value = CellValue.Of(1) }));
        var (w, h) = g.ScrollExtent;
        Assert.Equal(100 * 20 + g.ViewportHeight, h);
        Assert.Equal(4 * 64 + g.ViewportWidth, w);
        g.ScrollBy(0, 5000);
        Assert.Equal(5000 + g.ViewportHeight, g.ScrollExtent.Height);
        Assert.True(g.ScrollExtent.Height < g.Geometry.TotalHeight);
    }

    [Fact]
    public void Selecting_a_cell_scrolls_it_into_view_and_dragging_past_the_edge_scrolls()
    {
        var g = NewGrid();
        g.Selection.Select(new CellAddress(200, 1));
        Assert.True(g.ScrollY > 0);
        Assert.InRange(200, g.VisibleRange.FirstRow, g.VisibleRange.LastRow);
        g.SetScroll(0, 0);
        g.Press(CellPoint(2, 2));
        g.Drag(new Point(CellPoint(2, 2).X, g.Bounds.Height + 100));
        Assert.True(g.ScrollY > 0);
        Assert.True(g.Selection.Last.LastRow > 20);
        g.Release();
    }

    [Fact]
    public void Hidden_columns_are_skipped_by_hit_testing()
    {
        var g = NewGrid(s => s.Columns[2] = new LineInfo { Hidden = true });
        g.HitTest(CellPoint(1, 2), out var cell);
        Assert.Equal(3, cell.Column);
    }

    [Fact]
    public void Status_bar_sums_the_numeric_cells_of_the_selection()
    {
        var g = NewGrid(s =>
        {
            s.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(2) });
            s.Set(new CellAddress(2, 1), new Cell { Value = CellValue.Of(4) });
            s.Set(new CellAddress(3, 1), new Cell { Value = CellValue.Of("text") });
            s.Set(new CellAddress(9, 9), new Cell { Value = CellValue.Of(100) });
        });
        g.Selection.SelectRange(new CellRange(new CellAddress(1, 1), new CellAddress(3, 1)));
        var stats = SelectionStats.Of(g.Sheet, g.Selection);
        Assert.Equal(2, stats.Count);
        Assert.Equal(6, stats.Sum);
        Assert.Equal(3, stats.Average);
        g.Selection.Select(new CellAddress(5, 5));
        Assert.Null(SelectionStats.Of(g.Sheet, g.Selection).Average);
    }

    [Theory]
    [InlineData(12.5, "12.5")]
    [InlineData(1.0, "1")]
    public void Numbers_show_plainly_in_general_format(double n, string text) =>
        Assert.Equal(text, SheetGridControl.DisplayText(CellValue.Of(n)));
}
