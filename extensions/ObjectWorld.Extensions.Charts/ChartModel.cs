using System.Globalization;
using System.Text;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts;

public enum ChartKind
{
    Column,
    Bar,
    Line,

    /// <summary>Lines over a real time axis (<see cref="TimeChartModel"/>).</summary>
    Time,

    /// <summary>Lines with the area under them filled (Spec 31).</summary>
    Area,
    StackedColumn,
    StackedBar,
    StackedArea,

    /// <summary>Share of a whole: the first series' values as slices.</summary>
    Pie,
    Donut,

    /// <summary>Points at an x and a y (Spec 40.14).</summary>
    Scatter,

    /// <summary>A scatter whose point size follows a third column.</summary>
    Bubble,

    /// <summary>How many values fall in each of equal-width bins.</summary>
    Histogram,

    /// <summary>One value on a dial between a minimum and a maximum, coloured by bands.</summary>
    Gauge,

    /// <summary>One big number with its change from the row before.</summary>
    Stat,
}

public enum ChartAggregate
{
    None,
    Count,
    Sum,
    Average,
}

/// <param name="Values">One value per category; null where the source had no number.</param>
public sealed record ChartSeries(string Name, IReadOnlyList<double?> Values);

/// <summary>Evenly spaced, round axis values from <see cref="Min"/> to <see cref="Max"/>.</summary>
public sealed record AxisTicks(double Min, double Max, double Step)
{
    public IEnumerable<double> Values()
    {
        // Count steps rather than accumulate, so floating-point error never adds or drops a tick.
        var count = (int)Math.Round((Max - Min) / Step);
        for (var i = 0; i <= count; i++)
            yield return Min + i * Step;
    }

    /// <summary>Round ticks covering <paramref name="low"/>..<paramref name="high"/> without forcing zero in (for scatter axes).</summary>
    public static AxisTicks Fit(double low, double high, int target = 5)
    {
        if (high - low < 1e-12) { low -= 0.5; high += 0.5; }
        var raw = (high - low) / Math.Max(1, target);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);
        return new AxisTicks(Math.Floor(low / step) * step, Math.Ceiling(high / step) * step, step);
    }

    /// <summary>
    /// Ticks covering <paramref name="low"/>..<paramref name="high"/> and always including zero, so
    /// bars grow from a true baseline. Steps are 1, 2, 2.5 or 5 times a power of ten.
    /// </summary>
    public static AxisTicks Nice(double low, double high, int target = 5)
    {
        low = Math.Min(low, 0);
        high = Math.Max(high, 0);
        if (high - low < 1e-12)
            high = low + 1;
        var raw = (high - low) / Math.Max(1, target);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);
        return new AxisTicks(Math.Floor(low / step) * step, Math.Ceiling(high / step) * step, step);
    }
}

/// <summary>
/// What a chart shows, computed from a <see cref="DataResult"/> and the chart's settings: category
/// labels (the x column, grouped when aggregating) and up to <see cref="MaxSeries"/> numeric series.
/// When nothing can be plotted, <see cref="Message"/> says why.
/// </summary>
public sealed class ChartModel
{
    /// <summary>One per categorical palette slot; more series fold away rather than repeat colors.</summary>
    public const int MaxSeries = 8;

    public const int MaxCategories = 500;

