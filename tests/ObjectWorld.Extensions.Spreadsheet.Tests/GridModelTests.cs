using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class GridModelTests
{
    private static Sheet NewSheet() => Workbook.CreateEmpty().Sheets[0];

    [Fact]
    public void Default_sizes_make_the_whole_grid_cheap_to_measure()
    {
        var g = new GridGeometry(NewSheet());
        Assert.Equal(0, g.ColumnLeft(1));
        Assert.Equal(64 * 25, g.ColumnLeft(26));
        Assert.Equal(20.0 * SpreadsheetLimits.MaxRows, g.TotalHeight);
        Assert.Equal(1, g.RowAt(0));
        Assert.Equal(SpreadsheetLimits.MaxRows, g.RowAt(1e12));
        Assert.Equal(SpreadsheetLimits.MaxColumns, g.ColumnAt(1e12));
    }

    [Fact]
    public void Overrides_and_hidden_lines_move_everything_after_them()
    {
        var sheet = NewSheet();
        sheet.Columns[2] = new LineInfo { Size = 164 };
        sheet.Columns[3] = new LineInfo { Hidden = true };
        sheet.Rows[5] = new LineInfo { Size = 50 };
        var g = new GridGeometry(sheet);
        Assert.Equal(64, g.ColumnLeft(2));
        Assert.Equal(228, g.ColumnLeft(3));
        Assert.Equal(228, g.ColumnLeft(4)); // column 3 is hidden: zero wide
        Assert.Equal(80, g.RowTop(5));
        Assert.Equal(130, g.RowTop(6));
        Assert.Equal(2, g.ColumnAt(100));
        Assert.Equal(4, g.ColumnAt(228)); // skips the hidden column
        Assert.Equal(5, g.RowAt(100));
        Assert.Equal(6, g.RowAt(130));
        Assert.Equal(1, g.ColumnAt(10));
    }

    [Fact]
    public void ColumnAt_and_ColumnLeft_agree_everywhere()
    {
        var sheet = NewSheet();
        sheet.Columns[1] = new LineInfo { Size = 10 };
        sheet.Columns[7] = new LineInfo { Hidden = true };
        sheet.Columns[9] = new LineInfo { Size = 300 };
        var g = new GridGeometry(sheet);
        for (var c = 1; c <= 20; c++)
            if (g.ColumnWidth(c) > 0) Assert.Equal(c, g.ColumnAt(g.ColumnLeft(c) + 1));
    }

    [Theory]
    [InlineData("B7", "B7")]
    [InlineData("b7:d20", "B7:D20")]
    [InlineData("D20:B7", "B7:D20")]
    [InlineData("A:A", "A:A")]
    [InlineData("c:a", "A:C")]
    [InlineData("3:3", "3:3")]
    [InlineData("9:3", "3:9")]
    public void Name_box_text_is_read_and_written(string typed, string shown)
    {
        Assert.True(CellRange.TryParse(typed, out var r));
        Assert.Equal(shown, r.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("B")]
    [InlineData("A0")]
    [InlineData("XFE1")]
    [InlineData("1:1048577")]
    [InlineData("A1:B2:C3")]
    public void Bad_name_box_text_is_refused(string typed) => Assert.False(CellRange.TryParse(typed, out _));

    [Fact]
    public void Selection_extends_from_the_anchor_and_adds_ranges()
    {
        var s = new GridSelection();
        var changes = 0;
        s.Changed += () => changes++;
        s.Select(new CellAddress(2, 2));
        s.Extend(new CellAddress(5, 4));
        Assert.Equal("B2:D5", s.NameBoxText);
        Assert.Equal(new CellAddress(2, 2), s.Active);
        s.Extend(new CellAddress(1, 1)); // back over the anchor: still anchored at B2
        Assert.Equal("A1:B2", s.NameBoxText);
        s.AddRange(new CellAddress(10, 10));
        Assert.Equal(2, s.Ranges.Count);
        Assert.True(s.IsSelected(new CellAddress(1, 1)));
        Assert.True(s.IsSelected(new CellAddress(10, 10)));
        Assert.False(s.IsSelected(new CellAddress(5, 5)));
        Assert.Equal("J10", s.NameBoxText);
        Assert.Equal(4, changes);
        s.Select(new CellAddress(3, 3));
        Assert.Single(s.Ranges);
    }

    [Fact]
    public void Header_selection_covers_whole_columns_rows_and_everything()
    {
        var s = new GridSelection();
        s.SelectColumns(2, 4);
        Assert.Equal("B:D", s.NameBoxText);
        Assert.True(s.IsSelected(new CellAddress(1_000_000, 3)));
        Assert.False(s.IsSelected(new CellAddress(5, 5)));
        s.SelectRows(7, 7);
        Assert.Equal("7:7", s.NameBoxText);
        Assert.Equal(new CellAddress(7, 1), s.Active);
        s.SelectAll();
        Assert.True(s.IsSelected(new CellAddress(SpreadsheetLimits.MaxRows, SpreadsheetLimits.MaxColumns)));
        s.Select(new CellAddress(0, 99_999)); // clamped into the grid
        Assert.Equal(new CellAddress(1, SpreadsheetLimits.MaxColumns), s.Active);
    }
}
