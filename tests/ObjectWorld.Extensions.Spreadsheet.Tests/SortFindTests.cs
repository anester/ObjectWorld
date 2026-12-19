using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class SortFindTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null)
    {
        var book = Workbook.CreateEmpty();
        fill?.Invoke(book.Sheets[0]);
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

    private static void Put(Sheet s, string a, object v)
    {
        s.Set(A(a), v switch
        {
            double d => new Cell { Value = CellValue.Of(d) },
            int i => new Cell { Value = CellValue.Of(i) },
            string t when t.StartsWith('=') => new Cell { Formula = t[1..] },
            string t => new Cell { Value = CellValue.Of(t) },
            bool b => new Cell { Value = CellValue.Of(b) },
            _ => throw new ArgumentException("kind"),
        });
    }

    private static string Col(SheetGridControl g, char column, int rows) =>
        string.Join(",", Enumerable.Range(1, rows).Select(r => g.Sheet.Get(A(column + r.ToString())) is { } c ? (c.Formula is { } f ? "=" + f : SheetGridControl.DisplayText(c.Value)) : "_"));

    [Fact]
    public void Sort_orders_numbers_then_text_then_booleans_and_leaves_empty_cells_last()
    {
        var g = NewGrid(s => { Put(s, "A1", "pear"); Put(s, "A2", 10); Put(s, "A3", "Apple"); Put(s, "A5", true); Put(s, "A6", 2); Put(s, "A7", "banana"); });
        g.Selection.SelectRange(new CellRange(A("A1"), A("A7")));
        Assert.True(g.Sort([new SortKey(1, false)], hasHeader: false));
        Assert.Equal("2,10,Apple,banana,pear,TRUE,_", Col(g, 'A', 7));
        Assert.True(g.Sort([new SortKey(1, true)], hasHeader: false));
        Assert.Equal("TRUE,pear,banana,Apple,10,2,_", Col(g, 'A', 7));
        Assert.True(g.Undo());
        Assert.Equal("2,10,Apple,banana,pear,TRUE,_", Col(g, 'A', 7));
    }

    [Fact]
    public void Sort_is_stable_keeps_rows_together_and_detects_a_header()
    {
        var g = NewGrid(s =>
        {
            Put(s, "A1", "Name"); Put(s, "B1", "Score");
            Put(s, "A2", "x"); Put(s, "B2", 3);
            Put(s, "A3", "y"); Put(s, "B3", 1);
            Put(s, "A4", "z"); Put(s, "B4", 3);
            Put(s, "A5", "w"); Put(s, "B5", 2);
        });
        g.Selection.Select(A("B3"));
        Assert.True(g.SortByActiveColumn(false));
        Assert.Equal("Name,y,w,x,z", Col(g, 'A', 5));
        Assert.Equal("Score,1,2,3,3", Col(g, 'B', 5));
        Assert.True(g.SortByActiveColumn(true));
        Assert.Equal("Name,x,z,w,y", Col(g, 'A', 5));
    }

    [Fact]
    public void Sort_by_several_columns_and_formulas_follow_their_row()
    {
        var g = NewGrid(s =>
        {
            Put(s, "A1", "b"); Put(s, "B1", 2); Put(s, "C1", "=B1*10");
            Put(s, "A2", "a"); Put(s, "B2", 9); Put(s, "C2", "=B2*10");
            Put(s, "A3", "b"); Put(s, "B3", 1); Put(s, "C3", "=B3*10");
        });
        g.Selection.SelectRange(new CellRange(A("A1"), A("C3")));
        Assert.True(g.Sort([new SortKey(1, false), new SortKey(2, false)], hasHeader: false));
        Assert.Equal("a,b,b", Col(g, 'A', 3));
        Assert.Equal("9,1,2", Col(g, 'B', 3));
        Assert.Equal("=B1*10,=B2*10,=B3*10", Col(g, 'C', 3));
    }

    [Fact]
    public void Sort_refuses_a_key_outside_the_range_and_a_single_empty_cell()
    {
        var g = NewGrid(s => { Put(s, "A1", 2); Put(s, "A2", 1); });
        g.Selection.SelectRange(new CellRange(A("A1"), A("A2")));
        Assert.False(g.Sort([new SortKey(3, false)], false));
        Assert.Contains("not in the range", g.Notice);
        g.Selection.Select(A("F9"));
        Assert.False(g.SortByActiveColumn(false));
        Assert.Equal(["B", "C desc"], SheetGridControl.ParseSortSpec("b, c desc")!.Select(k => CellAddress.ColumnName(k.Column) + (k.Descending ? " desc" : "")).Select(x => x == "B" ? "B" : x));
        Assert.Null(SheetGridControl.ParseSortSpec("1, x"));
        Assert.Null(SheetGridControl.ParseSortSpec("A sideways"));
    }

    [Fact]
    public void The_current_region_grows_over_neighbours_including_diagonals()
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        foreach (var a in new[] { "B2", "C3", "D4", "F9" }) Put(sheet, a, 1);
        Assert.Equal("B2:D4", SheetGridControl.CurrentRegion(sheet, A("C3")).ToString());
        Assert.Equal("F9", SheetGridControl.CurrentRegion(sheet, A("F9")).ToString());
    }

    [Fact]
    public void Find_all_and_next_wrap_round_and_respect_the_options()
    {
        var g = NewGrid(s => { Put(s, "A1", "Apple"); Put(s, "B2", "pineapple"); Put(s, "C3", "APPLE"); Put(s, "D4", "=\"apple\"&A1"); });
        var any = new FindOptions("apple");
        Assert.Equal(["A1", "B2", "C3"], g.FindAll(any).Select(f => f.Address.ToString()));
        Assert.Equal(["A1"], g.FindAll(any with { MatchCase = true, Text = "Apple" }).Select(f => f.Address.ToString()));
        Assert.Equal(["A1", "C3"], g.FindAll(any with { WholeCell = true }).Select(f => f.Address.ToString()));
        Assert.Equal(["A1", "B2", "C3", "D4"], g.FindAll(any with { InFormulas = true }).Select(f => f.Address.ToString()));
        g.Selection.Select(A("A1"));
        Assert.Equal(A("B2"), g.SelectNext(any)!.Value.Address);
        Assert.Equal(A("B2"), g.Selection.Active);
        g.SelectNext(any);
        Assert.Equal(A("C3"), g.Selection.Active);
        g.SelectNext(any);
        Assert.Equal(A("A1"), g.Selection.Active);
        g.SelectNext(any, backwards: true);
        Assert.Equal(A("C3"), g.Selection.Active);
        Assert.Null(g.FindNext(new FindOptions("nothing")));
        Assert.Empty(g.FindAll(new FindOptions("")));
    }

    [Fact]
    public void Find_in_the_workbook_lists_other_sheets_after_this_one()
    {
        var g = NewGrid(s => Put(s, "A1", "needle"));
        var other = g.Sheet.Owner.AddSheet("Other");
        Put(other, "C3", "a needle");
        var all = g.FindAll(new FindOptions("needle", WholeWorkbook: true));
        Assert.Equal(["Sheet1!A1", "Other!C3"], all.Select(f => f.Sheet.Name + "!" + f.Address));
        Assert.Single(g.FindAll(new FindOptions("needle")));
    }

    [Fact]
    public void Replace_one_and_all_are_undo_steps_and_typed_values_are_understood()
    {
        var g = NewGrid(s => { Put(s, "A1", "cat"); Put(s, "A2", "concat"); Put(s, "A3", "dog"); Put(s, "B1", "1"); Put(s, "C1", "=A1&\"cat\""); });
        var options = new FindOptions("cat");
        g.Selection.Select(A("A1"));
        Assert.True(g.ReplaceCurrent(options, "bird"));
        Assert.Equal("bird", g.Sheet.Get(A("A1"))!.Value.Text);
        Assert.Equal(A("A2"), g.Selection.Active);
        Assert.Equal(1, g.ReplaceAll(options, "owl"));
        Assert.Equal("conowl", g.Sheet.Get(A("A2"))!.Value.Text);
        Assert.True(g.Undo());
        Assert.Equal("concat", g.Sheet.Get(A("A2"))!.Value.Text);
        Assert.Equal(2, g.ReplaceAll(new FindOptions("cat", InFormulas: true), "dog"));
        Assert.Equal("condog", g.Sheet.Get(A("A2"))!.Value.Text);
        Assert.Equal("A1&\"dog\"", g.Sheet.Get(A("C1"))!.Formula);
        Assert.Equal(1, g.ReplaceAll(new FindOptions("1", WholeCell: true), "42"));
        Assert.Equal(CellValueKind.Number, g.Sheet.Get(A("B1"))!.Value.Kind);
        Assert.Equal(42, g.Sheet.Get(A("B1"))!.Value.Number);
        g.ReadOnly = true;
        Assert.Equal(0, g.ReplaceAll(options, "x"));
    }

    [Fact]
    public void Ctrl_f_and_ctrl_h_ask_for_the_find_panel()
    {
        var g = NewGrid();
        var asked = new List<bool>();
        g.FindRequested += asked.Add;
        Assert.True(g.HandleKey(Avalonia.Input.Key.F, Avalonia.Input.KeyModifiers.Control));
        Assert.True(g.HandleKey(Avalonia.Input.Key.H, Avalonia.Input.KeyModifiers.Control));
        Assert.Equal([false, true], asked);
    }
}
