using Avalonia;
using Avalonia.Input;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class CellInputTests
{
    [Theory]
    [InlineData("12", 12, null)]
    [InlineData("-3.5", -3.5, null)]
    [InlineData("1,234", 1234, "#,##0")]
    [InlineData("12%", 0.12, "0%")]
    [InlineData("$5.00", 5, "$#,##0.00")]
    [InlineData("-$5", -5, "$#,##0.00")]
    public void Numbers_are_understood_with_their_format(string typed, double number, string? format)
    {
        var p = CellInput.Parse(typed);
        Assert.Equal(CellValueKind.Number, p.Value.Kind);
        Assert.Equal(number, p.Value.Number, 10);
        Assert.Equal(format, p.NumFmt);
    }

    [Theory]
    [InlineData("1,23")]
    [InlineData("abc")]
    [InlineData("12abc")]
    [InlineData("NaN")]
    [InlineData("")]
    public void Other_things_are_text_or_empty(string typed)
    {
        var p = CellInput.Parse(typed);
        Assert.True(p.Value.Kind is CellValueKind.Text or CellValueKind.Empty);
    }

    [Fact]
    public void Dates_booleans_formulas_and_forced_text()
    {
        Assert.Equal(46085, CellInput.Parse("3/4/2026").Value.Number);
        Assert.Equal("m/d/yyyy", CellInput.Parse("2026-03-04").NumFmt);
        Assert.True(CellInput.Parse("true").Value.Flag);
        Assert.Equal("A1+1", CellInput.Parse("=A1+1").Formula);
        var forced = CellInput.Parse("'12");
        Assert.Equal(CellValueKind.Text, forced.Value.Kind);
        Assert.Equal("12", forced.Value.Text);
        Assert.Equal("'12", CellInput.EditText(new Cell { Value = CellValue.Of("12") }));
        Assert.Equal("'=x", CellInput.EditText(new Cell { Value = CellValue.Of("=x") }));
        Assert.Equal("=SUM(A1)", CellInput.EditText(new Cell { Formula = "SUM(A1)" }));
        Assert.Equal("0.1", CellInput.EditText(new Cell { Value = CellValue.Of(0.1) }));
    }
}

public class GridNavigatorTests
{
    private static Sheet WithCells(params string[] addresses)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        foreach (var a in addresses)
        {
            CellAddress.TryParse(a, out var address);
            sheet.Set(address, new Cell { Value = CellValue.Of(1) });
        }
        return sheet;
    }

    private static CellAddress A(string s)
    {
        Assert.True(CellAddress.TryParse(s, out var a));
        return a;
    }

    [Fact]
    public void Ctrl_arrow_runs_to_the_end_of_a_block_then_to_the_next_block_then_to_the_edge()
    {
        var sheet = WithCells("A1", "A2", "A3", "A6", "A7");
        Assert.Equal(A("A3"), GridNavigator.Jump(sheet, A("A1"), 1, 0));
        Assert.Equal(A("A6"), GridNavigator.Jump(sheet, A("A3"), 1, 0));
        Assert.Equal(A("A7"), GridNavigator.Jump(sheet, A("A6"), 1, 0));
        Assert.Equal(new CellAddress(SpreadsheetLimits.MaxRows, 1), GridNavigator.Jump(sheet, A("A7"), 1, 0));
        Assert.Equal(A("A7"), GridNavigator.Jump(sheet, new CellAddress(SpreadsheetLimits.MaxRows, 1), -1, 0));
        Assert.Equal(A("A1"), GridNavigator.Jump(sheet, A("A3"), -1, 0));
        Assert.Equal(A("XFD2"), GridNavigator.Jump(sheet, A("B2"), 0, 1));
        Assert.Equal(A("A1"), GridNavigator.Jump(sheet, A("A1"), -1, 0));
    }

    [Fact]
    public void Last_used_is_the_corner_of_the_data()
    {
        Assert.Equal(A("A1"), GridNavigator.LastUsed(WithCells()));
        Assert.Equal(A("C5"), GridNavigator.LastUsed(WithCells("A5", "C2")));
    }
}

