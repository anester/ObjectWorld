using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class CsvTests
{
    [Fact]
    public void Quotes_commas_and_line_breaks_in_cells_round_trip()
    {
        List<List<string>> rows = [["name", "note"], ["a,b", "say \"hi\""], ["line1\nline2", " padded "], ["", "x"]];
        var text = CsvFormat.Join(rows, bom: true);
        Assert.StartsWith("﻿", text);
        var back = CsvFormat.Split(text);
        Assert.Equal(rows.Count, back.Count);
        for (var r = 0; r < rows.Count; r++) Assert.Equal(rows[r], back[r]);
    }

    [Fact]
    public void Line_endings_do_not_matter_and_a_last_line_without_one_is_kept()
    {
        Assert.Equal(3, CsvFormat.Split("a,b\r\nc,d\ne,f").Count);
        Assert.Equal(["x", "y"], CsvFormat.Split("x\ty", CsvOptions.Tab)[0]);
    }

    [Fact]
    public void Values_follow_the_options_not_the_region()
    {
        Assert.Equal(1234.5, CsvFormat.Value("1234.5"));
        Assert.Equal("1234,5", CsvFormat.Value("1234,5"));
        Assert.Equal("007", CsvFormat.Value("007"));
        Assert.Equal(true, CsvFormat.Value("true"));
        Assert.Equal(new DateTime(2026, 3, 4), CsvFormat.Value("2026-03-04"));
        Assert.Equal("12", CsvFormat.Value("12", parse: false));
        Assert.Null(CsvFormat.Value(""));
    }

    [Fact]
    public void An_unclosed_quote_keeps_what_was_read()
    {
        var rows = CsvFormat.Split("a,\"b\nc");
        Assert.Equal("b\nc", rows[0][1]);
    }
}
