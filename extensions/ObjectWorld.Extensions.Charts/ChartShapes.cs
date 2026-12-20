using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts;

/// <summary>What the scatter, bubble, histogram, gauge and stat kinds show (Spec 40.14). Each says why when it has nothing to draw.</summary>
public abstract class ShapeModel
{
    public string? Message { get; protected set; }
    public bool HasData => Message is null;
    public virtual string Footer() => "";
    public virtual string DefaultTitle => "";

    protected static List<double> Column(DataResult result, int column) =>
        [.. Enumerable.Range(0, result.RowCount).Select(r => ChartModel.Number(result.GetValue(r, column))).OfType<double>()];

    protected static int? Find(DataResult result, string name) =>
        string.IsNullOrWhiteSpace(name) ? null
        : result.Columns.Select((c, i) => (c, i)).FirstOrDefault(p => string.Equals(p.c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) is { c: not null } found ? found.i : null;

    /// <summary>The named column, or the first numeric one that isn't in <paramref name="skip"/>. Sets <see cref="Message"/> when there is none.</summary>
    protected int? NumericColumn(DataResult result, string name, params int?[] skip)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            if (Find(result, name) is { } named) return named;
            Message = $"No column named '{name.Trim()}'. Columns: {string.Join(", ", result.Columns.Select(c => c.Name))}.";
            return null;
        }
        for (var c = 0; c < result.Columns.Count; c++)
            if (!skip.Contains(c) && Column(result, c).Count > 0) return c;
        Message = "No numeric column to plot. Name one in 'yColumns'.";
        return null;
    }

    protected bool Start(DataResult? result)
    {
        if (result is null) { Message = "No data yet. Pick a query as this chart's source, then run it."; return false; }
        if (result.Columns.Count == 0) { Message = "The source returned no columns."; return false; }
        if (result.RowCount == 0) { Message = "The source returned no rows."; return false; }
        return true;
    }
}

public sealed class ScatterModel : ShapeModel
{
    public const int MaxPoints = 5000;

    public ScatterModel(DataResult? result, string xColumn, string yColumn, string sizeColumn, bool bubble)
    {
        Bubble = bubble;
        if (!Start(result)) return;
        var x = NumericColumn(result!, xColumn);
        if (x is null) return;
        var y = NumericColumn(result!, yColumn, x);
        if (y is null) return;
        int? size = null;
        if (bubble)
        {
            size = NumericColumn(result!, sizeColumn, x, y);
            if (size is null) return;
        }
        XName = result!.Columns[x.Value].Name;
        YName = result.Columns[y.Value].Name;
        SizeName = size is { } s ? result.Columns[s].Name : null;
        var points = new List<(double X, double Y, double Size)>();
        for (var r = 0; r < result.RowCount; r++)
        {
            if (ChartModel.Number(result.GetValue(r, x.Value)) is not { } px || ChartModel.Number(result.GetValue(r, y.Value)) is not { } py) continue;
            var ps = size is { } sc ? ChartModel.Number(result.GetValue(r, sc)) ?? 0 : 0;
            if (bubble && ps < 0) ps = 0;
            points.Add((px, py, ps));
        }
        Capped = points.Count > MaxPoints;
        Points = [.. points.Take(MaxPoints)];
        if (Points.Count == 0) { Message = "No row has numbers in both columns."; return; }
        XTicks = AxisTicks.Fit(Points.Min(p => p.X), Points.Max(p => p.X));
        YTicks = AxisTicks.Fit(Points.Min(p => p.Y), Points.Max(p => p.Y));
        MaxSize = Points.Max(p => p.Size);
    }

    public bool Bubble { get; }
    public string XName { get; } = "";
    public string YName { get; } = "";
    public string? SizeName { get; }
    public bool Capped { get; }
    public IReadOnlyList<(double X, double Y, double Size)> Points { get; } = [];
    public AxisTicks? XTicks { get; }
    public AxisTicks? YTicks { get; }
    public double MaxSize { get; }

