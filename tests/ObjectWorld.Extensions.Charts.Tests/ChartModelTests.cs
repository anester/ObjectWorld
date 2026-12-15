using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts.Tests;

public class ChartModelTests
{
    private static DataResult Orders() => DataResult.FromRows(
    [
        Row(("status", "open"), ("customer", "Ada"), ("total", 30.5), ("items", 2L)),
        Row(("status", "shipped"), ("customer", "Bob"), ("total", 12.0), ("items", 1L)),
        Row(("status", "open"), ("customer", "Cleo"), ("total", 99.5), ("items", 4L)),
        Row(("status", "cancelled"), ("customer", "Dee"), ("total", null), ("items", 1L)),
    ], DateTimeOffset.UnixEpoch);

    private static Dictionary<string, WorldValue> Row(params (string Name, object? Value)[] cells) =>
        cells.ToDictionary(c => c.Name, c => WorldValue.FromObject(c.Value));

    private static DataResult Shares(params (string Name, double Value)[] rows) =>
        DataResult.FromRows([.. rows.Select(r => Row(("name", r.Name), ("size", r.Value)))], DateTimeOffset.UnixEpoch);

    [Fact]
    public void Pie_UsesTheFirstSeries_FoldsSmallSlices_AndRefusesNegatives()
    {
        var many = Shares([.. Enumerable.Range(1, 15).Select(i => ($"s{i}", (double)i))]);
        var model = new ChartModel(many, "name", "size", ChartAggregate.None, ChartKind.Pie);
        Assert.True(model.HasData);
        Assert.Equal(ChartModel.MaxSlices + 1, model.Categories.Count);
        Assert.Equal("Other", model.Categories[^1]);
        Assert.Equal(1 + 2 + 3 + 4, model.Series[0].Values[^1]); // the four smallest
        Assert.Equal(many.RowCount > 0 ? Enumerable.Range(1, 15).Sum() : 0, model.Series[0].Values.Sum());
        Assert.Contains("Other", model.Footer());

        var negative = new ChartModel(Shares(("a", 3), ("b", -1)), "name", "size", ChartAggregate.None, ChartKind.Donut);
        Assert.False(negative.HasData);
        Assert.Contains("negative", negative.Message);
        var zero = new ChartModel(Shares(("a", 0), ("b", 0)), "name", "size", ChartAggregate.None, ChartKind.Pie);
        Assert.Contains("zero", zero.Message);
    }

    [Fact]
    public void Stacked_AxisCoversTheTotals_NotTheLargestSingleValue()
    {
        var data = DataResult.FromRows(
        [
            Row(("k", "a"), ("x", 40.0), ("y", 30.0)),
            Row(("k", "b"), ("x", 10.0), ("y", -5.0)),
        ], DateTimeOffset.UnixEpoch);
        var plain = new ChartModel(data, "k", "x,y", ChartAggregate.None, ChartKind.Column);
        var stacked = new ChartModel(data, "k", "x,y", ChartAggregate.None, ChartKind.StackedColumn);
        Assert.True(plain.Ticks!.Max < 70);
        Assert.True(stacked.Ticks!.Max >= 70);
        Assert.True(stacked.Ticks.Min <= -5);
    }

    [Fact]
    public void Defaults_PlotTheFirstNumericColumn_AgainstTheFirstOtherColumn()
    {
        var model = new ChartModel(Orders(), "", "", ChartAggregate.None);

        Assert.True(model.HasData);
        Assert.Equal("status", model.XName);
        Assert.Equal(["open", "shipped", "open", "cancelled"], model.Categories);
        var series = Assert.Single(model.Series);
        Assert.Equal("total", series.Name);
        Assert.Equal([30.5, 12.0, 99.5, null], series.Values);
        Assert.Equal("total by status", model.DefaultTitle);
        Assert.Equal("4 points", model.Footer());
    }

    [Fact]
    public void ANumericFirstColumn_IsStillTheXAxis()
    {
        // e.g. SELECT order_id, total: plot total per order, not order ids against totals.
        var result = DataResult.FromRows([Row(("order", 1001L), ("total", 50.0)), Row(("order", 1002L), ("total", 75.0))], DateTimeOffset.UnixEpoch);
        var model = new ChartModel(result, "", "", ChartAggregate.None);
        Assert.Equal("order", model.XName);
        Assert.Equal("total", Assert.Single(model.Series).Name);
        Assert.Equal(["1001", "1002"], model.Categories);

        var single = DataResult.FromRows([Row(("total", 50.0)), Row(("total", 75.0))], DateTimeOffset.UnixEpoch);
        var alone = new ChartModel(single, "", "", ChartAggregate.None);
        Assert.Null(alone.XName); // a lone numeric column is plotted against row numbers
        Assert.Equal(["1", "2"], alone.Categories);
    }

