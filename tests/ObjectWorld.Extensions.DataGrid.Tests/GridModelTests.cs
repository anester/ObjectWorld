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
    public void Filters_ByAnyCell_ByColumn_AndTogether()
    {
        Assert.Equal(["ada"], Column(new GridModel(Orders(), "", "", false, "AD"), 1));
        Assert.Equal(["Bob"], Column(new GridModel(Orders(), "", "", false, "", new Dictionary<string, string> { ["customer"] = "=bob" }), 1));
        Assert.Equal(["Cleo", "Bob", "Dee"], Column(new GridModel(Orders(), "", "", false, "!ada"), 1));
        var both = new GridModel(Orders(), "", "", false, "e", new Dictionary<string, string> { ["total"] = "99" });
        Assert.Equal(["Dee"], Column(both, 1));
        Assert.StartsWith("1 of 4 rows", both.Footer());
    }

    [Theory]
    [InlineData("customer = bob -> red", "Bob")]
    [InlineData("total > 30 -> red", "Cleo,Dee")]
    [InlineData("total <= 30.5 → red", "Cleo,Bob")]
    [InlineData("customer != bob -> red", "Cleo,ada,Dee")]
    [InlineData("customer ~ d -> red", "ada,Dee")]
    [InlineData("nonsense\nid = 2 -> red", "ada")]
    [InlineData("customer > 3 -> red", "")]
    public void ColorRules_PickRows(string rules, string expected)
    {
        var model = new GridModel(Orders(), "", "", false, colorRules: rules);

        Assert.Equal(expected, string.Join(',', Enumerable.Range(0, 4).Where(r => model.RowColor(r) == "red").Select(r => model.CellText(r, 1))));
    }

    [Fact]
    public void Rows_AreFoundByKey_AfterSorting()
    {
        var model = new GridModel(Orders(), "", "", false);
        Assert.Equal("id", model.KeyColumn(""));
        Assert.Equal("customer", model.KeyColumn("Customer"));
        var key = model.KeyOf(1, "id");

        // Row 1 is id 2; sorted by total it is last (no total).
        Assert.Equal(3, new GridModel(Orders(), "", "total", false).FindRow("id", key));
    }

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
        // GitHub's runners (which set CI) have few, shared cores: there this only catches something badly slow.
        var limit = Environment.GetEnvironmentVariable("CI") is null ? 2 : 20;
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(limit));
        Assert.True(result.GetValue(model.RowOrder[0], 0).AsInt() <= result.GetValue(model.RowOrder[^1], 0).AsInt());
    }
}
