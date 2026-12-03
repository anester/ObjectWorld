using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.DataGrid.Tests;

public class GridModelTests
{
    private static DataResult Orders(bool truncated = false)
    {
        var builder = new DataResultBuilder([new("id", ValueKind.Null), new("customer", ValueKind.Null), new("total", ValueKind.Null)], maxRows: truncated ? 3 : 100);
        builder.AddRow(WorldValue.Of(1L), WorldValue.Of("Cleo"), WorldValue.Of(30.5));
        builder.AddRow(WorldValue.Of(2L), WorldValue.Of("ada"), WorldValue.Null);
        builder.AddRow(WorldValue.Of(3L), WorldValue.Of("Bob"), WorldValue.Of(12.0));
        builder.AddRow(WorldValue.Of(4L), WorldValue.Of("Dee"), WorldValue.Of(99.0));
        return builder.Build(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
    }

    private static IEnumerable<string> Column(GridModel model, int column) =>
        Enumerable.Range(0, model.RowOrder.Count).Select(r => model.CellText(r, column));

    [Fact]
    public void ShowsAllColumns_InSourceOrder_ByDefault()
    {
        var model = new GridModel(Orders(), "", "", false);

        Assert.Equal(["id", "customer", "total"], model.ColumnNames);
        Assert.Equal(["Cleo", "ada", "Bob", "Dee"], Column(model, 1));
    }

    [Fact]
    public void ColumnsProperty_SelectsAndOrders_CaseInsensitively_AndReportsUnknowns()
    {
        var model = new GridModel(Orders(), "Total, CUSTOMER, nope", "", false);

        Assert.Equal(["total", "customer"], model.ColumnNames);
        Assert.Equal(["nope"], model.MissingColumns);
        Assert.Contains("unknown columns: nope", model.Footer());
    }

    [Fact]
    public void Sorting_StringsIgnoreCase_NumbersNumerically_NullsLast()
    {
        Assert.Equal(["ada", "Bob", "Cleo", "Dee"], Column(new GridModel(Orders(), "", "customer", false), 1));
        Assert.Equal(["Dee", "Cleo", "Bob", "ada"], Column(new GridModel(Orders(), "", "customer", true), 1));

        var byTotal = new GridModel(Orders(), "", "total", false);
        Assert.Equal(["Bob", "Cleo", "Dee", "ada"], Column(byTotal, 1)); // null total last
        Assert.Equal(2, byTotal.SortColumnIndex);
        Assert.Equal(["Dee", "Cleo", "Bob", "ada"], Column(new GridModel(Orders(), "", "total", true), 1)); // still last
    }

    [Fact]
    public void SortingByHiddenColumn_StillOrdersRows()
    {
        var model = new GridModel(Orders(), "customer", "total", true);
        Assert.Equal(["Dee", "Cleo", "Bob", "ada"], Column(model, 0));
        Assert.Equal(-1, model.SortColumnIndex);
    }

    [Fact]
    public void RowAsMap_HasAllSourceColumns_ForTheDisplayedRow()
    {
        var model = new GridModel(Orders(), "customer", "customer", false);
        var row = (MapValue)model.RowAsMap(0);

        Assert.Equal(WorldValue.Of("ada"), row.Entries["customer"]);
        Assert.Equal(WorldValue.Of(2L), row.Entries["id"]);
        Assert.True(row.Entries["total"].IsNull);
    }

    [Fact]
    public void Tsv_HasHeader_AndSanitizesCells()
    {
        var builder = new DataResultBuilder([new("note", ValueKind.String)]);
        builder.AddRow(WorldValue.Of("tab\there\nnewline"));
        var model = new GridModel(builder.Build(DateTimeOffset.UtcNow), "", "", false);

        Assert.Equal("note\ntab here newline\n", model.ToTsv([0]));
    }

    [Fact]
    public void Footer_ExplainsEmptyAndTruncatedStates()
    {
        Assert.StartsWith("No data", new GridModel(null, "", "", false).Footer());
        var truncated = new GridModel(Orders(truncated: true), "", "", false).Footer();
        Assert.StartsWith("3 rows (truncated", truncated);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("text", "text")]
    public void Format_Strings(string input, string expected) => Assert.Equal(expected, GridModel.Format(WorldValue.Of(input)));

    [Fact]
    public void Format_NullIsBlank() => Assert.Equal("", GridModel.Format(WorldValue.Null));

    [Fact]
    public void LargeResults_SortQuickly()
    {
        var builder = new DataResultBuilder([new("n", ValueKind.Int)]);
        var random = new Random(42);
        for (var i = 0; i < 100_000; i++)
            builder.AddRow(WorldValue.Of((long)random.Next()));
        var result = builder.Build(DateTimeOffset.UtcNow);

        var started = DateTime.UtcNow;
        var model = new GridModel(result, "", "n", false);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(2));
        Assert.True(result.GetValue(model.RowOrder[0], 0).AsInt() <= result.GetValue(model.RowOrder[^1], 0).AsInt());
    }
}