    /// <summary>Bubble radius in pixels: the area follows the size, from 3 to <paramref name="max"/>.</summary>
    public double Radius(double size, double max = 18) =>
        !Bubble ? 4 : MaxSize <= 0 ? 3 : 3 + (max - 3) * Math.Sqrt(Math.Max(0, size) / MaxSize);

    public override string DefaultTitle => HasData ? $"{YName} by {XName}" : "";
    public override string Footer() => HasData ? $"{Points.Count} points" + (Capped ? $" · first {MaxPoints} shown" : "") : "";
}

public sealed class HistogramModel : ShapeModel
{
    public const int MaxBins = 100;

    public HistogramModel(DataResult? result, string column, int bins)
    {
        if (!Start(result)) return;
        var c = NumericColumn(result!, column);
        if (c is null) return;
        Name = result!.Columns[c.Value].Name;
        var values = Column(result, c.Value);
        if (values.Count == 0) { Message = "The column has no numbers."; return; }
        var count = Math.Clamp(bins <= 0 ? 10 : bins, 1, MaxBins);
        var low = values.Min();
        var high = values.Max();
        if (high - low < 1e-12) { low -= 0.5; high += 0.5; }
        Low = low;
        High = high;
        Width = (high - low) / count;
        var counts = new int[count];
        // Equal-width bins; the top edge belongs to the last bin.
        foreach (var v in values) counts[Math.Min(count - 1, (int)((v - low) / Width))]++;
        Counts = counts;
        Total = values.Count;
        Ticks = AxisTicks.Nice(0, counts.Max());
    }

    public string Name { get; } = "";
    public double Low { get; }
    public double High { get; }
    public double Width { get; }
    public int Total { get; }
    public IReadOnlyList<int> Counts { get; } = [];
    public AxisTicks? Ticks { get; }

    public double EdgeAt(int i) => Low + i * Width;
    public override string DefaultTitle => HasData ? $"{Name} distribution" : "";
    public override string Footer() => HasData ? $"{Total} values in {Counts.Count} bins" : "";
}

public sealed class GaugeModel : ShapeModel
{
    /// <summary>Bands as thresholds: "70,90" means below 70 is good, 70 to 90 is warning, above 90 is bad.</summary>
    public static IReadOnlyList<double> ParseBands(string text) =>
        [.. text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).Where(v => !double.IsNaN(v)).Order().Take(2)];

    public GaugeModel(DataResult? result, string column, double min, double max, string bands)
    {
        Min = min;
        Max = max;
        Bands = ParseBands(bands);
        if (max <= min) { Message = "The gauge needs 'max' above 'min'."; return; }
        if (!Start(result)) return;
        var c = NumericColumn(result!, column);
        if (c is null) return;
        Name = result!.Columns[c.Value].Name;
        var values = Column(result, c.Value);
        if (values.Count == 0) { Message = "The column has no numbers."; return; }
        Value = values[^1];
    }

    public string Name { get; } = "";
    public double Min { get; }
    public double Max { get; }
    public double Value { get; }
    public IReadOnlyList<double> Bands { get; }

    /// <summary>Where the value sits from 0 to 1; a value outside the range is clipped to the ends.</summary>
    public double Fraction => Math.Clamp((Value - Min) / (Max - Min), 0, 1);
    public bool Clipped => Value < Min || Value > Max;

    /// <summary>0 good, 1 warning, 2 bad.</summary>
    public int Band => Bands.Count == 0 ? 0 : Value >= Bands[^1] ? (Bands.Count == 2 ? 2 : 1) : Bands.Count == 2 && Value >= Bands[0] ? 1 : 0;
    public override string DefaultTitle => HasData ? Name : "";
    public override string Footer() => HasData ? $"{ChartModel.FormatValue(Min)} to {ChartModel.FormatValue(Max)}" + (Clipped ? " · value outside the range" : "") : "";
}

public sealed class StatModel : ShapeModel
{
    public StatModel(DataResult? result, string column)
    {
        if (!Start(result)) return;
        var c = NumericColumn(result!, column);
        if (c is null) return;
        Name = result!.Columns[c.Value].Name;
        var values = Column(result, c.Value);
        if (values.Count == 0) { Message = "The column has no numbers."; return; }
        Value = values[^1];
        if (values.Count > 1) Previous = values[^2];
    }