public class GridEditingTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        fill?.Invoke(sheet);
        var grid = new SheetGridControl { Clock = () => new DateTime(2026, 3, 4, 6, 0, 0) };
        grid.Show(sheet);
        grid.Measure(new Size(646, 422));
        grid.Arrange(new Rect(0, 0, 646, 422));
        return grid;
    }

    private static CellAddress A(string s)
    {
        Assert.True(CellAddress.TryParse(s, out var a));
        return a;
    }

    private static void Keys(SheetGridControl g, params (Key Key, KeyModifiers Mods)[] keys)
    {
        foreach (var (k, m) in keys) g.HandleKey(k, m);
    }

    private const KeyModifiers None = KeyModifiers.None;
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Shift = KeyModifiers.Shift;

    [Fact]
    public void Arrows_move_and_shift_arrows_extend_and_ctrl_home_end_go_to_the_corners()
    {
        var g = NewGrid(s => s.Set(A("C4"), new Cell { Value = CellValue.Of(1) }));
        Keys(g, (Key.Down, None), (Key.Right, None));
        Assert.Equal(A("B2"), g.Selection.Active);
        Keys(g, (Key.Down, Shift), (Key.Right, Shift), (Key.Right, Shift));
        Assert.Equal("B2:D3", g.Selection.NameBoxText);
        Keys(g, (Key.Left, Shift));
        Assert.Equal("B2:C3", g.Selection.NameBoxText);
        Keys(g, (Key.End, Ctrl));
        Assert.Equal(A("C4"), g.Selection.Active);
        Keys(g, (Key.Home, Ctrl));
        Assert.Equal(A("A1"), g.Selection.Active);
        Keys(g, (Key.Up, None), (Key.Left, None));
        Assert.Equal(A("A1"), g.Selection.Active);
    }

    [Fact]
    public void End_then_arrow_and_ctrl_arrow_jump_and_home_goes_to_the_row_start()
    {
        var g = NewGrid(s => { s.Set(A("A1"), new Cell { Value = CellValue.Of(1) }); s.Set(A("A2"), new Cell { Value = CellValue.Of(1) }); });
        Keys(g, (Key.Down, Ctrl));
        Assert.Equal(A("A2"), g.Selection.Active);
        Keys(g, (Key.Home, Ctrl), (Key.End, None), (Key.Down, None));
        Assert.Equal(A("A2"), g.Selection.Active);
        Keys(g, (Key.Right, None), (Key.Right, None), (Key.Home, None));
        Assert.Equal(A("A2"), g.Selection.Active);
    }

    [Fact]
    public void Page_keys_move_by_a_screen_and_ctrl_a_selects_the_used_range_then_everything()
    {
        var g = NewGrid(s => s.Set(A("C4"), new Cell { Value = CellValue.Of(1) }));
        Keys(g, (Key.PageDown, None));
        Assert.True(g.Selection.Active.Row > 10);
        Keys(g, (Key.PageUp, None));
        Assert.Equal(1, g.Selection.Active.Row);
        Keys(g, (Key.PageDown, KeyModifiers.Alt));
        Assert.True(g.Selection.Active.Column > 5);
        Keys(g, (Key.A, Ctrl));
        Assert.Equal("A1:C4", g.Selection.NameBoxText);
        Keys(g, (Key.A, Ctrl));
        Assert.True(g.Selection.Last.IsWholeColumns && g.Selection.Last.IsWholeRows);
        g.Selection.Select(A("B3"));
        Keys(g, (Key.Space, Ctrl));
        Assert.Equal("B:B", g.Selection.NameBoxText);
        Assert.Equal(A("B3"), g.Selection.Active);
        Keys(g, (Key.Space, Shift));
        Assert.Equal("3:3", g.Selection.NameBoxText);
    }

    [Fact]
    public void Typing_replaces_the_cell_and_enter_commits_and_moves_down()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of("old") }));
        var changes = 0;
        g.CellsChanged += () => changes++;
        g.TypeText("4");
        g.TypeText("2");
        Assert.True(g.IsEditing);
        Assert.Equal("42", g.EditText);
        Keys(g, (Key.Enter, None));
        Assert.False(g.IsEditing);
        Assert.Equal(42, g.Sheet.Get(A("A1"))!.Value.Number);
        Assert.Equal(A("A2"), g.Selection.Active);
        Assert.Equal(1, changes);
        g.Selection.Select(A("A2"));
        g.TypeText("x");
        Keys(g, (Key.Enter, Shift));
        Assert.Equal(A("A1"), g.Selection.Active);
    }

    [Fact]
    public void F2_edits_in_place_with_the_caret_at_the_end_and_escape_cancels()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of("abc") }));
        Keys(g, (Key.F2, None));
        Assert.True(g.IsEditing);
        Assert.Equal("abc", g.EditText);
        Assert.Equal(3, g.EditCaret);
        Keys(g, (Key.Left, None), (Key.Back, None));
        g.TypeText("Z");
        Assert.Equal("aZc", g.EditText);
        Keys(g, (Key.Escape, None));
        Assert.False(g.IsEditing);
        Assert.Equal("abc", g.Sheet.Get(A("A1"))!.Value.Text);
    }

    [Fact]
    public void Tab_commits_right_and_enter_returns_to_where_the_row_started()
    {
        var g = NewGrid();
        g.Selection.Select(A("B2"));
        g.TypeText("1");
        Keys(g, (Key.Tab, None));
        g.TypeText("2");
        Keys(g, (Key.Tab, None));
        g.TypeText("3");
        Keys(g, (Key.Enter, None));
        Assert.Equal(A("B3"), g.Selection.Active);
        Assert.Equal(3, g.Sheet.Get(A("D2"))!.Value.Number);
        Keys(g, (Key.Tab, Shift));
        Assert.Equal(A("A3"), g.Selection.Active);
    }

    [Fact]
    public void Delete_clears_the_selection_but_keeps_the_format_and_backspace_starts_editing_empty()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(5), Style = s.Owner.InternStyle(new CellStyle { Bold = true }) }));
        Keys(g, (Key.Delete, None));
        var cell = g.Sheet.Get(A("A1"))!;
        Assert.True(cell.Value.IsEmpty);
        Assert.True(g.Sheet.Owner.Styles[cell.Style].Bold);
        g.Sheet.Set(A("A1"), new Cell { Value = CellValue.Of(1) });
        Keys(g, (Key.Back, None));
        Assert.True(g.IsEditing);
        Assert.Equal("", g.EditText);
    }

    [Fact]
    public void Alt_enter_adds_a_line_and_ctrl_enter_fills_the_selection()
    {
        var g = NewGrid();
        g.TypeText("a");
        Keys(g, (Key.Enter, KeyModifiers.Alt));
        g.TypeText("b");
        Assert.Equal("a\nb", g.EditText);
        Keys(g, (Key.Enter, None));
        Assert.Equal("a\nb", g.Sheet.Get(A("A1"))!.Value.Text);

        g.Selection.SelectRange(new CellRange(A("C1"), A("D2")), A("C1"));
        g.TypeText("7");
        Keys(g, (Key.Enter, Ctrl));
        foreach (var a in new[] { "C1", "D1", "C2", "D2" }) Assert.Equal(7, g.Sheet.Get(A(a))!.Value.Number);
    }

    [Fact]
    public void Typed_percent_dates_and_formulas_get_their_format_and_a_refusal_keeps_the_edit()
    {
        var g = NewGrid();
        g.TypeText("12%");
        Keys(g, (Key.Enter, None));
        Assert.Equal("0%", g.Sheet.Owner.Styles[g.Sheet.Get(A("A1"))!.Style].NumFmt);
        g.TypeText("=B1*2");
        Keys(g, (Key.Enter, None));
        Assert.Equal("B1*2", g.Sheet.Get(A("A2"))!.Formula);

        g.TypeText(new string('x', SpreadsheetLimits.MaxCellChars + 1));
        Keys(g, (Key.Enter, None));
        Assert.True(g.IsEditing);
        Assert.Contains("too long", g.EditError, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(A("A3"), g.Selection.Active);
    }

    [Fact]
    public void Ctrl_semicolon_enters_today_and_ctrl_b_toggles_bold_on_the_selection()
    {
        var g = NewGrid();
        Keys(g, (Key.OemSemicolon, Ctrl));
        Assert.Equal(46085, g.Sheet.Get(A("A1"))!.Value.Number);
        Keys(g, (Key.OemSemicolon, Ctrl | Shift));
        Assert.Equal(0.25, g.Sheet.Get(A("A1"))!.Value.Number, 6);
        g.Selection.SelectRange(new CellRange(A("A1"), A("B2")), A("A1"));
        Keys(g, (Key.B, Ctrl));
        Assert.True(g.Sheet.Owner.Styles[g.Sheet.Get(A("B2"))!.Style].Bold);
        Keys(g, (Key.B, Ctrl));
        Assert.Null(g.Sheet.Get(A("B2")));   // back to the default style, so nothing is stored
    }

    [Fact]
    public void Read_only_refuses_every_edit()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(1) }));
        g.ReadOnly = true;
        g.TypeText("x");
        Keys(g, (Key.F2, None), (Key.Delete, None), (Key.B, Ctrl));
        Assert.False(g.IsEditing);
        Assert.Equal(1, g.Sheet.Get(A("A1"))!.Value.Number);
    }

    [Fact]
    public void Clicking_another_cell_commits_the_edit()
    {
        var g = NewGrid();
        g.TypeText("hi");
        g.Press(new Point(SheetGridControl.RowHeaderWidth + 70, SheetGridControl.ColumnHeaderHeight + 25));
        Assert.False(g.IsEditing);
        Assert.Equal("hi", g.Sheet.Get(A("A1"))!.Value.Text);
        Assert.Equal(A("B2"), g.Selection.Active);
    }
}
