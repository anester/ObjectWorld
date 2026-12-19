using Avalonia;
using Avalonia.Input;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class FormulaReferencesTests
{
    [Theory]
    [InlineData("A1+B2", 1, 1, "B2+C3")]
    [InlineData("$A$1+B$2+$C3", 2, 3, "$A$1+E$2+$C5")]
    [InlineData("SUM(A1:A3)", 0, 1, "SUM(B1:B3)")]
    [InlineData("\"A1\"&A1", 1, 0, "\"A1\"&A2")]
    [InlineData("LOG10(A1)", 1, 0, "LOG10(A2)")]
    [InlineData("Sheet2!A1+'My sheet'!B2", 1, 0, "Sheet2!A2+'My sheet'!B3")]
    [InlineData("A1", -1, 0, "#REF!")]
    public void Relative_references_move_and_absolute_ones_stay(string formula, int rows, int columns, string expected) =>
        Assert.Equal(expected, FormulaReferences.Shift(formula, rows, columns));
}

public class SeriesFillTests
{
    private static string Join(IEnumerable<CellValue> values) =>
        string.Join(",", values.Select(v => v.Kind == CellValueKind.Number ? v.Number.ToString() : v.Text));

    [Fact]
    public void Numbers_continue_by_their_step()
    {
        Assert.Equal("3,4,5", Join(SeriesFill.Continue([CellValue.Of(1), CellValue.Of(2)], 3, true, true)));
        Assert.Equal("30,40", Join(SeriesFill.Continue([CellValue.Of(10), CellValue.Of(20)], 2, true, true)));
        Assert.Equal("6,7", Join(SeriesFill.Continue([CellValue.Of(5)], 2, true, true)));
        Assert.Equal("5,5", Join(SeriesFill.Continue([CellValue.Of(5)], 2, true, false)));
    }

    [Fact]
    public void Names_and_numbered_text_continue_and_wrap()
    {
        Assert.Equal("Tue,Wed", Join(SeriesFill.Continue([CellValue.Of("Mon")], 2, true, true)));
        Assert.Equal("Jan,Feb", Join(SeriesFill.Continue([CellValue.Of("Nov"), CellValue.Of("Dec")], 2, true, true)));
        Assert.Equal("Item 2,Item 3", Join(SeriesFill.Continue([CellValue.Of("Item 1")], 2, true, true)));
        Assert.Equal("a,b,a", Join(SeriesFill.Continue([CellValue.Of("a"), CellValue.Of("b")], 3, true, true)));
    }
}

