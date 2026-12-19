using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class StructureTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        fill?.Invoke(sheet);
        var grid = new SheetGridControl();
        grid.MeasureText = text => text.Length * 7;
        grid.Show(sheet);
        grid.Measure(new Size(646, 422));
        grid.Arrange(new Rect(0, 0, 646, 422));
        return grid;
    }

    private static CellAddress A(string a)
    {
        Assert.True(CellAddress.TryParse(a, out var address));
        return address;
    }

    private static void Num(Sheet s, string a, double n) => s.Set(A(a), new Cell { Value = CellValue.Of(n) });
    private static void Formula(Sheet s, string a, string f) => s.Set(A(a), new Cell { Formula = f });

    private static string Text(SheetGridControl g, string a) =>
        g.Sheet.Get(A(a)) is { } c ? (c.Formula is { } f ? "=" + f : SheetGridControl.DisplayText(c.Value)) : "";

    [Theory]
    [InlineData("SUM(A1:A5)", 3, 1, "SUM(A1:A6)")]
    [InlineData("SUM(A3:A5)", 3, 1, "SUM(A4:A6)")]
    [InlineData("A2+A3", 3, 2, "A2+A5")]
    public void Inserting_rows_moves_references_at_or_after_them(string formula, int at, int count, string expected)
    {
        var g = NewGrid(s => { Formula(s, "C1", formula); Num(s, "A2", 1); });
        Assert.True(g.InsertLines(false, at, count));
        Assert.Equal("=" + expected, Text(g, "C1"));
    }

    [Fact]
    public void Insert_rows_shifts_cells_sizes_and_selects_the_new_rows_and_undo_restores_all()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Num(s, "A2", 2); Num(s, "B3", 3); s.Rows[2] = new LineInfo { Size = 40 }; });
        Assert.True(g.InsertLines(false, 2, 2));
        Assert.Equal("1", Text(g, "A1"));
        Assert.Equal("", Text(g, "A2"));
        Assert.Equal("2", Text(g, "A4"));
        Assert.Equal("3", Text(g, "B5"));
        Assert.Equal(40, g.Sheet.Rows[4].Size);
        Assert.False(g.Sheet.Rows.ContainsKey(2));
        Assert.Equal("2:3", g.Selection.Last.ToString());
        Assert.True(g.Undo());
        Assert.Equal("2", Text(g, "A2"));
        Assert.Equal("3", Text(g, "B3"));
        Assert.Equal(40, g.Sheet.Rows[2].Size);
        Assert.True(g.Redo());
        Assert.Equal("2", Text(g, "A4"));
        Assert.Equal(40, g.Sheet.Rows[4].Size);
    }

    [Fact]
    public void Deleting_rows_removes_cells_shrinks_ranges_and_breaks_single_references()
    {
        var g = NewGrid(s =>
        {
            for (var r = 1; r <= 5; r++) Num(s, "A" + r, r);
            Formula(s, "C1", "SUM(A1:A5)");
            Formula(s, "C2", "A3+A5");
            Formula(s, "C3", "SUM(A3:A4)");
        });
        Assert.True(g.DeleteLines(false, 3, 2));
        Assert.Equal("5", Text(g, "A3"));
        Assert.Equal("", Text(g, "A4"));
        Assert.Equal("=SUM(A1:A3)", Text(g, "C1"));
        Assert.Equal("=#REF!+A3", Text(g, "C2"));
        Assert.Equal("", Text(g, "C3"));
        Assert.True(g.Undo());
        Assert.Equal("=SUM(A3:A4)", Text(g, "C3"));
        Assert.Equal("=A3+A5", Text(g, "C2"));
        Assert.Equal("3", Text(g, "A3"));
    }

    [Fact]
    public void Columns_work_the_same_way_and_other_sheets_references_follow()
    {
        var g = NewGrid(s => { Num(s, "B1", 1); Num(s, "C1", 2); });
        var other = g.Sheet.Owner.AddSheet("Other");
        other.Set(A("A1"), new Cell { Formula = "Sheet1!C1+C1" });
        Assert.True(g.InsertLines(true, 2, 1));
        Assert.Equal("1", Text(g, "C1"));
        Assert.Equal("2", Text(g, "D1"));
        Assert.Equal("=Sheet1!D1+C1", other.Get(A("A1"))!.Formula is { } f ? "=" + f : "");
        Assert.True(g.DeleteLines(true, 1, 1));
        Assert.Equal("1", Text(g, "B1"));
    }

    [Fact]
    public void Cells_that_would_fall_off_the_grid_refuse_an_insert()
    {
        var g = NewGrid(s => Num(s, "A" + SpreadsheetLimits.MaxRows, 1));
        Assert.False(g.InsertLines(false, 1, 1));
        Assert.Contains("pushed past", g.Notice);
        Assert.Equal(1, g.Sheet.CellCount);
        Assert.False(g.Log.CanUndo);
    }

    [Fact]
    public void Size_hide_unhide_and_autofit_are_undoable_steps()
    {
        var g = NewGrid(s => s.Set(A("B1"), new Cell { Value = CellValue.Of("a rather long piece of text") }));
        Assert.True(g.SetLineSize(true, 1, 2, 100));
        Assert.Equal(100, g.Geometry.ColumnWidth(2));
        Assert.True(g.AutoFit(true, 2, 2));
        Assert.True(g.Geometry.ColumnWidth(2) > 100);
        Assert.True(g.Undo());
        Assert.Equal(100, g.Geometry.ColumnWidth(2));
        Assert.False(g.SetLineSize(true, 1, 1, 0));
        Assert.True(g.SetHidden(false, 3, 4, true));
        Assert.Equal(0, g.Geometry.RowHeight(3));
        Assert.True(g.SetHidden(false, 1, 10, false));
        Assert.Equal(SpreadsheetLimits.DefaultRowHeight, g.Geometry.RowHeight(3));
        Assert.Empty(g.Sheet.Rows);
        Assert.True(g.Undo());
        Assert.Equal(0, g.Geometry.RowHeight(4));
    }

    [Fact]
    public void Selected_lines_commands_need_whole_rows_or_columns()
    {
        var g = NewGrid(s => Num(s, "A1", 1));
        Assert.False(g.InsertSelected());
        Assert.Contains("whole rows", g.Notice);
        g.Selection.SelectRows(1, 2);
        Assert.True(g.InsertSelected());
        Assert.Equal("1", Text(g, "A3"));
        g.Selection.SelectColumns(3, 3);
        Assert.True(g.HideSelected());
        Assert.Equal(0, g.Geometry.ColumnWidth(3));
        Assert.True(g.UnhideSelected());
        Assert.Equal(SpreadsheetLimits.DefaultColumnWidth, g.Geometry.ColumnWidth(3));
    }

    [Fact]
    public void Read_only_sheets_refuse_structure_changes()
    {
        var g = NewGrid();
        g.ReadOnly = true;
        Assert.False(g.InsertLines(false, 1));
        Assert.False(g.SetLineSize(true, 1, 1, 50));
    }
}
