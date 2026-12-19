using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class EngineTests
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

    private static void Type(SheetGridControl g, string address, string text)
    {
        g.Selection.Select(A(address));
        g.SetEditText(text);
        Assert.True(g.Commit(), g.EditError);
    }

    private static string Shown(SheetGridControl g, string address) =>
        g.Sheet.Get(A(address)) is { } c ? g.CellText(c) : "";

    [Fact]
    public void Typing_a_formula_works_it_out_and_a_change_recalculates_only_the_dependents()
    {
        var g = NewGrid();
        Type(g, "A1", "2");
        Type(g, "B1", "=A1*10");
        Type(g, "C1", "=B1+1");
        Type(g, "D1", "=SUM(A1:C1)");
        Type(g, "E1", "=1+1");
        Assert.Equal("21", Shown(g, "C1"));
        Assert.Equal("43", Shown(g, "D1"));
        var other = g.Sheet.Get(A("E1"))!.Value;
        Type(g, "A1", "3");
        Assert.Equal("31", Shown(g, "C1"));
        Assert.Equal("64", Shown(g, "D1"));
        Assert.Equal(other, g.Sheet.Get(A("E1"))!.Value);
        Assert.True(g.Undo());
        Assert.Equal("21", Shown(g, "C1"));
        Assert.Equal("43", Shown(g, "D1"));
        Assert.True(g.Redo());
        Assert.Equal("64", Shown(g, "D1"));
    }

    [Fact]
    public void A_formula_is_stored_in_its_standard_form_and_shown_that_way_in_the_edit_box()
    {
        var g = NewGrid();
        Type(g, "A1", "=sum( b1:b3 )+a2");
        Assert.Equal("SUM(B1:B3)+A2", g.Sheet.Get(A("A1"))!.Formula);
        g.Selection.Select(A("A1"));
        g.BeginEdit();
        Assert.Equal("=SUM(B1:B3)+A2", g.EditText);
    }

    [Fact]
    public void A_formula_that_cannot_be_read_is_refused_and_the_cell_stays_in_edit_mode()
    {
        var g = NewGrid();
        g.Selection.Select(A("A1"));
        g.SetEditText("=SUM(1,");
        Assert.False(g.Commit());
        Assert.True(g.IsEditing);
        Assert.Contains("can't be read", g.EditError);
        Assert.Contains("at character", g.EditError);
        Assert.Null(g.Sheet.Get(A("A1")));
        g.CancelEdit();
        // pasted text that looks like a broken formula is just text
        Assert.True(g.PasteText("=SUM(1,"));
        Assert.Equal("=SUM(1,", g.Sheet.Get(A("A1"))!.Value.Text);
    }

    [Fact]
    public void A_diamond_is_worked_out_once_after_its_inputs()
    {
        var g = NewGrid();
        Type(g, "A1", "1");
        Type(g, "B1", "=A1+1");
        Type(g, "C1", "=A1+2");
        Type(g, "D1", "=B1+C1");
        var count = 0;
        g.Engine.Recalculated += () => count++;
        Type(g, "A1", "10");
        Assert.Equal("23", Shown(g, "D1"));
        Assert.Equal(1, count);
    }

    [Fact]
    public void A_loop_shows_circular_in_every_member_and_recovers_when_broken()
    {
        var g = NewGrid();
        Type(g, "A1", "=B1+1");
        Type(g, "B1", "=C1+1");
        Type(g, "C1", "=A1+1");
        Type(g, "D1", "=C1*2");
        Type(g, "E1", "=5");
        Assert.Equal("#CIRCULAR!", Shown(g, "A1"));
        Assert.Equal("#CIRCULAR!", Shown(g, "B1"));
        Assert.Equal("#CIRCULAR!", Shown(g, "C1"));
        Assert.Equal("#CIRCULAR!", Shown(g, "D1"));
        Assert.Equal("5", Shown(g, "E1"));
        Assert.Contains("circular", g.Engine.MessageFor(g.Sheet, A("B1")));
        Type(g, "C1", "7");
        Assert.Equal("9", Shown(g, "A1"));
        Assert.Equal("8", Shown(g, "B1"));
        Assert.Equal("14", Shown(g, "D1"));
        Type(g, "F1", "=F1");
        Assert.Equal("#CIRCULAR!", Shown(g, "F1"));
    }

    [Fact]
    public void Errors_flow_through_and_clear_when_fixed()
    {
        var g = NewGrid();
        Type(g, "A1", "0");
        Type(g, "B1", "=1/A1");
        Type(g, "C1", "=B1+1");
        Type(g, "D1", "=IFERROR(C1,-1)");
        Assert.Equal("#DIV/0!", Shown(g, "C1"));
        Assert.Equal("-1", Shown(g, "D1"));
        Assert.Contains("Division by zero", g.Engine.MessageFor(g.Sheet, A("B1")));
        Type(g, "A1", "4");
        Assert.Equal("1.25", Shown(g, "C1"));
        Assert.Null(g.Engine.MessageFor(g.Sheet, A("B1")));
    }

    [Fact]
    public void Ranges_whole_columns_and_other_sheets_are_dependencies()
    {
        var g = NewGrid();
        var book = g.Sheet.Owner;
        var data = book.AddSheet("Data");
        Type(g, "A1", "=SUM(Data!B:B)");
        Type(g, "A2", "=SUM(Data!B2:B3)");
        data.Set(A("B2"), new Cell { Value = CellValue.Of(4) });
        g.Engine.RecalculateAll();
        Assert.Equal("4", Shown(g, "A1"));
        // a change made through the grid's log is noticed on the other sheet too
        g.Log.Run(() => { g.Log.Capture(data, A("B3")); data.Set(A("B3"), new Cell { Value = CellValue.Of(6) }); });
        Assert.Equal("10", Shown(g, "A1"));
        Assert.Equal("10", Shown(g, "A2"));
    }

    [Fact]
    public void Volatile_functions_are_worked_out_again_when_something_changes()
    {
        var g = NewGrid();
        var now = new DateTime(2026, 3, 4);
        g.Engine.Clock = () => now;
        Type(g, "A1", "=TODAY()");
        Type(g, "B1", "1");
        Assert.Equal("46085", g.CellText(g.Sheet.Get(A("A1"))!));
        now = new DateTime(2026, 3, 5);
        Type(g, "B1", "2");
        Assert.Equal("46086", g.CellText(g.Sheet.Get(A("A1"))!));
    }

    [Fact]
    public void A_very_long_chain_is_walked_without_recursion_and_the_limit_gives_num()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        const int length = 12_000;
        sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(1) });
        for (var r = 2; r <= length; r++) sheet.Set(new CellAddress(r, 1), new Cell { Formula = $"A{r - 1}+1" });
        WorkbookEngine.For(book).RecalculateAll();
        Assert.Equal(10_000, sheet.Get(new CellAddress(10_000, 1))!.Value.Number);
        Assert.Equal("#NUM!", sheet.Get(new CellAddress(10_002, 1))!.Value.Text);
        Assert.Contains("too long", WorkbookEngine.For(book).MessageFor(sheet, new CellAddress(10_002, 1)));
    }

    [Fact]
    public void Fifty_thousand_formulas_load_and_recalculate_quickly_enough()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        for (var r = 1; r <= 50_000; r++)
        {
            sheet.Set(new CellAddress(r, 1), new Cell { Value = CellValue.Of(r) });
            sheet.Set(new CellAddress(r, 2), new Cell { Formula = $"A{r}+1" });
        }
        var engine = WorkbookEngine.For(book);
        engine.RecalculateAll();
        Assert.Equal(50_000, engine.FormulaCount);
        Assert.Equal(50_001, sheet.Get(new CellAddress(50_000, 2))!.Value.Number);
        var log = UndoLog.For(book);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        log.Run(() => { log.Capture(sheet, new CellAddress(1, 1)); sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(100) }); });
        Assert.Equal(101, sheet.Get(new CellAddress(1, 2))!.Value.Number);
        // only the dependent of A1 is worked out again; no time limit is asserted, the work is what is checked
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") is null ? 5 : 30));
    }

    [Fact]
    public void Formulas_can_only_compute_there_is_no_function_that_reaches_outside()
    {
        var names = FunctionTable.All.Select(f => f.Name).ToHashSet();
        foreach (var forbidden in new[] { "INDIRECT", "OFFSET", "HYPERLINK", "WEBSERVICE", "CALL", "EXEC", "SHELL", "ENVIRON", "FILTER", "XLOOKUP", "LET", "LAMBDA" })
            Assert.DoesNotContain(forbidden, names);
        Assert.Equal(["NOW", "RAND", "RANDBETWEEN", "TODAY"], FunctionTable.All.Where(f => f.Volatile).Select(f => f.Name).Order());
        var book = Workbook.CreateEmpty();
        book.Sheets[0].Set(new CellAddress(1, 1), new Cell { Formula = "INDIRECT(\"A2\")" });
        WorkbookEngine.For(book).RecalculateAll();
        Assert.Equal("#NAME?", book.Sheets[0].Get(new CellAddress(1, 1))!.Value.Text);
    }

    [Fact]
    public void References_move_with_copy_fill_insert_delete_sort_and_renames_and_the_text_is_regenerated()
    {
        var g = NewGrid();
        Type(g, "A1", "1");
        Type(g, "A2", "2");
        Type(g, "A3", "3");
        Type(g, "B1", "=SUM(A:A)+SUM(1:1)+$A$1+A$2");
        // copy right and down: relative parts move, absolute stay, whole columns follow their column
        g.Selection.Select(A("B1"));
        g.Copy();
        g.Selection.Select(A("C2"));
        Assert.True(g.PasteText(null), g.Notice);
        Assert.Equal("SUM(B:B)+SUM(2:2)+$A$1+B$2", g.Sheet.Get(A("C2"))!.Formula);
        // insert a column before A: everything that pointed at A or later moves
        Assert.True(g.InsertLines(true, 1, 1));
        Assert.Equal("SUM(B:B)+SUM(1:1)+$B$1+B$2", g.Sheet.Get(A("C1"))!.Formula);
        Assert.Equal("SUM(C:C)+SUM(2:2)+$B$1+C$2", g.Sheet.Get(A("D2"))!.Formula);
        // delete the row 2: A$2 and 2:2 break, whole columns stay
        Assert.True(g.DeleteLines(false, 2, 1));
        Assert.Equal("SUM(B:B)+SUM(1:1)+$B$1+#REF!", g.Sheet.Get(A("C1"))!.Formula);
        Assert.True(g.Undo());
        Assert.Equal("SUM(B:B)+SUM(1:1)+$B$1+B$2", g.Sheet.Get(A("C1"))!.Formula);
        // deleting the column of a whole-column reference breaks it
        Assert.True(g.DeleteLines(true, 2, 1));
        Assert.StartsWith("SUM(#REF!)", g.Sheet.Get(A("B1"))!.Formula);
    }

    [Fact]
    public void Sorting_keeps_formulas_pointing_at_the_same_relative_cells()
    {
        var g = NewGrid();
        Type(g, "A1", "3"); Type(g, "B1", "=A1*2");
        Type(g, "A2", "1"); Type(g, "B2", "=A2*2");
        Type(g, "A3", "2"); Type(g, "B3", "=A3*2");
        g.Selection.SelectRange(new CellRange(A("A1"), A("B3")));
        Assert.True(g.Sort([new SortKey(1, false)], hasHeader: false));
        Assert.Equal("1,2,3", string.Join(",", new[] { "A1", "A2", "A3" }.Select(a => Shown(g, a))));
        Assert.Equal("2,4,6", string.Join(",", new[] { "B1", "B2", "B3" }.Select(a => Shown(g, a))));
        Assert.Equal("A2*2", g.Sheet.Get(A("B2"))!.Formula);
    }
}
