using System.IO.Compression;
using System.Text;
using ObjectWorld.Extensions.Spreadsheet;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class XlsxTests
{
    private static CellAddress A(string a) { Assert.True(CellAddress.TryParse(a, out var x)); return x; }

    private static byte[] Zip(Dictionary<string, string> parts)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, text) in parts)
                using (var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false))) w.Write(text);
        return ms.ToArray();
    }

    private static Dictionary<string, string> Minimal(string sheet, string extra = "", string workbookPr = "") => new()
    {
        ["[Content_Types].xml"] = "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>",
        ["xl/workbook.xml"] = $"<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">{workbookPr}<sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
        ["xl/_rels/workbook.xml.rels"] = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
        ["xl/worksheets/sheet1.xml"] = $"<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>{sheet}</sheetData>{extra}</worksheet>",
    };

    [Fact]
    public void A_workbook_survives_a_round_trip()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        var bold = new CellStyle { Bold = true, Fill = "#FFEE00", NumFmt = "0.00" };
        sheet.Set(A("A1"), new Cell { Value = CellValue.Of("Total"), Style = book.InternStyle(bold) });
        sheet.Set(A("B1"), new Cell { Value = CellValue.Of(1234.5), Style = book.InternStyle(bold) });
        sheet.Set(A("B2"), new Cell { Value = CellValue.Of(2) });
        sheet.Set(A("B3"), new Cell { Formula = "SUM(B1:B2)" });
        sheet.Set(A("C1"), new Cell { Value = CellValue.Of(true) });
        sheet.Set(A("C2"), new Cell { Value = CellValue.Of("=1+2") });
        sheet.Set(A("C3"), new Cell { Value = CellValue.Error("#N/A") });
        sheet.Columns[2] = new LineInfo { Size = 140 };
        sheet.Rows[3] = new LineInfo { Hidden = true };
        sheet.FrozenRows = 1;
        sheet.TabColor = "#336699";
        book.AddSheet("Two").Hidden = true;
        book.Names["Rate"] = "S!$B$2".Replace("S", sheet.Name);
        WorkbookEngine.For(book).RecalculateAll();

        var back = Xlsx.Read(Xlsx.Write(book), out var report);
        Assert.Empty(report.Skipped);
        Assert.Equal(["Sheet1", "Two"], back.Sheets.Select(s => s.Name));
        Assert.True(back.Sheets[1].Hidden);
        var s1 = back.Sheets[0];
        Assert.Equal("Total", s1.Get(A("A1"))!.Value.Text);
        Assert.Equal(1234.5, s1.Get(A("B1"))!.Value.Number);
        Assert.True(back.Styles[s1.Get(A("B1"))!.Style].Bold);
        Assert.Equal("#FFEE00", back.Styles[s1.Get(A("B1"))!.Style].Fill);
        Assert.Equal("0.00", back.Styles[s1.Get(A("B1"))!.Style].NumFmt);
        Assert.Equal("SUM(B1:B2)", s1.Get(A("B3"))!.Formula);
        Assert.Equal(1236.5, s1.Get(A("B3"))!.Value.Number);
        Assert.True(s1.Get(A("C1"))!.Value.Flag);
        Assert.Equal("=1+2", s1.Get(A("C2"))!.Value.Text);
        Assert.Null(s1.Get(A("C2"))!.Formula);
        Assert.Equal("#N/A", s1.Get(A("C3"))!.Value.Text);
        Assert.Equal(140, s1.Columns[2].Size);
        Assert.True(s1.Rows[3].Hidden);
        Assert.Equal(1, s1.FrozenRows);
        Assert.Equal("#336699", s1.TabColor);
        Assert.Equal(book.Names["Rate"], back.Names["Rate"]);
    }

    [Fact]
    public void Unsupported_formulas_keep_their_value_and_text_and_are_written_back()
    {
        var file = Zip(Minimal("<row r=\"1\"><c r=\"A1\"><f>XLOOKUP(1,B1:B2,C1:C2)</f><v>42</v></c><c r=\"A2\"><f>[1]Other!A1</f><v>7</v></c><c r=\"A3\"><f>SUM(1,2)</f><v>3</v></c></row>"));
        var book = Xlsx.Read(file, out var report);
        var s = book.Sheets[0];
        Assert.Null(s.Get(A("A1"))!.Formula);
        Assert.Equal(42, s.Get(A("A1"))!.Value.Number);
        Assert.Equal(2, report.KeptAsValues.Count);
        Assert.Equal(1, report.Formulas);
        var again = Xlsx.Read(Xlsx.Write(book), out _);
        Assert.Equal("XLOOKUP(1,B1:B2,C1:C2)", again.Sheets[0].Get(A("A1"))!.Extra!["x"]!.GetValue<string>());
        Assert.Equal(42, again.Sheets[0].Get(A("A1"))!.Value.Number);
    }

    [Fact]
    public void Shared_strings_inline_strings_and_the_1904_system_are_read()
    {
        var parts = Minimal("<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"inlineStr\"><is><t>inline</t></is></c><c r=\"C1\"><v>1</v></c></row>", workbookPr: "<workbookPr date1904=\"1\"/>");
        parts["xl/sharedStrings.xml"] = "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><r><t>Rich </t></r><r><t>text</t></r></si></sst>";
        var s = Xlsx.Read(Zip(parts), out _).Sheets[0];
        Assert.Equal("Rich text", s.Get(A("A1"))!.Value.Text);
        Assert.Equal("inline", s.Get(A("B1"))!.Value.Text);
        Assert.Equal(1463, s.Get(A("C1"))!.Value.Number);
    }

    [Fact]
    public void Shared_formulas_are_expanded()
    {
        var file = Zip(Minimal("<row r=\"1\"><c r=\"B1\"><f t=\"shared\" ref=\"B1:B3\" si=\"0\">A1*2</f><v>2</v></c></row><row r=\"2\"><c r=\"B2\"><f t=\"shared\" si=\"0\"/><v>4</v></c></row>"));
        var s = Xlsx.Read(file, out _).Sheets[0];
        Assert.Equal("A2*2", s.Get(A("B2"))!.Formula);
    }

    [Fact]
    public void Unsupported_parts_are_skipped_and_reported()
    {
        var file = Zip(Minimal("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>", "<mergeCells><mergeCell ref=\"A1:B1\"/></mergeCells>"));
        Xlsx.Read(file, out var report);
        Assert.Contains("merged cells", report.Skipped);
        Assert.Contains("Skipped", report.ToString());
    }

    [Fact]
    public void Bad_files_are_refused_with_a_reason()
    {
        Assert.Contains("not a valid zip", Assert.Throws<XlsxException>(() => Xlsx.Read(Encoding.UTF8.GetBytes("hello"), out _)).Message);
        var truncated = Xlsx.Write(Workbook.CreateEmpty());
        Assert.Throws<XlsxException>(() => Xlsx.Read(truncated[..(truncated.Length / 2)], out _));
        Assert.Contains("workbook.xml", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(new() { ["a.txt"] = "x" }), out _)).Message);
        var macro = Minimal("");
        macro["xl/vbaProject.bin"] = "x";
        Assert.Contains("macros", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(macro), out _)).Message);
        var xlsm = Minimal("");
        xlsm["[Content_Types].xml"] = "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.ms-excel.sheet.macroEnabled.main+xml\"/></Types>";
        Assert.Contains("macro-enabled", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(xlsm), out _)).Message);
        Assert.Contains("past the grid", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(Minimal("<row r=\"2000000\"/>")), out _)).Message);
        Assert.Contains("sheet1.xml", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(Minimal("<row r=\"1\"><c r=\"A1\"")), out _)).Message);
    }

    [Fact]
    public void Entries_with_unsafe_names_are_ignored_and_a_bomb_is_refused()
    {
        var parts = Minimal("<row r=\"1\"><c r=\"A1\"><v>1</v></c></row>");
        parts["../evil.xml"] = "<x/>";
        Xlsx.Read(Zip(parts), out var report);
        Assert.Contains("parts with unsafe names", report.Skipped);

        var bomb = Minimal("");
        bomb["xl/worksheets/sheet1.xml"] = "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>" + new string(' ', 20 * 1024 * 1024) + "</sheetData></worksheet>";
        Assert.Contains("compressed more than", Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(bomb), out _)).Message);
    }

    [Fact]
    public void A_DTD_with_an_external_entity_is_never_read()
    {
        var secret = Path.Combine(Path.GetTempPath(), "objectworld-tests", "xlsx-" + Guid.NewGuid().ToString("N") + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(secret)!);
        File.WriteAllText(secret, "SECRET-TEXT");
        try
        {
            var parts = Minimal("");
            parts["xl/worksheets/sheet1.xml"] = $"<!DOCTYPE d [<!ENTITY e SYSTEM \"{new Uri(secret).AbsoluteUri}\">]><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData><row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>&e;</t></is></c></row></sheetData></worksheet>";
            var ex = Assert.Throws<XlsxException>(() => Xlsx.Read(Zip(parts), out _));
            Assert.DoesNotContain("SECRET-TEXT", ex.Message);
        }
        finally { File.Delete(secret); }
    }

    [Fact]
    public void A_big_sheet_writes_and_reads_back_equal()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        for (var r = 1; r <= 500; r++)
            for (var c = 1; c <= 400; c++) sheet.Set(new CellAddress(r, c), new Cell { Value = (r + c) % 3 == 0 ? CellValue.Of("t" + r) : CellValue.Of(r * 1000 + c) });
        var back = Xlsx.Read(Xlsx.Write(book), out _);
        Assert.Equal(sheet.CellCount, back.Sheets[0].CellCount);
        Assert.Equal(sheet.Get(A("D250"))!.Value, back.Sheets[0].Get(A("D250"))!.Value);
    }

    [Fact]
    public void Written_parts_are_well_formed_and_linked()
    {
        using var zip = new ZipArchive(new MemoryStream(Xlsx.Write(Workbook.CreateEmpty())));
        var names = zip.Entries.Select(e => e.FullName).ToHashSet();
        foreach (var required in new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/sharedStrings.xml", "xl/worksheets/sheet1.xml", "docProps/app.xml" })
            Assert.Contains(required, names);
        foreach (var entry in zip.Entries)
        {
            using var s = entry.Open();
            new System.Xml.XmlDocument().Load(s);
        }
    }
}