    [Fact]
    public void Count_GroupsByX_InOrderOfFirstAppearance()
    {
        var model = new ChartModel(Orders(), "status", "", ChartAggregate.Count);

        Assert.Equal(["open", "shipped", "cancelled"], model.Categories);
        Assert.Equal([2.0, 1.0, 1.0], Assert.Single(model.Series).Values);
        Assert.Equal("count by status", model.DefaultTitle);
        Assert.Equal("3 groups", model.Footer());
    }

    [Fact]
    public void SumAndAverage_IgnoreMissingValues_PerSeries()
    {
        var sum = new ChartModel(Orders(), "STATUS", "total, items", ChartAggregate.Sum); // names are case-insensitive
        Assert.Equal(["sum of total", "sum of items"], sum.Series.Select(s => s.Name));
        Assert.Equal([130.0, 12.0, null], sum.Series[0].Values); // cancelled has no total at all
        Assert.Equal([6.0, 1.0, 1.0], sum.Series[1].Values);

        var average = new ChartModel(Orders(), "status", "total", ChartAggregate.Average);
        Assert.Equal([65.0, 12.0, null], average.Series[0].Values);
    }

    [Fact]
    public void Problems_AreExplained_NotThrown()
    {
        Assert.Contains("No data yet", new ChartModel(null, "", "", ChartAggregate.None).Message);
        Assert.Contains("No column named 'nope'. Columns: status, customer, total, items.", new ChartModel(Orders(), "nope", "", ChartAggregate.None).Message);
        Assert.Contains("No column named 'price'", new ChartModel(Orders(), "", "price", ChartAggregate.None).Message);

        var text = DataResult.FromRows([Row(("name", "a")), Row(("name", "b"))], DateTimeOffset.UnixEpoch);
        Assert.Contains("No numeric column", new ChartModel(text, "", "", ChartAggregate.None).Message);
        Assert.True(new ChartModel(text, "", "", ChartAggregate.Count).HasData); // counting needs no numbers

        var empty = DataResult.FromRows([], DateTimeOffset.UnixEpoch);
        Assert.False(new ChartModel(empty, "", "", ChartAggregate.None).HasData);
    }

    [Fact]
    public void DecimalText_CountsAsNumeric()
    {
        // SQL decimals too precise for a double arrive as text.
        var result = DataResult.FromRows([Row(("k", "a"), ("amount", "12345678901234567.25")), Row(("k", "b"), ("amount", "3"))], DateTimeOffset.UnixEpoch);
        var model = new ChartModel(result, "", "", ChartAggregate.None);
        Assert.Equal("amount", Assert.Single(model.Series).Name);
        Assert.Equal(3.0, model.Series[0].Values[1]);
    }

    [Fact]
    public void SeriesBeyondThePalette_AreCut_NeverRecolored()
    {
        var cells = Enumerable.Range(1, 10).Select(i => ($"v{i}", (object?)(long)i)).Prepend(("k", "x")).ToArray();
        var result = DataResult.FromRows([Row(cells)], DateTimeOffset.UnixEpoch);
        var model = new ChartModel(result, "k", string.Join(",", Enumerable.Range(1, 10).Select(i => $"v{i}")), ChartAggregate.None);

        Assert.Equal(ChartModel.MaxSeries, model.Series.Count);
        Assert.True(model.SeriesCapped);
        Assert.Contains("first 8 series shown", model.Footer());
    }

    [Fact]
    public void ManyRows_AreCapped_AndSaySo()
    {
        var rows = Enumerable.Range(0, ChartModel.MaxCategories + 5).Select(i => Row(("i", (long)i), ("v", (double)i)));
        var model = new ChartModel(DataResult.FromRows(rows, DateTimeOffset.UnixEpoch), "i", "v", ChartAggregate.None);
        Assert.Equal(ChartModel.MaxCategories, model.Categories.Count);
        Assert.Contains($"first {ChartModel.MaxCategories} shown", model.Footer());
    }

    [Theory]
    [InlineData(0, 97, 0, 100, 20)]
    [InlineData(12, 130, 0, 150, 50)]
    [InlineData(-40, 75, -50, 75, 25)]
    [InlineData(0, 0, 0, 1, 0.2)]
    [InlineData(0, 0.37, 0, 0.4, 0.1)]
    public void Ticks_AreRound_AndIncludeZero(double low, double high, double min, double max, double step)
    {
        var ticks = AxisTicks.Nice(low, high);
        Assert.Equal(min, ticks.Min, 9);
        Assert.Equal(max, ticks.Max, 9);
        Assert.Equal(step, ticks.Step, 9);
        Assert.Contains(ticks.Values(), v => Math.Abs(v) < 1e-9);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(250, "250")]
    [InlineData(1500, "1.5K")]
    [InlineData(2_000_000, "2M")]
    [InlineData(-3000, "-3K")]
    public void AxisLabels_AreCompact(double value, string expected) =>
        Assert.Equal(expected, ChartModel.Compact(value));