    public ChartModel(DataResult? result, string xColumn, string yColumns, ChartAggregate aggregate, ChartKind kind = ChartKind.Column)
    {
        Aggregate = aggregate;
        Kind = kind;
        if (result is null)
        {
            Message = "No data yet. Pick a query as this chart's source, then run it.";
            return;
        }
        Truncated = result.Truncated;
        if (result.Columns.Count == 0)
        {
            Message = "The source returned no columns.";
            return;
        }

        var names = result.Columns.Select(c => c.Name).ToList();
        int? Find(string name) => names.FindIndex(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : null;
        string Missing(string name) => $"No column named '{name.Trim()}'. Columns: {string.Join(", ", names)}.";

        // Y: the listed columns, or else the first numeric column that isn't X.
        int? x = string.IsNullOrWhiteSpace(xColumn) ? null : Find(xColumn);
        if (!string.IsNullOrWhiteSpace(xColumn) && x is null)
        {
            Message = Missing(xColumn);
            return;
        }
        var ys = new List<int>();
        if (aggregate != ChartAggregate.Count)
        {
            var requested = yColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var name in requested)
            {
                if (Find(name) is not { } index)
                {
                    Message = Missing(name);
                    return;
                }
                if (!ys.Contains(index))
                    ys.Add(index);
            }
            // With nothing named, the first column is the x axis (when there is another to plot).
            if (ys.Count == 0 && x is null && names.Count >= 2)
                x = 0;
            if (ys.Count == 0 && Enumerable.Range(0, names.Count).FirstOrDefault(c => c != x && IsNumeric(result, c), -1) is var first and >= 0)
                ys.Add(first);
            if (ys.Count == 0)
            {
                Message = "No numeric column to plot. Name one in 'yColumns', or set 'aggregate' to count.";
                return;
            }
            if (ys.Count > MaxSeries)
            {
                SeriesCapped = true;
                ys = ys[..MaxSeries];
            }
        }
        // X: as given, the first column, or else the first column that isn't plotted.
        x ??= Enumerable.Range(0, names.Count).FirstOrDefault(c => !ys.Contains(c), -1) is var free and >= 0 ? free : null;
        XName = x is { } xi ? names[xi] : null;

        var rows = Enumerable.Range(0, result.RowCount);
        if (aggregate == ChartAggregate.None)
        {
            var kept = rows.Take(MaxCategories + 1).ToList();
            CategoriesCapped = kept.Count > MaxCategories;
            kept = kept.Take(MaxCategories).ToList();
            Categories = [.. kept.Select(r => x is { } c ? Label(result.GetValue(r, c)) : (r + 1).ToString(CultureInfo.CurrentCulture))];
            Series = [.. ys.Select(y => new ChartSeries(names[y], [.. kept.Select(r => Number(result.GetValue(r, y)))]))];
        }
        else
        {
            // Groups in order of first appearance, so an ORDER BY in the query decides the order.
            var groups = rows.GroupBy(r => x is { } c ? Label(result.GetValue(r, c)) : "(all rows)").ToList();
            CategoriesCapped = groups.Count > MaxCategories;
            groups = groups.Take(MaxCategories).ToList();
            Categories = [.. groups.Select(g => g.Key)];
            Series = aggregate == ChartAggregate.Count
                ? [new ChartSeries("count", [.. groups.Select(g => (double?)g.Count())])]
                : [.. ys.Select(y => new ChartSeries($"{(aggregate == ChartAggregate.Sum ? "sum" : "average")} of {names[y]}",
                    [.. groups.Select(g => Combine(g.Select(r => Number(result.GetValue(r, y))).OfType<double>().ToList(), aggregate))]))];
        }

        if (Categories.Count == 0)
        {
            Message = "The source returned no rows.";
            return;
        }
        var values = Series.SelectMany(s => s.Values).OfType<double>().ToList();
        if (values.Count == 0)
        {
            Message = "The plotted columns have no numbers.";
            return;
        }
        if (kind is ChartKind.Pie or ChartKind.Donut)
        {
            Series = [Series[0]];
            if (Series[0].Values.OfType<double>().Any(v => v < 0))
            {
                Message = "Pie and donut charts can't show negative values. Pick a column without them, or use a column chart.";
                return;
            }
            FoldSlices();
            if (Series[0].Values.OfType<double>().Sum() <= 0)
            {
                Message = "The values add up to zero, so there is nothing to divide into slices.";
                return;
            }
            return;
        }
        if (kind is ChartKind.StackedColumn or ChartKind.StackedBar or ChartKind.StackedArea)
        {
            double Sum(int c, bool positive) => Series.Select(s => s.Values[c]).OfType<double>().Where(v => positive ? v > 0 : v < 0).Sum();
            var stackCount = Categories.Count;
            Ticks = AxisTicks.Nice(Enumerable.Range(0, stackCount).Min(c => Sum(c, false)), Enumerable.Range(0, stackCount).Max(c => Sum(c, true)));
            return;
        }
        Ticks = AxisTicks.Nice(values.Min(), values.Max());
    }

    /// <summary>The most slices a pie shows; the rest are folded into "Other".</summary>
    public const int MaxSlices = 11;

    public ChartKind Kind { get; }

    private void FoldSlices()
    {
        if (Categories.Count <= MaxSlices + 1)
            return;
        var order = Enumerable.Range(0, Categories.Count).OrderByDescending(i => Series[0].Values[i] ?? 0).ToList();
        var keep = order.Take(MaxSlices).Order().ToList();
        var other = order.Skip(MaxSlices).Sum(i => Series[0].Values[i] ?? 0);
        Categories = [.. keep.Select(i => Categories[i]), "Other"];
        Series = [new ChartSeries(Series[0].Name, [.. keep.Select(i => Series[0].Values[i]), other])];
        Folded = true;
    }

