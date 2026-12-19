using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class WorkbookTests
{
    private static Workbook Sample()
    {
        var wb = Workbook.CreateEmpty();
        var bold = wb.InternStyle(new CellStyle { Bold = true });
        var money = wb.InternStyle(new CellStyle { NumFmt = "0.00", Fill = "#FFF2CC" });
        var sheet = wb.Sheets[0];
        sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of("Item"), Style = bold });
        sheet.Set(new CellAddress(1, 2), new Cell { Value = CellValue.Of(12.5), Style = money });
        sheet.Set(new CellAddress(2, 2), new Cell { Formula = "SUM(B3:B9)", Value = CellValue.Of(40), Style = money });
        sheet.Set(new CellAddress(1, 3), new Cell { Value = CellValue.Of(true) });
        sheet.Set(new CellAddress(1, 5), new Cell { Value = CellValue.Error("#DIV/0!") });
        sheet.FrozenRows = 1;
        sheet.Columns[1] = new LineInfo { Size = 120 };
        sheet.Columns[3] = new LineInfo { Hidden = true };
        sheet.Rows[1] = new LineInfo { Size = 28 };
        sheet.TabColor = "#3B7DD8";
        wb.Names["Tax"] = "Sheet1!$B$1";
        wb.AddSheet("Second");
        return wb;
    }

    [Fact]
    public void RoundTrip_KeepsEverything_AndTextIsStable()
    {
        var text = WorkbookSerializer.Write(Sample());
        var read = WorkbookSerializer.Read(text);
        Assert.Equal(text, WorkbookSerializer.Write(read));
        var sheet = read.Sheets[0];
        Assert.Equal(["Sheet1", "Second"], read.Sheets.Select(s => s.Name));
        Assert.Equal("SUM(B3:B9)", sheet.Get(new CellAddress(2, 2))!.Formula);
        Assert.Equal(40, sheet.Get(new CellAddress(2, 2))!.Value.Number);
        Assert.True(sheet.Get(new CellAddress(1, 3))!.Value.Flag);
        Assert.Equal(CellValueKind.Error, sheet.Get(new CellAddress(1, 5))!.Value.Kind);
        Assert.Equal(1, sheet.FrozenRows);
        Assert.True(sheet.Columns[3].Hidden);
        Assert.Equal(28, sheet.Rows[1].Size);
        Assert.Equal("Sheet1!$B$1", read.Names["Tax"]);
        Assert.True(read.Styles[sheet.Get(new CellAddress(1, 1))!.Style].Bold);
    }

    [Fact]
    public void Write_IsInRowThenColumnOrder_NoMatterHowCellsWereAdded()
    {
        var a = Workbook.CreateEmpty();
        var b = Workbook.CreateEmpty();
        var cells = new[] { new CellAddress(3, 1), new CellAddress(1, 2), new CellAddress(1, 1), new CellAddress(2, 5) };
        foreach (var c in cells) a.Sheets[0].Set(c, new Cell { Value = CellValue.Of(c.Row) });
        foreach (var c in cells.Reverse()) b.Sheets[0].Set(c, new Cell { Value = CellValue.Of(c.Row) });
        var text = WorkbookSerializer.Write(a);
        Assert.Equal(text, WorkbookSerializer.Write(b));
        Assert.True(text.IndexOf("\"A1\"", StringComparison.Ordinal) < text.IndexOf("\"B1\"", StringComparison.Ordinal));
        Assert.True(text.IndexOf("\"B1\"", StringComparison.Ordinal) < text.IndexOf("\"E2\"", StringComparison.Ordinal));
        Assert.True(text.IndexOf("\"E2\"", StringComparison.Ordinal) < text.IndexOf("\"A3\"", StringComparison.Ordinal));
    }

    [Fact]
    public void EqualStyles_AreStoredOnce()
    {
        var wb = Workbook.CreateEmpty();
        var first = wb.InternStyle(new CellStyle { Bold = true });
        var again = wb.InternStyle(new CellStyle { Bold = true });
        Assert.Equal(first, again);
        Assert.Equal(2, wb.Styles.Count);
        Assert.Equal(0, wb.InternStyle(new CellStyle()));
    }

    [Fact]
    public void Empty_IsANewWorkbook() => Assert.Equal("Sheet1", Assert.Single(WorkbookSerializer.Read("").Sheets).Name);

    [Fact]
    public void UnknownKeys_AreKeptAndWrittenBack()
    {
        const string text = """{"format":"objectworld-workbook","version":1,"styles":[{"borders":{"top":"thin"}}],"sheets":[{"name":"S","cells":{"A1":{"v":1,"note":"hi","s":0}},"zoom":150}],"future":[1,2]}""";
        var written = WorkbookSerializer.Write(WorkbookSerializer.Read(text));
        Assert.Contains("\"borders\":{\"top\":\"thin\"}", written);
        Assert.Contains("\"note\":\"hi\"", written);
        Assert.Contains("\"zoom\":150", written);
        Assert.Contains("\"future\":[1,2]", written);
    }

    [Fact]
    public void NewerVersion_IsRefusedAsNewer()
    {
        var e = Assert.Throws<WorkbookFormatException>(() => WorkbookSerializer.Read("""{"format":"objectworld-workbook","version":2,"sheets":[]}"""));
        Assert.True(e.IsNewer);
        Assert.Contains("version 2", e.Message);
    }

    [Theory]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"A1048577":{"v":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"XFE1":{"v":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"1A":{"v":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"a1":{"v":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S"},{"name":"s"}]}""", "already a sheet")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"a/b"}]}""", "can't contain")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"A1":{"v":1,"s":3}}}]}""", "does not exist")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cols":{"XFE":{"w":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","rows":{"0":{"h":1}}}]}""", "inside the grid")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"A1":{"v":[1]}}}]}""", "number, text")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[{"name":"S","cells":{"A1":{"v":1,"e":true}}}]}""", "error text")]
    [InlineData("""{"format":"objectworld-workbook","version":1,"sheets":[]}""", "no sheets")]
    [InlineData("""{"format":"other","version":1}""", "isn't a workbook")]
    [InlineData("not json", "valid JSON")]
    public void BadWorkbooks_FailWithTheReason(string text, string reason)
    {
        var e = Assert.Throws<WorkbookFormatException>(() => WorkbookSerializer.Read(text));
        Assert.Contains(reason, e.Message);
        Assert.False(e.IsNewer);
    }

    [Fact]
    public void Limits_RefuseAndChangeNothing()
    {
        var wb = Workbook.CreateEmpty();
        var sheet = wb.Sheets[0];
        var tooLong = new Cell { Value = CellValue.Of(new string('x', SpreadsheetLimits.MaxCellChars + 1)) };
        var e = Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(1, 1), tooLong));
        Assert.Contains("over the limit", e.Message);
        Assert.Equal(0, sheet.CellCount);
        Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(1, 1), new Cell { Formula = new string('1', SpreadsheetLimits.MaxFormulaChars + 1) }));
        Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(SpreadsheetLimits.MaxRows + 1, 1), new Cell { Value = CellValue.Of(1) }));
        Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(double.NaN) }));
        Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(1), Style = 5 }));
    }

    [Fact]
    public void CellCountLimit_IsPerSheetAndPerWorkbook()
    {
        var wb = Workbook.CreateEmpty();
        var sheet = wb.Sheets[0];
        for (var i = 0; i < SpreadsheetLimits.MaxCellsPerSheet; i++)
            sheet.Set(new CellAddress(i % 1000 + 1, i / 1000 + 1), new Cell { Value = CellValue.Of(i) });
        var e = Assert.Throws<WorkbookException>(() => sheet.Set(new CellAddress(1, 5000), new Cell { Value = CellValue.Of(1) }));
        Assert.Contains("filled cells on this sheet", e.Message);
        // Replacing an existing cell is not a new one.
        sheet.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(-1) });
        var other = wb.AddSheet("B");
        other.Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(1) });
        Assert.Equal(SpreadsheetLimits.MaxCellsPerSheet + 1, wb.CellCount);
    }

    [Fact]
    public void SheetLimits_Count_AndNames()
    {
        var wb = Workbook.CreateEmpty();
        for (var i = 2; i <= SpreadsheetLimits.MaxSheets; i++) wb.AddSheet("S" + i);
        Assert.Contains("sheets", Assert.Throws<WorkbookException>(() => wb.AddSheet("one more")).Message);
        Assert.Throws<WorkbookException>(() => wb.RenameSheet(wb.Sheets[0], "s2"));
        wb.RenameSheet(wb.Sheets[1], "S2"); // its own name, other case
        Assert.NotNull(Workbook.SheetNameProblem(new string('a', 32)));
        Assert.Null(Workbook.SheetNameProblem(new string('a', 31)));
        var single = Workbook.CreateEmpty();
        Assert.Throws<WorkbookException>(() => single.RemoveSheet(single.Sheets[0]));
    }

    [Fact]
    public void WorkbookText_PastTheLimit_IsRefused()
    {
        var text = new string(' ', SpreadsheetLimits.MaxWorkbookChars + 1);
        Assert.Contains("over the limit", Assert.Throws<WorkbookFormatException>(() => WorkbookSerializer.Read(text + "x")).Message);
    }

    [Theory]
    [InlineData("A1", 1, 1)]
    [InlineData("$B$7", 7, 2)]
    [InlineData("xfd1048576", 1048576, 16384)]
    [InlineData("AA10", 10, 27)]
    public void Addresses_Parse(string text, int row, int column)
    {
        Assert.True(CellAddress.TryParse(text, out var a));
        Assert.Equal(new CellAddress(row, column), a);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A0")]
    [InlineData("XFE1")]
    [InlineData("A1048577")]
    [InlineData("1A")]
    [InlineData("A-1")]
    public void Addresses_Reject(string text) => Assert.False(CellAddress.TryParse(text, out _));

    [Fact]
    public void ColumnNames_RoundTrip()
    {
        for (var c = 1; c <= SpreadsheetLimits.MaxColumns; c++) Assert.Equal(c, CellAddress.ParseColumn(CellAddress.ColumnName(c)));
        Assert.Equal("XFD", CellAddress.ColumnName(16384));
        Assert.Equal("AZ", CellAddress.ColumnName(52));
    }

    [Fact]
    public void LastCell_SurvivesSaveAndReload()
    {
        var wb = Workbook.CreateEmpty();
        wb.Sheets[0].Set(new CellAddress(SpreadsheetLimits.MaxRows, SpreadsheetLimits.MaxColumns), new Cell { Value = CellValue.Of("end") });
        var read = WorkbookSerializer.Read(WorkbookSerializer.Write(wb));
        Assert.Equal("end", read.Sheets[0].Get(new CellAddress(1048576, 16384))!.Value.Text);
        Assert.Equal(new CellAddress(1048576, 16384), read.Sheets[0].UsedRange());
    }

    [Fact]
    public void Text_WithNonAsciiAndQuotes_RoundTrips()
    {
        var wb = Workbook.CreateEmpty();
        const string text = "Zoë \"quoted\" <b> \\ \n line2 — 日本";
        wb.Sheets[0].Set(new CellAddress(1, 1), new Cell { Value = CellValue.Of(text) });
        Assert.Equal(text, WorkbookSerializer.Read(WorkbookSerializer.Write(wb)).Sheets[0].Get(new CellAddress(1, 1))!.Value.Text);
    }
}
