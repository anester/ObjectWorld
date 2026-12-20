using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

/// <summary>Spec 40.10: borders in xlsx, adding sheets, one-sheet export and the safe write.</summary>
public class XlsxFileTests
{
    private static CellAddress A(string a) { Assert.True(CellAddress.TryParse(a, out var x)); return x; }

    [Fact]
    public void Borders_survive_an_xlsx_round_trip()
    {
        var book = Workbook.CreateEmpty();
        var style = new CellStyle();
        style.SetBorder("top", "thick");
        style.SetBorder("left", "thin");
        book.Sheets[0].Set(A("B2"), new Cell { Value = CellValue.Of(1), Style = book.InternStyle(style) });
        book.Sheets[0].Set(A("C2"), new Cell { Value = CellValue.Of(2) });

        var back = Xlsx.Read(Xlsx.Write(book), out _);
        var cell = back.Sheets[0].Get(A("B2"))!;
        var read = back.Styles[cell.Style];
        Assert.Equal("thick", read.GetBorder("top"));
        Assert.Equal("thin", read.GetBorder("left"));
        Assert.Null(read.GetBorder("bottom"));
        Assert.Null(back.Styles[back.Sheets[0].Get(A("C2"))!.Style].GetBorder("top"));
    }

    [Fact]
    public void Added_sheets_get_a_free_name_and_keep_their_styles()
    {
        var target = Workbook.CreateEmpty();
        target.Sheets[0].Set(A("A1"), new Cell { Value = CellValue.Of("mine") });
        var source = Workbook.CreateEmpty();
        source.Sheets[0].Set(A("A1"), new Cell { Value = CellValue.Of("theirs"), Style = source.InternStyle(new CellStyle { Bold = true }) });
        source.Names["Rate"] = "Sheet1!$A$1";

        var names = XlsxFiles.AddSheets(target, source);

        Assert.Equal(["Sheet1 (2)"], names);
        Assert.Equal(2, target.Sheets.Count);
        Assert.Equal("mine", target.Sheets[0].Get(A("A1"))!.Value.Text);
        var added = target.Sheets[1].Get(A("A1"))!;
        Assert.Equal("theirs", added.Value.Text);
        Assert.True(target.Styles[added.Style].Bold);
        Assert.True(target.Names.ContainsKey("Rate"));
    }

    [Fact]
    public void Exporting_one_sheet_writes_only_that_sheet()
    {
        var book = Workbook.CreateEmpty();
        book.Sheets[0].Set(A("A1"), new Cell { Value = CellValue.Of(1) });
        var other = book.AddSheet("Other");
        other.Set(A("A1"), new Cell { Value = CellValue.Of("x"), Style = book.InternStyle(new CellStyle { Italic = true }) });

        var back = Xlsx.Read(XlsxFiles.Export(book, other), out _);

        var only = Assert.Single(back.Sheets);
        Assert.Equal("Other", only.Name);
        Assert.True(back.Styles[only.Get(A("A1"))!.Style].Italic);
    }

    [Fact]
    public void The_safe_write_replaces_the_file_and_leaves_no_temporary_one()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ow-xlsx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "out.xlsx");
            File.WriteAllText(path, "old");
            XlsxFiles.WriteAtomically(path, [1, 2, 3]);
            Assert.Equal([1, 2, 3], File.ReadAllBytes(path));
            Assert.Equal([path], Directory.GetFiles(folder));

            // A target that can't be written (a directory) fails and leaves nothing behind.
            var blocked = Path.Combine(folder, "dir.xlsx");
            Directory.CreateDirectory(blocked);
            Assert.ThrowsAny<Exception>(() => XlsxFiles.WriteAtomically(blocked, [9]));
            Assert.DoesNotContain(Directory.GetFiles(folder), f => f.EndsWith(".tmp"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_report_text_says_what_came_across_and_what_did_not()
    {
        var book = Workbook.CreateEmpty();
        book.Sheets[0].Set(A("A1"), new Cell { Value = CellValue.Of(1) });
        book.Sheets[0].Set(A("A2"), new Cell { Formula = "A1+1" });
        Xlsx.Read(Xlsx.Write(book), out var report);
        report.KeptAsValues.Add("B2: XLOOKUP");
        report.Skipped.Add("charts and drawings");
        var text = XlsxFiles.Describe("data.xlsx", report, "added 'Sheet1'");
        Assert.Contains("data.xlsx: added 'Sheet1'.", text);
        Assert.Contains("1 sheets, 2 cells, 1 formulas.", text);
        Assert.Contains("B2: XLOOKUP", text);
        Assert.Contains("charts and drawings", text);
    }

    [Fact]
    public void A_quarter_million_cells_round_trip()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        for (var r = 1; r <= 5000; r++)
            for (var c = 1; c <= 50; c++)
                sheet.Set(new CellAddress(r, c), new Cell { Value = c % 2 == 0 ? CellValue.Of(r * c) : CellValue.Of("t" + (r % 100)) });
        var bytes = Xlsx.Write(book);
        var back = Xlsx.Read(bytes, out var report);
        Assert.Equal(250_000, back.Sheets[0].CellCount);
        Assert.Equal(250_000, report.Cells);
    }
}