    /// <summary>True when small slices were folded into "Other".</summary>
    public bool Folded { get; private set; }

    public ChartAggregate Aggregate { get; }
    public IReadOnlyList<string> Categories { get; private set; } = [];
    public IReadOnlyList<ChartSeries> Series { get; private set; } = [];
    public string? XName { get; }
    public AxisTicks? Ticks { get; }
    public bool Truncated { get; }
    public bool CategoriesCapped { get; }
    public bool SeriesCapped { get; }

    /// <summary>Why nothing is plotted, or null when the chart has something to show.</summary>
    public string? Message { get; }

    public bool HasData => Message is null;

    /// <summary>A title naming what is plotted, used when the chart's own title is empty.</summary>
    public string DefaultTitle => !HasData ? "" : Series.Count == 1
        ? XName is null ? Series[0].Name : $"{Series[0].Name} by {XName}"
        : XName is null ? string.Join(", ", Series.Select(s => s.Name)) : $"{string.Join(", ", Series.Select(s => s.Name))} by {XName}";

    public string Footer()
    {
        if (!HasData)
            return "";
        var parts = new List<string> { $"{Categories.Count} {(Aggregate == ChartAggregate.None ? "point" : "group")}{(Categories.Count == 1 ? "" : "s")}" };
        if (CategoriesCapped)
            parts.Add($"first {MaxCategories} shown");
        if (SeriesCapped)
            parts.Add($"first {MaxSeries} series shown");
        if (Folded)
            parts.Add($"smallest slices shown as Other");
        if (Truncated)
            parts.Add("source truncated");
        return string.Join(" · ", parts);
    }

    /// <summary>The plotted data as tab-separated text with a header row: the chart's table view.</summary>
    public string ToTsv()
    {
        var text = new StringBuilder();
        text.AppendJoin('\t', [XName ?? "", .. Series.Select(s => s.Name)]).Append('\n');
        for (var i = 0; i < Categories.Count; i++)
            text.AppendJoin('\t', [Categories[i], .. Series.Select(s => FormatValue(s.Values[i]))]).Append('\n');
        return text.ToString();
    }

    public static string FormatValue(double? value) =>
        value is not { } v ? "" : Math.Abs(v - Math.Round(v)) < 1e-9 && Math.Abs(v) < 1e15 ? v.ToString("N0", CultureInfo.CurrentCulture) : v.ToString("N2", CultureInfo.CurrentCulture);

    /// <summary>Axis labels: 0, 250, 1.5K, 2M.</summary>
    public static string Compact(double value)
    {
        var abs = Math.Abs(value);
        var (scaled, suffix) = abs >= 1e9 ? (value / 1e9, "B") : abs >= 1e6 ? (value / 1e6, "M") : abs >= 1e3 ? (value / 1e3, "K") : (value, "");
        return scaled.ToString(Math.Abs(scaled - Math.Round(scaled)) < 1e-9 ? "0" : "0.##", CultureInfo.CurrentCulture) + suffix;
    }

    private static double? Combine(List<double> values, ChartAggregate aggregate) =>
        values.Count == 0 ? null : aggregate == ChartAggregate.Sum ? values.Sum() : values.Average();

    /// <summary>Ints and doubles, plus text that is a number (SQL decimals too precise for a double arrive as text).</summary>
    public static double? Number(WorldValue value) => value switch
    {
        IntValue i => i.Value,
        DoubleValue d => d.Value,
        StringValue s when double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static bool IsNumeric(DataResult result, int column)
    {
        if (result.Columns[column].Kind is ValueKind.Int or ValueKind.Double)
            return true;
        var seen = false;
        for (var r = 0; r < result.RowCount; r++)
        {
            var value = result.GetValue(r, column);
            if (value.IsNull)
                continue;
            if (Number(value) is null || value is BoolValue)
                return false;
            seen = true;
        }
        return seen;
    }

    public static string Label(WorldValue value) => value switch
    {
        NullValue => "(blank)",
        StringValue s => s.Value,
        DateTimeValue t => t.Value.TimeOfDay == TimeSpan.Zero
            ? t.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : t.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DoubleValue d => d.Value.ToString("G6", CultureInfo.CurrentCulture),
        IntValue i => i.Value.ToString(CultureInfo.CurrentCulture),
        BoolValue b => b.Value ? "true" : "false",
        _ => value.ToString() ?? "",
    };
}