    public string Name { get; } = "";
    public double Value { get; }
    public double? Previous { get; }

    /// <summary>The change from the row before, or null with one row.</summary>
    public double? Change => Previous is { } p ? Value - p : null;
    public string Trend => Change is not { } d ? "" : d == 0 ? "no change" : (d > 0 ? "▲ " : "▼ ") + ChartModel.FormatValue(Math.Abs(d)) +
        (Previous is { } p && p != 0 ? $" ({Math.Abs(d / p):P0})" : "");
    public override string DefaultTitle => HasData ? Name : "";
}

/// <summary>Draws the scatter, bubble, histogram, gauge and stat models by hand.</summary>
public sealed class ShapePlot : Control
{
    private const double FontSize = 11;
    public ShapeModel Model { get; private set; } = new ScatterModel(null, "", "", "", false);

    public void Show(ShapeModel model)
    {
        Model = model;
        InvalidateVisual();
    }

    private static FormattedText Text(string text, IBrush brush, double size = FontSize, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Typeface.Default.FontFamily, FontStyle.Normal, weight), size, brush);

    public static IBrush BandBrush(int band) => band switch { 2 => ChartPalette.Series(7), 1 => ChartPalette.Series(3), _ => ChartPalette.Series(2) };

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (!Model.HasData || bounds.Width < 40 || bounds.Height < 40) return;
        switch (Model)
        {
            case ScatterModel scatter: DrawScatter(context, bounds, scatter); break;
            case HistogramModel histogram: DrawHistogram(context, bounds, histogram); break;
            case GaugeModel gauge: DrawGauge(context, bounds, gauge); break;
            case StatModel stat: DrawStat(context, bounds, stat); break;
        }
    }

    private static Rect PlotArea(Rect bounds, double left) => new(left, 6, Math.Max(10, bounds.Width - left - 10), Math.Max(10, bounds.Height - FontSize - 16));

    private static void DrawAxisLines(DrawingContext context, Rect plot, AxisTicks xt, AxisTicks yt, Func<double, double> sx, Func<double, double> sy, bool xLabels)
    {
        var grid = new Pen(ChartPalette.Gridline, 1);
        foreach (var v in yt.Values())
        {
            var y = Math.Round(sy(v)) + 0.5;
            context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Text(ChartModel.Compact(v), ChartPalette.Muted);
            context.DrawText(t, new Point(plot.Left - 6 - t.Width, y - t.Height / 2));
        }
        if (!xLabels) return;
        foreach (var v in xt.Values())
        {
            var x = Math.Round(sx(v)) + 0.5;
            context.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var t = Text(ChartModel.Compact(v), ChartPalette.Muted);
            context.DrawText(t, new Point(x - t.Width / 2, plot.Bottom + 4));
        }
    }

    private static void DrawScatter(DrawingContext context, Rect bounds, ScatterModel m)
    {
        var xt = m.XTicks!;
        var yt = m.YTicks!;
        var left = yt.Values().Max(v => Text(ChartModel.Compact(v), ChartPalette.Muted).Width) + 10;
        var plot = PlotArea(bounds, left);
        double Sx(double v) => plot.Left + (v - xt.Min) / (xt.Max - xt.Min) * plot.Width;
        double Sy(double v) => plot.Bottom - (v - yt.Min) / (yt.Max - yt.Min) * plot.Height;
        DrawAxisLines(context, plot, xt, yt, Sx, Sy, true);
        var fill = new SolidColorBrush(((SolidColorBrush)ChartPalette.Series(0)).Color, 0.65);
        foreach (var p in m.Points)
            context.DrawEllipse(fill, new Pen(ChartPalette.Series(0), 1), new Point(Sx(p.X), Sy(p.Y)), m.Radius(p.Size), m.Radius(p.Size));
    }

    private static void DrawHistogram(DrawingContext context, Rect bounds, HistogramModel m)
    {
        var yt = m.Ticks!;
        var left = yt.Values().Max(v => Text(ChartModel.Compact(v), ChartPalette.Muted).Width) + 10;
        var plot = PlotArea(bounds, left);
        double Sy(double v) => plot.Bottom - (v - yt.Min) / (yt.Max - yt.Min) * plot.Height;
        DrawAxisLines(context, plot, yt, yt, v => v, Sy, false);
        var band = plot.Width / m.Counts.Count;
        for (var i = 0; i < m.Counts.Count; i++)
        {
            if (m.Counts[i] == 0) continue;
            var top = Sy(m.Counts[i]);
            context.DrawRectangle(ChartPalette.Series(0), null, new Rect(plot.Left + i * band + 1, top, Math.Max(1, band - 2), plot.Bottom - top));
        }
        var first = Text(ChartModel.Compact(m.Low), ChartPalette.Muted);
        var last = Text(ChartModel.Compact(m.High), ChartPalette.Muted);
        context.DrawText(first, new Point(plot.Left, plot.Bottom + 4));
        context.DrawText(last, new Point(plot.Right - last.Width, plot.Bottom + 4));
    }

    private static Point OnArc(Point centre, double radius, double degrees) =>
        new(centre.X + radius * Math.Cos(degrees * Math.PI / 180), centre.Y - radius * Math.Sin(degrees * Math.PI / 180));

    /// <summary>An arc stroke from <paramref name="from"/> to <paramref name="to"/> degrees, clockwise from the left (180 degrees) over the top to the right (0).</summary>
    private static void Arc(DrawingContext context, IBrush brush, Point centre, double radius, double from, double to, double thickness)
    {
        if (from <= to) return;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(OnArc(centre, radius, from), false);
            g.ArcTo(OnArc(centre, radius, to), new Size(radius, radius), 0, from - to > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, thickness, lineCap: PenLineCap.Flat), geometry);
    }

    private static void DrawGauge(DrawingContext context, Rect bounds, GaugeModel m)
    {
        var radius = Math.Max(10, Math.Min(bounds.Width / 2 - 14, bounds.Height - 40));
        var centre = new Point(bounds.Width / 2, Math.Min(bounds.Height - 24, radius + 14));
        var thickness = Math.Max(6, radius / 5);
        Arc(context, ChartPalette.Gridline, centre, radius, 180, 0.01, thickness);
        var end = 180 - 180 * m.Fraction;
        Arc(context, BandBrush(m.Band), centre, radius, 180, Math.Max(0.01, end), thickness);
        var value = Text(ChartModel.FormatValue(m.Value), ChartPalette.Primary, Math.Max(14, radius / 2.2), FontWeight.SemiBold);
        context.DrawText(value, new Point(centre.X - value.Width / 2, centre.Y - value.Height - 2));
        var lo = Text(ChartModel.Compact(m.Min), ChartPalette.Muted);
        var hi = Text(ChartModel.Compact(m.Max), ChartPalette.Muted);
        context.DrawText(lo, new Point(centre.X - radius - lo.Width / 2, centre.Y + 4));
        context.DrawText(hi, new Point(centre.X + radius - hi.Width / 2, centre.Y + 4));
    }

    private static void DrawStat(DrawingContext context, Rect bounds, StatModel m)
    {
        var size = Math.Clamp(Math.Min(bounds.Height * 0.5, bounds.Width / 5), 20, 72);
        var value = Text(ChartModel.FormatValue(m.Value), ChartPalette.Primary, size, FontWeight.SemiBold);
        var y = (bounds.Height - value.Height - (m.Change is null ? 0 : 20)) / 2;
        context.DrawText(value, new Point((bounds.Width - value.Width) / 2, Math.Max(0, y)));
        if (m.Change is { } change)
        {
            var brush = change == 0 ? ChartPalette.Muted : change > 0 ? ChartPalette.Series(2) : ChartPalette.Series(7);
            var trend = Text(m.Trend, brush, 13);
            context.DrawText(trend, new Point((bounds.Width - trend.Width) / 2, Math.Max(0, y) + value.Height + 4));
        }
    }
}
