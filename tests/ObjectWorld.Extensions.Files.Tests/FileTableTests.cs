using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Files.Tests;

/// <summary>Spec 7 §7: CSV, JSON and text as tables, and a File as a data source.</summary>
public sealed class FileTableTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private readonly FilesTestWorld _w = new();

    public void Dispose() => _w.Dispose();

    private static List<List<string>> Parse(string text, char delimiter = ',') => FileTables.ParseCsv(text, delimiter, 1000, out _);

    [Fact]
    public void Csv_HandlesQuotesEscapedQuotesAndNewlinesInsideQuotes()
    {
        var records = Parse("a,b,c\r\n\"x, y\",\"say \"\"hi\"\"\",\"two\nlines\"\n1,,\"\"\n");
        Assert.Equal(3, records.Count);
        Assert.Equal(["x, y", "say \"hi\"", "two\nlines"], records[1]);
        Assert.Equal(["1", "", ""], records[2]);
    }

    [Fact]
    public void Csv_LineEndings_BlankLines_AndNoFinalNewline()
    {
        Assert.Equal([["a"], ["b"], ["c"]], Parse("a\rb\r\n\nc"));
        Assert.Empty(Parse(""));
        Assert.Equal([[""]], Parse("\"\"")); // a quoted empty field is a record
    }

    [Theory]
    [InlineData("a,b;c\n", ',')]
    [InlineData("a;b;c,d\n", ';')]
    [InlineData("a\tb\tc\n", '\t')]
    [InlineData("\"a;b;c\",d\n", ',')] // delimiters inside quotes don't count
    [InlineData("abc\n", ',')]
    public void Delimiter_IsSniffedFromTheFirstLine(string text, char expected) =>
        Assert.Equal(expected, FileTables.ResolveDelimiter("auto", text));

    [Fact]
    public void Csv_InfersNumbersAndIsoDates_AndEmptyCellsAreNull()
    {
        var table = FileTables.Csv("id;total;when;note\n1;2.5;2026-12-01;x\n2;;2026-12-02T10:30:00Z;\n3;-1e3;2026-12-03;7\n", ';', hasHeader: true, At);
        Assert.Equal(["id", "total", "when", "note"], table.Columns.Select(c => c.Name));
        Assert.Equal([ValueKind.Double, ValueKind.Double, ValueKind.DateTime, ValueKind.String], table.Columns.Select(c => c.Kind));
        Assert.Equal(3, table.RowCount);
        Assert.Equal(2.5, table.GetValue(0, "total").AsDouble());
        Assert.Equal(WorldValue.Null, table.GetValue(1, "total"));
        Assert.Equal(-1000.0, table.GetValue(2, "total").AsDouble());
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 10, 30, 0, TimeSpan.Zero), table.GetValue(1, "when").AsDateTime());
        Assert.Equal("7", table.GetValue(2, "note").AsString()); // mixed column stays text
        Assert.Equal(WorldValue.Null, table.GetValue(1, "note"));
    }

    [Fact]
    public void Csv_WithoutHeader_NamesColumns_AndDuplicateHeadersAreMadeUnique()
    {
        var plain = FileTables.Csv("1,2\n3,4,5\n", ',', hasHeader: false, At);
        Assert.Equal(["column1", "column2", "column3"], plain.Columns.Select(c => c.Name));
        Assert.Equal(2, plain.RowCount);
        Assert.Equal(WorldValue.Null, plain.GetValue(0, "column3"));

        var dupes = FileTables.Csv("a,a,\n1,2,3\n", ',', hasHeader: true, At);
        Assert.Equal(["a", "a_2", "column3"], dupes.Columns.Select(c => c.Name));
    }

    [Fact]
    public void Csv_StopsAtTheRowCap_AndSaysSo()
    {
        var text = "n\n" + string.Join("\n", Enumerable.Range(1, 10));
        var table = FileTables.Csv(text, ',', hasHeader: true, At, maxRows: 4);
        Assert.Equal(4, table.RowCount);
        Assert.True(table.Truncated);
        Assert.False(FileTables.Csv(text, ',', hasHeader: true, At, maxRows: 10).Truncated);
    }

    [Fact]
    public void Json_ArrayOfObjects_BecomesRows_ObjectsAndScalarsOneRow()
    {
        var table = FileTables.Json("[{\"id\":1,\"name\":\"A\",\"tags\":[1,2]},{\"id\":2,\"name\":\"B\"}]", At);
        Assert.Equal(2, table.RowCount);
        Assert.Equal(1L, table.GetValue(0, "id").AsInt());
        Assert.Equal("[1,2]", table.GetValue(0, "tags").AsString());

        Assert.Equal(1, FileTables.Json("{\"total\": 5}", At).RowCount);
        Assert.Equal(1, FileTables.Json("42", At).RowCount);
        Assert.True(FileTables.Json("[{\"a\":1},{\"a\":2},{\"a\":3}]", At, maxRows: 2).Truncated);
    }

    [Fact]
    public void Text_IsOneLineColumn()
    {
        var table = FileTables.Text("one\r\ntwo\n", At);
        Assert.Equal(["line"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.True(FileTables.Text("a\nb\nc", At, maxRows: 2).Truncated);
    }

    [Theory]
    [InlineData("auto", "x.CSV", "csv")]
    [InlineData("auto", "x.tsv", "csv")]
    [InlineData("auto", "x.json", "json")]
    [InlineData("auto", "x.log", "text")]
    [InlineData("json", "x.csv", "json")]
    public void Format_AutoGoesByExtension(string format, string path, string expected) =>
        Assert.Equal(expected, FileTables.ResolveFormat(format, path));

    [Fact]
    public void File_IsADataSource()
    {
        var file = _w.NewFile(_w.WriteFile("orders.csv", "id,total\n1,10\n2,20\n"));
        var table = _w.Run(file.RunAsync());
        Assert.Equal(2, table.RowCount);
        Assert.Same(table, _w.World.GetRuntime<IDataSource>(file.Id).Current);
        Assert.StartsWith("2 rows (csv). ", file.GetProperty("status").AsString());

        var tsv = _w.NewFile(_w.WriteFile("t.tsv", "a\tb\n1\t2\n"), "Tsv");
        Assert.Equal(["a", "b"], _w.Run(tsv.RunAsync()).Columns.Select(c => c.Name));
    }

    [Fact]
    public void BadJson_ShowsInTheStatus()
    {
        var file = _w.NewFile(_w.WriteFile("bad.json", "{ not json"));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => _w.Run(file.RunAsync()));
        Assert.StartsWith("Could not read it as a table: ", file.GetProperty("status").AsString());
    }

    [Fact]
    public void UntrustedFile_PublishesNothing()
    {
        var file = _w.NewFile(_w.WriteFile("orders.csv", "id\n1\n"));
        _w.Trusted = false;
        Assert.Throws<InvalidOperationException>(() => _w.Run(file.RunAsync()));
        Assert.Null(file.Result);
        Assert.Equal(FilePaths.NotTrusted, file.GetProperty("status").AsString());
    }
}
