using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class SheetsTests
{
    private static SheetGridControl NewGrid(Action<Workbook>? fill = null)
    {
        var book = Workbook.CreateEmpty();
        fill?.Invoke(book);
        var grid = new SheetGridControl();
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
    public void Add_names_the_sheet_and_undo_removes_it()
    {
        var g = NewGrid();
        var raised = 0;
        g.SheetsChanged += () => raised++;
        var sheet = g.AddSheet();
        Assert.Equal("Sheet2", sheet!.Name);
        Assert.Equal(2, g.Sheet.Owner.Sheets.Count);
        Assert.True(raised > 0);
        Assert.True(g.Undo());
        Assert.Single(g.Sheet.Owner.Sheets);
        Assert.True(g.Redo());
        Assert.Same(sheet, g.Sheet.Owner.Sheets[1]);
        var inserted = g.AddSheet("First", 0);
        Assert.Equal("First", g.Sheet.Owner.Sheets[0].Name);
        Assert.Equal("Sheet4", g.NewSheetName());
    }

    [Fact]
    public void Names_must_be_valid_and_unique_and_the_limit_of_32_sheets_holds()
    {
        var g = NewGrid();
        Assert.Null(g.AddSheet("sheet1"));
        Assert.Contains("already a sheet", g.Notice);
        Assert.Null(g.AddSheet("a/b"));
        Assert.Null(g.AddSheet(new string('x', 32)));
        for (var i = 2; i <= 32; i++) Assert.NotNull(g.AddSheet());
        Assert.Null(g.AddSheet());
        Assert.Contains("Too many sheets", g.Notice);
    }

    [Fact]
    public void Renaming_a_sheet_rewrites_formulas_and_names_and_undo_puts_them_back()
    {
        var g = NewGrid(b =>
        {
            var data = b.AddSheet("Data");
            b.Sheets[0].Set(A("A1"), new Cell { Formula = "SUM(Data!A1:A3)+Sheet1!B1+B1" });
            b.Names["Tax"] = "Data!$B$1";
        });
        var data = g.Sheet.Owner.Sheets[1];
        Assert.True(g.RenameSheet(data, "My data"));
        Assert.Equal("SUM('My data'!A1:A3)+Sheet1!B1+B1", g.Sheet.Get(A("A1"))!.Formula);
        Assert.Equal("'My data'!$B$1", g.Sheet.Owner.Names["Tax"]);
        Assert.True(g.Undo());
        Assert.Equal("Data", data.Name);
        Assert.Equal("SUM(Data!A1:A3)+Sheet1!B1+B1", g.Sheet.Get(A("A1"))!.Formula);
        Assert.Equal("Data!$B$1", g.Sheet.Owner.Names["Tax"]);
        Assert.False(g.RenameSheet(data, "sheet1"));
    }

    [Fact]
    public void Deleting_asks_first_unless_empty_and_references_become_ref_errors()
    {
        var g = NewGrid(b =>
        {
            var data = b.AddSheet("Data");
            data.Set(A("A1"), new Cell { Value = CellValue.Of(1) });
            b.Sheets[0].Set(A("A1"), new Cell { Formula = "Data!A1+1" });
        });
        var data = g.Sheet.Owner.Sheets[1];
        Assert.False(g.DeleteSheet(data));
        Assert.Contains("1 filled cells", g.Notice);
        Assert.Equal(2, g.Sheet.Owner.Sheets.Count);
        Assert.True(g.DeleteSheet(data, confirmed: true));
        Assert.Single(g.Sheet.Owner.Sheets);
        Assert.Equal("#REF!+1", g.Sheet.Get(A("A1"))!.Formula);
        Assert.True(g.Undo());
        Assert.Same(data, g.Sheet.Owner.Sheets[1]);
        Assert.Equal("Data!A1+1", g.Sheet.Get(A("A1"))!.Formula);
        Assert.Equal(1, data.CellCount);
        var empty = g.AddSheet("Empty")!;
        Assert.True(g.DeleteSheet(empty));
        Assert.True(g.DeleteSheet(g.Sheet.Owner.Sheets[1], true));
        Assert.False(g.DeleteSheet(g.Sheet.Owner.Sheets[0], true));
    }

    [Fact]
    public void The_last_sheet_cannot_be_deleted_or_hidden()
    {
        var g = NewGrid();
        Assert.False(g.DeleteSheet(g.Sheet));
        Assert.Contains("at least one sheet", g.Notice);
        Assert.False(g.SetSheetHidden(g.Sheet, true));
        var second = g.AddSheet()!;
        Assert.True(g.SetSheetHidden(g.Sheet, true));
        Assert.False(g.SetSheetHidden(second, true));
        Assert.True(g.Undo());
        Assert.False(g.Sheet.Hidden);
    }

    [Fact]
    public void Move_and_tab_colour_are_undoable()
    {
        var g = NewGrid();
        var b = g.AddSheet("B")!;
        var c = g.AddSheet("C")!;
        Assert.True(g.MoveSheet(c, 0));
        Assert.Equal(["C", "Sheet1", "B"], g.Sheet.Owner.Sheets.Select(s => s.Name));
        Assert.True(g.Undo());
        Assert.Equal(["Sheet1", "B", "C"], g.Sheet.Owner.Sheets.Select(s => s.Name));
        Assert.True(g.SetTabColor(b, "#FF0000"));
        Assert.Equal("#FF0000", b.TabColor);
        Assert.True(g.Undo());
        Assert.Null(b.TabColor);
        Assert.False(g.MoveSheet(b, 1));
    }

    [Fact]
    public void Ctrl_page_keys_ask_for_the_next_and_previous_sheet()
    {
        var g = NewGrid();
        var asked = new List<int>();
        g.SheetSwitchRequested += asked.Add;
        Assert.True(g.HandleKey(Avalonia.Input.Key.PageDown, Avalonia.Input.KeyModifiers.Control));
        Assert.True(g.HandleKey(Avalonia.Input.Key.PageUp, Avalonia.Input.KeyModifiers.Control));
        Assert.Equal([1, -1], asked);
    }

    [Fact]
    public void Quoting_follows_the_name()
    {
        Assert.Equal("Data", FormulaReferences.QuoteSheet("Data"));
        Assert.Equal("'My data'", FormulaReferences.QuoteSheet("My data"));
        Assert.Equal("'It''s'", FormulaReferences.QuoteSheet("It's"));
    }
}
