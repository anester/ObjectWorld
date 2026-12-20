using System.Text;
using Avalonia;
using ObjectWorld.Core.Documents;
using ObjectWorld.Extensions.Spreadsheet;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

/// <summary>Spec 40.5: the import options, putting CSV on the grid, and cells to and from table documents.</summary>
public class CsvImportTests
{
    private static SheetGridControl NewGrid(Workbook? book = null)
    {
        book ??= Workbook.CreateEmpty();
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

    [Fact]
    public void Decode_UsesTheBomOrTheChosenEncoding()
    {
        Assert.Equal("é;1", CsvImport.Decode([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("é;1")], "windows-1252"));
        Assert.Equal("é;1", CsvImport.Decode(Encoding.UTF8.GetBytes("é;1"), "utf-8"));
        Assert.Equal("é;1", CsvImport.Decode([0xE9, (byte)';', (byte)'1'], "iso-8859-1"));
        Assert.Equal("é€", CsvImport.Decode([0xE9, 0x80], "windows-1252"));
        Assert.Equal("ab", CsvImport.Decode(Encoding.Unicode.GetBytes("ab"), "utf-16"));
        Assert.Equal("ab", CsvImport.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("ab")], "utf-8"));
    }

    [Theory]
    [InlineData("a,b,c\n1,2,3\n", ',')]
    [InlineData("a;b;c\r\n1,5;2;3\r\n", ';')]
    [InlineData("a\tb\tc\n1\t2\t3\n", '\t')]
    [InlineData("a|b\n1|2\n", '|')]
    [InlineData("just one column\nand another\n", ',')]
    public void DetectSeparator_PicksTheEvenSplit(string text, char expected) => Assert.Equal(expected, CsvImport.DetectSeparator(text));

    [Fact]
    public void ParseColumns_TakesNumbersAndLetters() =>
        Assert.Equal([1, 3, 4], CsvImport.ParseColumns("1, C ; d, x?, 0").Order());

    [Fact]
    public void Preview_IsTheFirst50Rows_WithTheChosenSeparatorAndQuote()
    {
        var text = string.Join("\n", Enumerable.Range(1, 80).Select(i => $"'a;b';{i}"));
        var rows = CsvImport.Preview(text, new CsvImportSettings { Separator = ';', Quote = '\'' });
        Assert.Equal(CsvImport.PreviewRows, rows.Count);
        Assert.Equal(["a;b", "1"], rows[0]);
    }

    [Fact]
    public void Import_PutsTypedValues_KeepsTextColumns_NeverMakesFormulas_AndIsOneUndoStep()
    {
        var grid = NewGrid();
        grid.Selection.Select(A("B2"));
        var text = "Name;Code;Qty;When;Ok\nTea;007;2,5;2026-01-31;TRUE\nMilk;=1+1;3;;false\n";
        var rows = grid.ImportCsvText(text, new CsvImportSettings { Separator = ';', TextColumns = new HashSet<int> { 2 } });
        Assert.Equal(3, rows);
        var s = grid.Sheet;
        Assert.Equal("Name", s.Get(A("B2"))!.Value.Text);
        Assert.True(grid.Sheet.Owner.Styles[s.Get(A("B2"))!.Style].Bold);
        Assert.Equal("007", s.Get(A("C3"))!.Value.Text);
        Assert.Equal("=1+1", s.Get(A("C4"))!.Value.Text);
        Assert.Null(s.Get(A("C4"))!.Formula);
        Assert.Equal(CellValueKind.Text, s.Get(A("D3"))!.Value.Kind); // "2,5" with a comma stays text
        Assert.Equal(3, s.Get(A("D4"))!.Value.Number);
        Assert.Equal(CellValueKind.Number, s.Get(A("E3"))!.Value.Kind);
        Assert.Equal("yyyy-mm-dd", s.Owner.Styles[s.Get(A("E3"))!.Style].NumFmt);
        Assert.Equal(CellValueKind.Boolean, s.Get(A("F3"))!.Value.Kind);
        Assert.Equal("B2:F4", grid.Selection.Last.ToString());

        grid.Undo();
        Assert.Equal(0, s.CellCount);
    }

    [Fact]
    public void Import_ThatDoesNotFit_ChangesNothingAndSaysWhy()
    {
        var grid = NewGrid();
        grid.Selection.Select(A("XFC1"));
        Assert.Equal(0, grid.ImportCsvText("a,b,c\n", new CsvImportSettings()));
        Assert.Contains("columns past the last column", grid.Notice);
        Assert.Equal(0, grid.Sheet.CellCount);
        Assert.Equal(0, grid.ImportCsvText("", new CsvImportSettings()));
    }

    [Fact]
    public void RangeToTable_TypesTheColumns_AndBackAgain()
    {
        var book = Workbook.CreateEmpty();
        var sheet = book.Sheets[0];
        void Put(string a, CellValue v) => sheet.Set(A(a), new Cell { Value = v });
        Put("A1", CellValue.Of("Item")); Put("B1", CellValue.Of("Cost")); Put("C1", CellValue.Of("Paid"));
        Put("A2", CellValue.Of("Tea")); Put("B2", CellValue.Of(2.5)); Put("C2", CellValue.Of(true));
        Put("A3", CellValue.Of("Milk")); Put("B3", CellValue.Of(3)); Put("C3", CellValue.Of(false));
        Assert.True(CellRange.TryParse("A1:C3", out var area));
        Assert.True(SheetDataRuntime.LooksLikeHeader(sheet, area));

        var table = SheetTables.FromRange(sheet, area, header: true, out var problem);
        Assert.Null(problem);
        Assert.Equal("Item:text\nCost:number\nPaid:bool", table!.Value.Columns);
        var parsed = DocumentTable.Parse(table.Value.Columns, table.Value.Content, out var error);
        Assert.Null(error);
        Assert.Equal("Tea|2.5|true", string.Join("|", parsed.Rows[0]));
        Assert.Null(parsed.Validate());

        var grid = NewGrid();
        grid.Selection.Select(A("E1"));
        Assert.Equal(3, grid.PutInputs(SheetTables.ToCells(parsed), boldHeader: true));
        Assert.Equal("Item", grid.Sheet.Get(A("E1"))!.Value.Text);
        Assert.Equal(2.5, grid.Sheet.Get(A("F2"))!.Value.Number);
        Assert.True(grid.Sheet.Get(A("G2"))!.Value.Flag);
        Assert.False(grid.Sheet.Get(A("G3"))!.Value.Flag);
    }

    [Fact]
    public void RangeToTable_RefusesAnEmptyRange()
    {
        var book = Workbook.CreateEmpty();
        Assert.True(CellRange.TryParse("A1:B2", out var area));
        Assert.Null(SheetTables.FromRange(book.Sheets[0], area, true, out var problem));
        Assert.Contains("nothing", problem);
    }
}
