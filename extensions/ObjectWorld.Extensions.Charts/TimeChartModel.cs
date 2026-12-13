using System.Globalization;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts;

public sealed record TimePoint(DateTimeOffset Time, double? Value);

/// <param name="Points">In time order.</param>
public sealed record TimeSeries(string Name, IReadOnlyList<TimePoint> Points);

/// <summary>
/// The span a time chart shows: everything (empty), the last so long before the newest point
/// (<c>30s</c>, <c>15m</c>, <c>6h</c>, <c>7d</c>), or a fixed <c>from..to</c>.
/// </summary>
public sealed record TimeWindow(TimeSpan? Last = null, DateTimeOffset? From = null, DateTimeOffset? To = null)
{
    public static TimeWindow All { get; } = new();

    public static TimeWindow? Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return All;
        var split = text.IndexOf("..", StringComparison.Ordinal);
        if (split >= 0)
        {
            return TimeChartModel.ParseTime(WorldValue.Of(text[..split].Trim())) is { } from &&
                TimeChartModel.ParseTime(WorldValue.Of(text[(split + 2)..].Trim())) is { } to && from < to
                ? new TimeWindow(From: from, To: to)
                : null;
        }
        var seconds = char.ToLowerInvariant(text[^1]) switch { 's' => 1, 'm' => 60, 'h' => 3600, 'd' => 86_400, _ => 0 };
        return seconds > 0 && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var count) && count > 0 && count * seconds <= 3_650d * 86_400
            ? new TimeWindow(Last: TimeSpan.FromSeconds(count * seconds))
            : null;
    }
}

/// <summary>
/// What a time chart shows: up to <see cref="ChartModel.MaxSeries"/> series of values over a real time
/// axis. Each numeric column is a series, or with a series column, each of its values is one.
/// </summary>
public sealed class TimeChartModel
{
    private static readonly TimeSpan[] Steps =
    [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
        TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(7), TimeSpan.FromDays(14), TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromDays(365),
    ];

    public TimeChartModel(DataResult? result, string timeColumn, string yColumns, string seriesColumn, string window)
    {
        if (result is null)
        {
            Message = "No data yet. Pick a source for this chart.";
            return;
        }
        if (result.Columns.Count == 0)
        {
            Message = "The source returned no columns.";
            return;
        }
        if (TimeWindow.Parse(window) is not { } span)
        {
            Message = $"'{window}' isn't a window: use e.g. 15m, 6h, 7d or from..to.";
            return;
        }

        var names = result.Columns.Select(c => c.Name).ToList();
        int Find(string name) => names.FindIndex(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase));
        string Missing(string name) => $"No column named '{name.Trim()}'. Columns: {string.Join(", ", names)}.";

        var time = timeColumn.Trim().Length > 0 ? Find(timeColumn)
            : Enumerable.Range(0, names.Count).FirstOrDefault(c => IsTime(result, c), -1);
        if (time < 0)
        {
            Message = timeColumn.Trim().Length > 0 ? Missing(timeColumn) : "No column holds times. Name one in 'xColumn'.";
            return;
        }
        var split = -1;
        if (seriesColumn.Trim().Length > 0 && (split = Find(seriesColumn)) < 0)
        {
            Message = Missing(seriesColumn);
            return;
        }