public class ClipboardFillUndoTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        fill?.Invoke(sheet);
        var grid = new SheetGridControl();
        grid.Show(sheet);
        grid.Measure(new Size(646, 422));
        grid.Arrange(new Rect(0, 0, 646, 422));
        return grid;
    }

    private static void Num(Sheet s, string a, double n)
    {
        CellAddress.TryParse(a, out var address);
        s.Set(address, new Cell { Value = CellValue.Of(n) });
    }

    private static void Formula(Sheet s, string a, string f)
    {
        CellAddress.TryParse(a, out var address);
        s.Set(address, new Cell { Formula = f });
    }

    private static string Text(SheetGridControl g, string a)
    {
        CellAddress.TryParse(a, out var address);
        return g.Sheet.Get(address) is { } c ? (c.Formula is { } f ? "=" + f : SheetGridControl.DisplayText(c.Value)) : "";
    }

    private static void Select(SheetGridControl g, string range)
    {
        Assert.True(CellRange.TryParse(range, out var r));
        g.Selection.SelectRange(r);
    }

    [Fact]
    public void Copy_gives_tab_separated_text_and_paste_takes_it_from_anywhere()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Num(s, "B1", 2); s.Set(new CellAddress(2, 1), new Cell { Value = CellValue.Of("a\tb") }); });
        Select(g, "A1:B2");
        var text = g.Copy();
        Assert.Equal("1\t2\n\"a\tb\"\t", text!.Replace("\r\n", "\n"));

        var other = NewGrid();
        SheetGridControl.AppClip = null;
        Assert.True(other.PasteText("x\ty\r\n3\t4.5"));
        Assert.Equal("x", Text(other, "A1"));
        Assert.Equal("4.5", Text(other, "B2"));
        Assert.Equal(CellValueKind.Number, other.Sheet.Get(new CellAddress(2, 2))!.Value.Kind);
        Assert.True(other.Undo());
        Assert.Equal("", Text(other, "A1"));
        Assert.True(other.Redo());
        Assert.Equal("x", Text(other, "A1"));
    }

    [Fact]
    public void Paste_of_a_copy_brings_formulas_with_references_adjusted_and_formats()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Formula(s, "B1", "A1*$A$1"); });
        var bold = g.Sheet.Owner.InternStyle(new CellStyle { Bold = true });
        g.Sheet.Get(new CellAddress(1, 2))!.Style = bold;
        Select(g, "A1:B1");
        g.Copy();
        g.Selection.Select(new CellAddress(3, 1));
        Assert.True(g.PasteText(null));
        Assert.Equal("=A3*$A$1", Text(g, "B3"));
        Assert.Equal(bold, g.Sheet.Get(new CellAddress(3, 2))!.Style);
        Assert.Equal("=A1*$A$1", Text(g, "B1"));
    }

    [Fact]
    public void Cut_moves_and_references_to_the_moved_cells_follow()
    {
        var g = NewGrid(s => { Num(s, "A1", 5); Formula(s, "C1", "A1+1"); });
        Select(g, "A1");
        g.Copy(cut: true);
        g.Selection.Select(new CellAddress(4, 4));
        Assert.True(g.PasteText(null));
        Assert.Equal("", Text(g, "A1"));
        Assert.Equal("5", Text(g, "D4"));
        Assert.Equal("=D4+1", Text(g, "C1"));
        Assert.Null(SheetGridControl.AppClip);
        Assert.True(g.Undo());
        Assert.Equal("5", Text(g, "A1"));
        Assert.Equal("=A1+1", Text(g, "C1"));
        Assert.Equal("", Text(g, "D4"));
    }

    [Fact]
    public void Paste_special_values_formats_and_transpose()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Num(s, "B1", 2); Num(s, "C1", 3); Formula(s, "D1", "A1+1"); });
        Select(g, "A1:C1");
        g.Copy();
        g.Selection.Select(new CellAddress(5, 1));
        Assert.True(g.PasteText(null, PasteMode.All, transpose: true));
        Assert.Equal("1", Text(g, "A5"));
        Assert.Equal("2", Text(g, "A6"));
        Assert.Equal("3", Text(g, "A7"));
        Select(g, "D1");
        g.Copy();
        g.Selection.Select(new CellAddress(1, 6));
        Assert.True(g.PasteText(null, PasteMode.Formulas));
        Assert.Equal("=C1+1", Text(g, "F1"));
    }

    [Fact]
    public void A_paste_that_does_not_fit_changes_nothing_and_says_why()
    {
        var g = NewGrid();
        g.Selection.Select(new CellAddress(SpreadsheetLimits.MaxRows, 1));
        Assert.False(g.PasteText("a\nb"));
        Assert.Contains("doesn't fit", g.Notice);
        Assert.Equal(0, g.Sheet.CellCount);
        Assert.False(g.Undo());
    }

    [Fact]
    public void Paste_over_too_many_cells_rolls_the_whole_paste_back()
    {
        var g = NewGrid(s =>
        {
            for (var i = 1; i <= SpreadsheetLimits.MaxCellsPerSheet - 2; i++) s.Set(new CellAddress(i, 2), new Cell { Value = CellValue.Of(i) });
        });
        g.Selection.Select(new CellAddress(1, 1));
        Assert.False(g.PasteText("1\n2\n3\n4\n5"));
        Assert.Contains("Too many", g.Notice);
        Assert.Equal(SpreadsheetLimits.MaxCellsPerSheet - 2, g.Sheet.CellCount);
        Assert.False(g.Log.CanUndo);
    }

    [Fact]
    public void Fill_down_and_right_copy_and_adjust_formulas()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Formula(s, "B1", "A1*2"); });
        Select(g, "A1:B4");
        Assert.True(g.FillDown());
        Assert.Equal("1", Text(g, "A4"));
        Assert.Equal("=A4*2", Text(g, "B4"));
        Select(g, "A6:C6");
        Num(g.Sheet, "A6", 7);
        Assert.True(g.FillRight());
        Assert.Equal("7", Text(g, "C6"));
        g.Selection.Select(new CellAddress(2, 5));
        Num(g.Sheet, "E1", 4);
        Assert.True(g.FillDown());
        Assert.Equal("4", Text(g, "E2"));
    }

    [Fact]
    public void Fill_handle_continues_a_series_and_ctrl_toggles()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Num(s, "A2", 2); });
        Select(g, "A1:A2");
        Assert.True(g.FillTo(new CellAddress(5, 1)));
        Assert.Equal("5", Text(g, "A5"));
        Assert.Equal("A1:A5", g.Selection.Last.ToString());
        Select(g, "A1:A2");
        Assert.True(g.FillTo(new CellAddress(6, 1), toggle: true));
        Assert.Equal("1", Text(g, "A5"));
        Assert.Equal("2", Text(g, "A6"));

        var h = NewGrid(s => Num(s, "C3", 5));
        Select(h, "C3");
        Assert.True(h.FillTo(new CellAddress(3, 1)));
        Assert.Equal("5", Text(h, "A3"));
        Select(h, "C3:C3");
        Assert.True(h.FillTo(new CellAddress(5, 3), toggle: true));
        Assert.Equal("7", Text(h, "C5"));
    }

    [Fact]
    public void Dragging_the_handle_fills_on_release()
    {
        var g = NewGrid(s => { s.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of("Item 1") }); });
        Select(g, "A1");
        var handle = g.FillHandleRect!.Value;
        Assert.Equal(GridHit.FillHandle, g.HitTest(handle.Center, out _));
        g.Press(handle.Center);
        g.Drag(new Point(SheetGridControl.RowHeaderWidth + 20, SheetGridControl.ColumnHeaderHeight + 3 * 20 + 5));
        Assert.Equal(new CellAddress(4, 1), g.FillPreview);
        g.Release();
        Assert.Equal("Item 4", Text(g, "A4"));
        Assert.Null(g.FillPreview);
    }

    [Fact]
    public void Double_clicking_the_handle_fills_down_beside_the_neighbours_data()
    {
        var g = NewGrid(s => { Num(s, "A1", 1); Num(s, "A2", 2); Num(s, "A3", 3); Num(s, "B1", 10); });
        Select(g, "B1");
        Assert.True(g.AutoFillDown());
        Assert.Equal("10", Text(g, "B3"));
        Assert.Equal("", Text(g, "B4"));
    }

    [Fact]
    public void Undo_and_redo_are_one_step_per_action_and_keep_at_least_100()
    {
        var g = NewGrid();
        for (var i = 1; i <= 120; i++)
        {
            g.Selection.Select(new CellAddress(i, 1));
            g.SetEditText(i.ToString());
            Assert.True(g.Commit());
        }
        Assert.Equal(120, g.Log.UndoCount);
        Assert.True(g.Undo());
        Assert.Equal("", Text(g, "A120"));
        Assert.Equal("119", Text(g, "A119"));
        Assert.True(g.Redo());
        Assert.Equal("120", Text(g, "A120"));
        g.Selection.SelectRange(new CellRange(new CellAddress(1, 1), new CellAddress(10, 1)));
        g.ClearContents();
        Assert.Equal("", Text(g, "A5"));
        Assert.True(g.Undo());
        Assert.Equal("5", Text(g, "A5"));
        Assert.False(g.Redo() && g.Redo());
    }

    [Fact]
    public void A_new_action_clears_redo_and_read_only_sheets_refuse_undo()
    {
        var g = NewGrid();
        g.SetEditText("1");
        g.Commit();
        g.Undo();
        Assert.True(g.Log.CanRedo);
        g.SetEditText("2");
        g.Commit();
        Assert.False(g.Log.CanRedo);
        g.ReadOnly = true;
        Assert.False(g.Undo());
        Assert.False(g.PasteText("x"));
    }

    [Fact]
    public void Keys_undo_redo_fill_and_escape_the_ants()
    {
        var g = NewGrid(s => Num(s, "A1", 3));
        Select(g, "A1:A3");
        Assert.True(g.HandleKey(Key.D, KeyModifiers.Control));
        Assert.Equal("3", Text(g, "A3"));
        Assert.True(g.HandleKey(Key.Z, KeyModifiers.Control));
        Assert.Equal("", Text(g, "A3"));
        Assert.True(g.HandleKey(Key.Y, KeyModifiers.Control));
        Assert.Equal("3", Text(g, "A3"));
        g.Copy();
        Assert.NotNull(g.CopyOutline);
        g.HandleKey(Key.Escape, KeyModifiers.None);
        Assert.Null(g.CopyOutline);
    }
}