    [Fact]
    public void Tsv_IsTheTableView()
    {
        var model = new ChartModel(Orders(), "status", "total", ChartAggregate.Sum);
        Assert.Equal("status\tsum of total\nopen\t130\nshipped\t12\ncancelled\t\n", model.ToTsv());
    }

    [Fact]
    public void DatesAndBlanks_GetReadableLabels()
    {
        Assert.Equal("2026-12-04", ChartModel.Label(WorldValue.Of(new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero))));
        Assert.Equal("2026-12-04 09:30", ChartModel.Label(WorldValue.Of(new DateTimeOffset(2026, 12, 4, 9, 30, 0, TimeSpan.Zero))));
        Assert.Equal("(blank)", ChartModel.Label(WorldValue.Null));
    }

    private static DataResult Readings() => DataResult.FromRows(
    [
        Row(("at", "2026-01-05T10:00:00Z"), ("pod", "shop"), ("cpu", 1.0)),
        Row(("at", "2026-01-05T10:00:00Z"), ("pod", "mail"), ("cpu", 5.0)),
        Row(("at", "2026-01-05T10:20:00Z"), ("pod", "shop"), ("cpu", 3.0)),
        Row(("at", "2026-01-05T10:10:00Z"), ("pod", "shop"), ("cpu", 2.0)),
    ], DateTimeOffset.UnixEpoch);

    private static DateTimeOffset At(int minute) => new(2026, 1, 5, 10, minute, 0, TimeSpan.Zero);

    [Fact]
    public void Time_EachValueOfTheSeriesColumn_IsALine_InTimeOrder()
    {
        var model = new TimeChartModel(Readings(), "", "cpu", "pod", "");

        Assert.Null(model.Message);
        Assert.Equal(["shop", "mail"], model.Series.Select(s => s.Name));
        Assert.Equal([1.0, 2.0, 3.0], model.Series[0].Points.Select(p => p.Value));
        Assert.Equal((At(0), At(20)), (model.From, model.To));
        Assert.Equal(At(10), model.Nearest(At(12)));
        Assert.Equal([("shop", (double?)2.0), ("mail", 5.0)], model.ValuesAt(At(12)));
        Assert.StartsWith("time\tshop\tmail\n", model.ToTsv());
    }

    [Fact]
    public void Time_AWindow_SlidesWithTheNewestPoint_OrIsFixed()
    {
        var sliding = new TimeChartModel(Readings(), "at", "cpu", "pod", "15m");
        Assert.Equal((At(5), At(20)), (sliding.From, sliding.To));
        Assert.Equal([2.0, 3.0], sliding.Series[0].Points.Select(p => p.Value));
        Assert.Empty(sliding.Series[1].Points);

        var fixedSpan = new TimeChartModel(Readings(), "at", "cpu", "pod", "2026-01-05T10:00:00Z..2026-01-05T10:10:00Z");
        Assert.Equal([1.0, 2.0], fixedSpan.Series[0].Points.Select(p => p.Value));

        Assert.Contains("isn't a window", new TimeChartModel(Readings(), "at", "cpu", "pod", "soon").Message);
    }

    [Fact]
    public void Time_SaysWhatIsWrong()
    {
        Assert.Contains("No column named 'when'", new TimeChartModel(Readings(), "when", "", "", "").Message);
        Assert.Contains("No column holds times", new TimeChartModel(Orders(), "", "", "", "").Message);
        // A small number is a value, not a moment.
        Assert.Null(TimeChartModel.ParseTime(WorldValue.Of(42L)));
        Assert.Equal(At(0), TimeChartModel.ParseTime(WorldValue.Of(At(0).ToUnixTimeSeconds())));
        Assert.Equal(At(0), TimeChartModel.ParseTime(WorldValue.Of(At(0).ToUnixTimeMilliseconds())));
    }

    [Fact]
    public void Time_TicksAreRoundTimes_InsideTheSpan()
    {
        var model = new TimeChartModel(Readings(), "at", "cpu", "pod", "");
        var (times, format) = model.TimeTicks(4);

        Assert.Equal("HH:mm", format);
        Assert.InRange(times.Count, 2, 5);
        Assert.All(times, t => Assert.InRange(t, model.From, model.To));
        Assert.All(times, t => Assert.Equal(0, t.Minute % 5));
    }
}
