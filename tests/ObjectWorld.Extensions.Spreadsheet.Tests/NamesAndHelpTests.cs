using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class NamesAndHelpTests
{
    private static SheetGridControl NewGrid()
    {
        var grid = new SheetGridControl { MeasureText = t => t.Length * 7 };
        grid.Show(Workbook.CreateEmpty().Sheets[0]);
        grid.Measure(new Size(646, 422));
        grid.Arrange(new Rect(0, 0, 646, 422));
        return grid;
    }

    private static CellAddress A(string a)
    {
        Assert.True(CellAddress.TryParse(a, out var address));
        return address;
    }

    private static void Type(SheetGridControl g, string address, string text)
    {
        g.Selection.Select(A(address));
        g.SetEditText(text);
        Assert.True(g.Commit(), g.EditError);
    }

    [Fact]
    public void A_name_can_be_defined_used_undone_and_removed()
    {
        var g = NewGrid();
        Type(g, "B1", "5");
        g.Selection.Select(A("B1"));
        Assert.True(g.DefineName("Rate"));
        Type(g, "C1", "=Rate*2");
        Assert.Equal("10", g.CellText(g.Sheet.Get(A("C1"))!));
        Assert.NotNull(g.NameTargetOf("rate"));
        Assert.True(g.DeleteName("Rate"));
        Assert.Equal("#NAME?", g.CellText(g.Sheet.Get(A("C1"))!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A1")]
    [InlineData("1x")]
    [InlineData("a b")]
    [InlineData("TRUE")]
    public void Bad_names_are_refused(string name)
    {
        var g = NewGrid();
        Assert.NotNull(SheetGridControl.NameProblem(name, g.Book));
    }

    [Fact]
    public void A_name_can_not_be_used_twice()
    {
        var g = NewGrid();
        Assert.True(g.DefineName("Total"));
        Assert.False(g.DefineName("total"));
        Assert.NotNull(g.Notice);
    }

    [Fact]
    public void F4_cycles_a_reference()
    {
        var g = NewGrid();
        g.Selection.Select(A("C1"));
        g.SetEditText("=A1+B2");
        g.SetEditCaret(3);
        var seen = new List<string>();
        for (var i = 0; i < 4; i++) { Assert.True(g.CycleReference()); seen.Add(g.EditText); }
        Assert.Equal(["=$A$1+B2", "=A$1+B2", "=$A1+B2", "=A1+B2"], seen);
    }

    [Fact]
    public void Pointing_adds_cells_to_the_formula()
    {
        var g = NewGrid();
        g.Selection.Select(A("C1"));
        g.SetEditText("=SUM(");
        Assert.True(g.CanPoint);
        g.PointAt(A("A1"));
        Assert.Equal("=SUM(A1", g.EditText);
        g.PointAt(A("A1"), A("A3"));
        Assert.Equal("=SUM(A1:A3", g.EditText);
        Assert.Single(g.EditedReferences());
    }

    [Fact]
    public void Arrow_keys_point_and_shift_arrows_extend_the_range()
    {
        var g = NewGrid();
        g.Selection.Select(A("C1"));
        g.SetEditText("=SUM(");
        Assert.True(g.HandleKey(Avalonia.Input.Key.Down, Avalonia.Input.KeyModifiers.None));
        Assert.Equal("=SUM(C2", g.EditText);
        Assert.True(g.HandleKey(Avalonia.Input.Key.Left, Avalonia.Input.KeyModifiers.None));
        Assert.Equal("=SUM(B2", g.EditText);
        Assert.True(g.HandleKey(Avalonia.Input.Key.Down, Avalonia.Input.KeyModifiers.Shift));
        Assert.True(g.HandleKey(Avalonia.Input.Key.Down, Avalonia.Input.KeyModifiers.Shift));
        Assert.True(g.HandleKey(Avalonia.Input.Key.Right, Avalonia.Input.KeyModifiers.Shift));
        Assert.Equal("=SUM(B2:C4", g.EditText);
        Assert.True(g.HandleKey(Avalonia.Input.Key.Up, Avalonia.Input.KeyModifiers.None)); // without shift: a single cell again, from the last one
        Assert.Equal("=SUM(C3", g.EditText);
        Assert.Single(g.EditedReferences());
    }

    [Fact]
    public void Clicking_and_dragging_while_pointing_adds_a_cell_or_a_range()
    {
        var g = NewGrid();
        g.Selection.Select(A("D1"));
        g.SetEditText("=SUM(");
        static Avalonia.Point At(int row, int column) =>
            new(SheetGridControl.RowHeaderWidth + (column - 1) * 64 + 5, SheetGridControl.ColumnHeaderHeight + (row - 1) * 20 + 5);
        g.Press(At(2, 2));
        Assert.Equal("=SUM(B2", g.EditText);
        g.Drag(At(4, 3));
        Assert.Equal("=SUM(B2:C4", g.EditText);
        Assert.True(g.IsEditing); // pointing doesn't end the edit
    }

    [Fact]
    public void Help_suggests_functions_and_marks_the_argument()
    {
        Assert.Null(FormulaHelp.Hint("SU", 2));
        Assert.Contains("SUM", FormulaHelp.Hint("=su", 3)!);
        var hint = FormulaHelp.Hint("=IF(A1>2, ", 10)!;
        Assert.Contains("▸", hint);
        Assert.StartsWith("IF(", hint);
        Assert.Contains("not a function", FormulaHelp.Hint("=NOPE(", 6)!);
        Assert.Null(FormulaHelp.Hint("=1+2", 4));
    }
}