        var values = new List<int>();
        foreach (var name in yColumns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Find(name) is not (>= 0 and var index))
            {
                Message = Missing(name);
                return;
            }
            values.Add(index);
        }
        if (values.Count == 0)
            values = [.. Enumerable.Range(0, names.Count).Where(c => c != time && c != split && result.Columns[c].Kind is ValueKind.Int or ValueKind.Double)];
        if (values.Count == 0)
        {
            Message = "No numeric column to plot. Name one in 'yColumns'.";
            return;
        }

        var series = new Dictionary<string, List<TimePoint>>(StringComparer.Ordinal);
        for (var r = 0; r < result.RowCount; r++)
        {
            if (ParseTime(result.GetValue(r, time)) is not { } at)
                continue;
            foreach (var column in split < 0 ? values : values.Take(1))
            {
                var name = split < 0 ? names[column] : ChartModel.Label(result.GetValue(r, split));
                if (!series.TryGetValue(name, out var points))
                    series[name] = points = [];
                points.Add(new TimePoint(at, ChartModel.Number(result.GetValue(r, column))));
            }
        }
        if (series.Count == 0)
        {
            Message = "The source returned no rows with a time.";
            return;
        }
        SeriesCapped = series.Count > ChartModel.MaxSeries;

        var newest = series.Values.Max(points => points.Max(p => p.Time));
        To = span.To ?? newest;
        From = span.From ?? (span.Last is { } last ? To - last : series.Values.Min(points => points.Min(p => p.Time)));
        if (To <= From)
            (From, To) = (From - TimeSpan.FromSeconds(30), From + TimeSpan.FromSeconds(30));

        Series = [.. series.Take(ChartModel.MaxSeries)
            .Select(s => new TimeSeries(s.Key, [.. s.Value.Where(p => p.Time >= From && p.Time <= To).OrderBy(p => p.Time)]))];
        var shown = Series.SelectMany(s => s.Points).Select(p => p.Value).OfType<double>().ToList();
        if (shown.Count == 0)
        {
            Message = "There are no values in this window.";
            return;
        }
        Ticks = AxisTicks.Nice(shown.Min(), shown.Max());
    }

    public IReadOnlyList<TimeSeries> Series { get; } = [];
    public DateTimeOffset From { get; }
    public DateTimeOffset To { get; }
    public AxisTicks? Ticks { get; }
    public bool SeriesCapped { get; }
    public string? Message { get; }
    public bool HasData => Message is null;

    /// <summary>Round times across the window, about <paramref name="target"/> of them, and how to label them.</summary>
    public (IReadOnlyList<DateTimeOffset> Times, string Format) TimeTicks(int target = 6)
    {
        var span = To - From;
        var step = Steps.FirstOrDefault(s => span / s <= Math.Max(1, target), Steps[^1]);
        var format = step < TimeSpan.FromMinutes(1) ? "HH:mm:ss" : step < TimeSpan.FromDays(1) ? "HH:mm" : "MM-dd";
        // Round in local time, so hours and days start where the clock says.
        var offset = From.ToLocalTime().Offset;
        var first = (From.UtcTicks + offset.Ticks + step.Ticks - 1) / step.Ticks * step.Ticks - offset.Ticks;
        var times = new List<DateTimeOffset>();
        for (var t = first; t <= To.UtcTicks; t += step.Ticks)
            times.Add(new DateTimeOffset(t, TimeSpan.Zero));
        return (times, format);
    }

    /// <summary>The time of the point nearest to <paramref name="at"/>, over all series.</summary>
    public DateTimeOffset? Nearest(DateTimeOffset at) =>
        Series.SelectMany(s => s.Points).Select(p => (DateTimeOffset?)p.Time).MinBy(t => Math.Abs((t!.Value - at).Ticks));

    /// <summary>Each series' value at its latest point up to <paramref name="at"/>.</summary>
    public IReadOnlyList<(string Name, double? Value)> ValuesAt(DateTimeOffset at) =>
        [.. Series.Select(s => (s.Name, s.Points.LastOrDefault(p => p.Time <= at)?.Value))];

    public string Describe(DateTimeOffset at) => string.Join("\n",
        [at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture),
         .. ValuesAt(at).Select(v => $"{v.Name}: {(v.Value is null ? "no value" : ChartModel.FormatValue(v.Value))}")]);

    public string Footer()
    {
        if (!HasData)
            return "";
        var count = Series.Sum(s => s.Points.Count);
        var text = $"{count:N0} point{(count == 1 ? "" : "s")} · {From.ToLocalTime():MM-dd HH:mm:ss} to {To.ToLocalTime():MM-dd HH:mm:ss}";
        return SeriesCapped ? $"{text} · first {ChartModel.MaxSeries} series shown" : text;
    }

    /// <summary>Tab-separated: a time column and one column per series.</summary>
    public string ToTsv()
    {
        var times = Series.SelectMany(s => s.Points).Select(p => p.Time).Distinct().Order().ToList();
        var lookup = Series.Select(s => s.Points.GroupBy(p => p.Time).ToDictionary(g => g.Key, g => g.Last().Value)).ToList();
        var lines = times.Select(t => string.Join('\t', [t.ToString("O", CultureInfo.InvariantCulture), .. lookup.Select(l => ChartModel.FormatValue(l.GetValueOrDefault(t)))]));
        return string.Join('\n', [string.Join('\t', ["time", .. Series.Select(s => s.Name)]), .. lines]) + "\n";
    }

    /// <summary>A date and time, ISO text, or seconds or milliseconds since 1970.</summary>
    public static DateTimeOffset? ParseTime(WorldValue value) => value switch
    {
        DateTimeValue t => t.Value,
        IntValue i => FromUnix(i.Value),
        DoubleValue d => FromUnix(d.Value),
        StringValue s when double.TryParse(s.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => FromUnix(number),
        StringValue s when DateTimeOffset.TryParse(s.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
        _ => null,
    };

    // Plain small numbers are not times: from 1973 on, in seconds up to year 5000, else milliseconds.
    private static DateTimeOffset? FromUnix(double number) =>
        number is >= 1e8 and < 1e11 ? DateTimeOffset.FromUnixTimeMilliseconds((long)(number * 1000))
        : number is >= 1e11 and < 2e14 ? DateTimeOffset.FromUnixTimeMilliseconds((long)number)
        : null;

    private static bool IsTime(DataResult result, int column)
    {
        for (var r = 0; r < result.RowCount; r++)
        {
            var value = result.GetValue(r, column);
            if (value.IsNull)
                continue;
            // Numbers are only taken for times when the column is named.
            return value is DateTimeValue || (value is StringValue s && !double.TryParse(s.Value, out _) && ParseTime(value) is not null);
        }
        return false;
    }
}
