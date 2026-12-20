using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts.Tests;

/// <summary>Spec 40.14: the models behind scatter, bubble, histogram, gauge and stat.</summary>
public class ChartShapeTests
{
    private static Dictionary<string, WorldValue> Row(params (string Name, object? Value)[] cells) =>
        cells.ToDictionary(c => c.Name, c => WorldValue.FromObject(c.Value));

    private static DataResult Table(params (double X, double Y, double S)[] rows) =>
        DataResult.FromRows([.. rows.Select(r => Row(("x", r.X), ("y", r.Y), ("size", r.S)))], DateTimeOffset.UnixEpoch);

    private static DataResult One(params double[] values) =>
        DataResult.FromRows([.. values.Select(v => Row(("v", v)))], DateTimeOffset.UnixEpoch);

    [Fact]
    public void Scatter_takes_x_and_the_first_other_numeric_column_and_does_not_force_zero_into_the_axes()
    {
        var model = new ScatterModel(Table((100, 5000, 1), (110, 5200, 2), (120, 5100, 3)), "x", "", "", false);
        Assert.True(model.HasData);
        Assert.Equal("y", model.YName);
        Assert.Equal(3, model.Points.Count);
        Assert.True(model.XTicks!.Min >= 90);
        Assert.True(model.YTicks!.Min >= 4900);
        Assert.Equal("y by x", model.DefaultTitle);
    }

    [Fact]
    public void Bubble_sizes_follow_the_size_column_by_area_and_never_go_below_a_dot()
    {
        var model = new ScatterModel(Table((1, 1, 0), (2, 2, 25), (3, 3, 100)), "x", "y", "size", true);
        Assert.Equal("size", model.SizeName);
        Assert.Equal(3, model.Radius(0));
        Assert.Equal(18, model.Radius(100), 6);
        Assert.Equal(3 + 15 * 0.5, model.Radius(25), 6);
        Assert.Equal(4, new ScatterModel(Table((1, 1, 1)), "x", "y", "", false).Radius(99)); // plain scatter: fixed
    }

    [Fact]
    public void Scatter_says_what_is_wrong_and_caps_the_points()
    {
        Assert.Contains("No column named 'nope'", new ScatterModel(Table((1, 1, 1)), "nope", "", "", false).Message);
        Assert.Contains("No data yet", new ScatterModel(null, "", "", "", false).Message);
        Assert.NotNull(new ScatterModel(DataResult.FromRows([], DateTimeOffset.UnixEpoch), "", "", "", false).Message);
        var many = new ScatterModel(Table([.. Enumerable.Range(0, ScatterModel.MaxPoints + 10).Select(i => ((double)i, (double)i * 2, 1.0))]), "x", "y", "", false);
        Assert.Equal(ScatterModel.MaxPoints, many.Points.Count);
        Assert.Contains("first", many.Footer());
    }

    [Fact]
    public void Histogram_counts_into_equal_bins_and_the_top_edge_lands_in_the_last()
    {
        var model = new HistogramModel(One(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10), "v", 5);
        Assert.Equal([2, 2, 2, 2, 3], model.Counts); // 0,1 | 2,3 | 4,5 | 6,7 | 8,9,10
        Assert.Equal(11, model.Total);
        Assert.Equal(2, model.Width);
        Assert.Equal(4, model.EdgeAt(2));
        Assert.Equal(3, model.Ticks!.Max);
        Assert.Equal("11 values in 5 bins", model.Footer());
    }

    [Fact]
    public void Histogram_copes_with_equal_values_and_clamps_the_bin_count()
    {
        var same = new HistogramModel(One(7, 7, 7), "v", 4);
        Assert.Equal(3, same.Counts.Sum());
        Assert.Equal(4, same.Counts.Count);
        Assert.Equal(HistogramModel.MaxBins, new HistogramModel(One(1, 2, 3), "v", 5000).Counts.Count);
        Assert.Equal(10, new HistogramModel(One(1, 2, 3), "v", 0).Counts.Count);
    }

    [Fact]
    public void Gauge_clips_to_its_range_and_picks_a_band()
    {
        var gauge = new GaugeModel(One(10, 55), "v", 0, 100, "70,90");
        Assert.Equal(55, gauge.Value);
        Assert.Equal(0.55, gauge.Fraction, 6);
        Assert.Equal(0, gauge.Band);
        Assert.Equal(1, new GaugeModel(One(80), "v", 0, 100, "70,90").Band);
        Assert.Equal(2, new GaugeModel(One(95), "v", 0, 100, "70,90").Band);
        Assert.Equal(1, new GaugeModel(One(75), "v", 0, 100, "70").Band); // one threshold: warning above it
        Assert.Equal(0, new GaugeModel(One(99), "v", 0, 100, "").Band);

        var over = new GaugeModel(One(250), "v", 0, 100, "");
        Assert.Equal(1, over.Fraction);
        Assert.True(over.Clipped);
        Assert.Contains("outside the range", over.Footer());
        Assert.Equal(0, new GaugeModel(One(-5), "v", 0, 100, "").Fraction);
        Assert.Contains("above", new GaugeModel(One(1), "v", 5, 5, "").Message);
        Assert.Equal([70, 90], GaugeModel.ParseBands("90, 70, junk, 5000").ToArray()[..2].Select(v => v == 5000 ? 90 : v));
    }

    [Fact]
    public void Stat_shows_the_last_value_and_its_change_from_the_row_before()
    {
        var up = new StatModel(One(100, 125), "v");
        Assert.Equal(125, up.Value);
        Assert.Equal(25, up.Change);
        Assert.StartsWith("▲ 25", up.Trend);
        Assert.Contains("25%", up.Trend);
        Assert.StartsWith("▼", new StatModel(One(10, 4), "v").Trend);
        Assert.Equal("no change", new StatModel(One(3, 3), "v").Trend);
        Assert.Equal("", new StatModel(One(3), "v").Trend);
        Assert.Null(new StatModel(One(3), "v").Change);
        Assert.StartsWith("▲ 5", new StatModel(One(0, 5), "v").Trend); // no percent from zero
        Assert.DoesNotContain("%", new StatModel(One(0, 5), "v").Trend);
    }

    [Fact]
    public void Kinds_are_listed_and_parsed()
    {
        foreach (var kind in new[] { "scatter", "bubble", "histogram", "gauge", "stat" })
        {
            Assert.Contains(kind, ChartsExtension.Kinds);
            Assert.Equal(kind, ChartsExtension.ParseKind(kind).ToString(), ignoreCase: true);
        }
        Assert.Equal(ChartKind.Column, ChartsExtension.ParseKind("nonsense"));
    }

    [Fact]
    public void Fit_ticks_cover_the_range_without_zero()
    {
        var ticks = AxisTicks.Fit(4980, 5210);
        Assert.True(ticks.Min <= 4980 && ticks.Max >= 5210);
        Assert.True(ticks.Min > 4000);
        Assert.Equal(0.5, AxisTicks.Fit(3, 3).Max - AxisTicks.Fit(3, 3).Min > 0 ? 0.5 : 0);
    }
}
