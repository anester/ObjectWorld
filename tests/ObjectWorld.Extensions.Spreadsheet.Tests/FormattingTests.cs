using Avalonia;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class FormattingTests
{
    private static SheetGridControl NewGrid(Action<Sheet>? fill = null)
    {
        var sheet = Workbook.CreateEmpty().Sheets[0];
        fill?.Invoke(sheet);
        var grid = new SheetGridControl { MeasureText = t => t.Length * 7 };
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

    private static CellStyle StyleOf(SheetGridControl g, string a) => g.Sheet.Owner.Styles[g.Sheet.Get(A(a))?.Style ?? 0];

    private static void Select(SheetGridControl g, string range)
    {
        Assert.True(CellRange.TryParse(range, out var r));
        g.Selection.SelectRange(r);
    }

    [Fact]
    public void Formats_apply_to_every_selected_cell_as_one_undo_step_and_share_styles()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(1234.5) }));
        Select(g, "A1:B2");
        Assert.True(g.SetFill("#FFF2CC"));
        Assert.True(g.SetNumberFormat("#,##0.00"));
        Assert.Equal("#FFF2CC", StyleOf(g, "B2").Fill);
        Assert.Equal("#,##0.00", StyleOf(g, "A1").NumFmt);
        Assert.Equal("1,234.50", g.CellText(g.Sheet.Get(A("A1"))!));
        Assert.Equal(g.Sheet.Get(A("A1"))!.Style, g.Sheet.Get(A("B2"))!.Style);
        Assert.True(g.Undo());
        Assert.Null(StyleOf(g, "A1").NumFmt);
        Assert.Equal("#FFF2CC", StyleOf(g, "A1").Fill);
        Assert.True(g.Undo());
        Assert.Null(StyleOf(g, "A1").Fill);
        Assert.Null(g.Sheet.Get(A("B2")));
    }

    [Fact]
    public void Font_alignment_wrap_and_borders_are_stored_in_the_style()
    {
        var g = NewGrid(s => s.Set(A("B2"), new Cell { Value = CellValue.Of("hello") }));
        Select(g, "B2:C3");
        g.ToggleStyle('B');
        g.ToggleStyle('S');
        g.SetFontSize(14);
        g.SetFontColor("#D93025");
        g.SetAlign("center");
        g.SetVAlign("top");
        g.SetIndent(2);
        var s = StyleOf(g, "B2");
        Assert.True(s.Bold);
        Assert.True(s.Strike);
        Assert.Equal(14, s.Size);
        Assert.Equal("center", s.Align);
        Assert.Equal("top", s.VAlign);
        Assert.Equal(2, s.Indent);
        Assert.True(g.SetBorders("outline", "thick"));
        Assert.Equal("thick", StyleOf(g, "B2").GetBorder("top"));
        Assert.Equal("thick", StyleOf(g, "B2").GetBorder("left"));
        Assert.Null(StyleOf(g, "B2").GetBorder("right"));
        Assert.Equal("thick", StyleOf(g, "C3").GetBorder("right"));
        Assert.Equal("thick", StyleOf(g, "C3").GetBorder("bottom"));
        Assert.True(g.SetBorders("none"));
        Assert.Null(StyleOf(g, "C3").GetBorder("bottom"));
        Assert.True(g.ClearFormats());
        Assert.False(StyleOf(g, "B2").Bold);
        Assert.Equal("hello", g.Sheet.Get(A("B2"))!.Value.Text);
    }

    [Fact]
    public void A_format_on_a_whole_column_applies_to_cells_typed_there_later()
    {
        var g = NewGrid(s => s.Set(A("B2"), new Cell { Value = CellValue.Of(3) }));
        g.Selection.SelectColumns(2, 2);
        Assert.True(g.SetNumberFormat("0.00"));
        Assert.Equal("0.00", StyleOf(g, "B2").NumFmt);
        Assert.Equal(1, g.Sheet.CellCount);
        g.Selection.Select(A("B9"));
        g.SetEditText("5");
        Assert.True(g.Commit());
        Assert.Equal("5.00", g.CellText(g.Sheet.Get(A("B9"))!));
        g.Selection.SelectColumns(2, 2);
        Assert.False(g.SetBorders("outline"));
        Assert.Contains("not whole rows", g.Notice);
    }

    [Fact]
    public void Typing_in_a_percent_or_date_cell_edits_the_shown_form()
    {
        var g = NewGrid();
        g.Selection.Select(A("A1"));
        g.SetEditText("12%");
        g.Commit();
        Assert.Equal("12%", g.CellText(g.Sheet.Get(A("A1"))!));
        g.BeginEdit();
        Assert.Equal("12%", g.EditText);
        g.CancelEdit();
        g.Selection.Select(A("A2"));
        g.SetEditText("3/4/2026");
        g.Commit();
        Assert.Equal("3/4/2026", g.CellText(g.Sheet.Get(A("A2"))!));
        g.Selection.Select(A("A2"));
        g.BeginEdit();
        Assert.Equal("3/4/2026", g.EditText);
    }

    [Fact]
    public void Wrap_makes_rows_grow_to_fit_and_unwrapping_gives_the_height_back()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(new string('x', 40)) }));
        Select(g, "A1");
        Assert.True(g.SetWrap(true));
        Assert.True(g.Geometry.RowHeight(1) > SpreadsheetLimits.DefaultRowHeight);
        Assert.True(g.SetWrap(false));
        Assert.Equal(SpreadsheetLimits.DefaultRowHeight, g.Geometry.RowHeight(1));
    }

    [Fact]
    public void The_format_painter_copies_a_cells_format_to_the_next_selection()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(1) }));
        Select(g, "A1");
        g.SetFill("#1A73E8");
        g.SetNumberFormat("0.0%");
        g.BeginFormatPainter();
        Assert.True(g.FormatPainterActive);
        Select(g, "C3:C4");
        Assert.True(g.PaintFormat());
        Assert.False(g.FormatPainterActive);
        Assert.Equal("#1A73E8", StyleOf(g, "C4").Fill);
        Assert.Equal("0.0%", StyleOf(g, "C3").NumFmt);
    }

    [Fact]
    public void Copy_gives_the_formatted_text_and_the_style_travels_with_a_paste()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(0.256) }));
        Select(g, "A1");
        g.SetNumberFormat("0%");
        Assert.Equal("26%", g.Copy());
        g.Selection.Select(A("C1"));
        Assert.True(g.PasteText(null));
        Assert.Equal("0%", StyleOf(g, "C1").NumFmt);
        Assert.Equal(0.256, g.Sheet.Get(A("C1"))!.Value.Number, 10);
    }

    [Fact]
    public void Read_only_sheets_refuse_formatting()
    {
        var g = NewGrid();
        g.ReadOnly = true;
        Assert.False(g.SetFill("#000000"));
    }

    [Fact]
    public void The_styles_survive_saving_and_reading()
    {
        var g = NewGrid(s => s.Set(A("A1"), new Cell { Value = CellValue.Of(2) }));
        Select(g, "A1");
        g.SetBorders("bottom", "thick");
        g.SetFill("#FFF2CC");
        var text = WorkbookSerializer.Write(g.Sheet.Owner);
        var back = WorkbookSerializer.Read(text);
        var style = back.Styles[back.Sheets[0].Get(A("A1"))!.Style];
        Assert.Equal("thick", style.GetBorder("bottom"));
        Assert.Equal("#FFF2CC", style.Fill);
    }
}
