using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ObjectWorld.Extensions.Charts;

/// <summary>
/// Draws a <see cref="ChartModel"/>: one value axis from zero, recessive hairline grid, thin marks.
/// Hovering a category shows its values in a tooltip; clicking reports it through <see cref="CategoryClicked"/>.
/// </summary>
public sealed class ChartPlot : Control
{
    private const double FontSize = 11;
    private const double MaxBarThickness = 24;
    private const double BarGap = 2;
    private const double EndRadius = 4;
    private const double MarkerRadius = 4;
    private const int MaxMarkers = 60;

    private ChartModel _model = new(null, "", "", ChartAggregate.None);
    private ChartKind _kind = ChartKind.Column;
    private int? _hover;
    private Rect _plot;

    public event Action<int>? CategoryClicked;

    /// <summary>Spec 40.15: write each bar's value at its end (column and bar charts; skipped when the bars are too thin to carry a label).</summary>
    public bool ShowValues { get; set; }

    public ChartModel Model => _model;
    public ChartKind Kind => _kind;

    /// <summary>The hovered category, or null.</summary>
    public int? Hovered => _hover;

    public void Show(ChartModel model, ChartKind kind)
    {
        _model = model;
        _kind = kind;
        _hover = null;
        ToolTip.SetTip(this, null);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (Round && _model.HasData && bounds.Width >= 40 && bounds.Height >= 40)
        {
            DrawSlices(context, bounds);
            return;
        }
        if (!_model.HasData || _model.Ticks is not { } ticks || bounds.Width < 40 || bounds.Height < 40)
            return;

        var tickLabels = ticks.Values().Select(v => (Value: v, Text: Text(ChartModel.Compact(v), ChartPalette.Muted))).ToList();
        var categoryLabels = _model.Categories.Select(c => Text(Shorten(c), ChartPalette.Muted)).ToList();
        if (Horizontal)
        {
            var labelWidth = Math.Min(140, categoryLabels.Max(l => l.Width)) + 8;
            _plot = new Rect(labelWidth, 4, Math.Max(10, bounds.Width - labelWidth - 12), Math.Max(10, bounds.Height - FontSize - 12));
        }
        else
        {
            var labelWidth = tickLabels.Max(l => l.Text.Width) + 8;
            _plot = new Rect(labelWidth, 6, Math.Max(10, bounds.Width - labelWidth - 8), Math.Max(10, bounds.Height - FontSize - 16));
        }

        DrawGrid(context, ticks, tickLabels);
        DrawCategoryLabels(context, categoryLabels);
        if (_hover is { } hovered)
            context.FillRectangle(ChartPalette.HoverWash, Band(hovered));
        if (_kind == ChartKind.StackedArea)
            DrawStackedAreas(context);
        else if (_kind is ChartKind.Line or ChartKind.Area)
            DrawLines(context);
        else if (Stacked)
            DrawStacked(context);
        else
            DrawBars(context);
    }

    // ---- Geometry ----

    private bool Horizontal => _kind is ChartKind.Bar or ChartKind.StackedBar;
    private bool Round => _kind is ChartKind.Pie or ChartKind.Donut;
    private bool Stacked => _kind is ChartKind.StackedColumn or ChartKind.StackedBar;
    private bool Filled => _kind is ChartKind.Area or ChartKind.StackedArea;

    private int Count => _model.Categories.Count;
    private double BandSize => (Horizontal ? _plot.Height : _plot.Width) / Count;

    /// <summary>Screen position along the value axis.</summary>
    private double ValueAt(double value)
    {
        var t = _model.Ticks!;
        var f = (value - t.Min) / (t.Max - t.Min);
        return Horizontal ? _plot.Left + f * _plot.Width : _plot.Bottom - f * _plot.Height;
    }

    /// <summary>Center of a category along the category axis.</summary>
    private double CategoryCenter(int index) =>
        Horizontal ? _plot.Top + (index + 0.5) * BandSize : _plot.Left + (index + 0.5) * BandSize;

    private Rect Band(int index) => Horizontal
        ? new Rect(_plot.Left, _plot.Top + index * BandSize, _plot.Width, BandSize)
        : new Rect(_plot.Left + index * BandSize, _plot.Top, BandSize, _plot.Height);

    // ---- Drawing ----

    private void DrawGrid(DrawingContext context, AxisTicks ticks, List<(double Value, FormattedText Text)> labels)
    {
        var grid = new Pen(ChartPalette.Gridline, 1);
        var baseline = new Pen(ChartPalette.Baseline, 1);
        foreach (var (value, text) in labels)
        {
            var at = Math.Round(ValueAt(value)) + 0.5; // crisp hairlines
            var pen = Math.Abs(value) < ticks.Step / 1e6 ? baseline : grid;
            if (Horizontal)
            {
                context.DrawLine(pen, new Point(at, _plot.Top), new Point(at, _plot.Bottom));
                context.DrawText(text, new Point(at - text.Width / 2, _plot.Bottom + 4));
            }
            else
            {
                context.DrawLine(pen, new Point(_plot.Left, at), new Point(_plot.Right, at));
                context.DrawText(text, new Point(_plot.Left - 6 - text.Width, at - text.Height / 2));
            }
        }
    }

    /// <summary>Labels every n-th category so neighbors never overlap.</summary>
    private void DrawCategoryLabels(DrawingContext context, List<FormattedText> labels)
    {
        var size = Horizontal ? FontSize + 4 : labels.Max(l => l.Width) + 8;
        var every = Math.Max(1, (int)Math.Ceiling(size / BandSize));
        for (var i = 0; i < labels.Count; i += every)
        {
            var label = labels[i];
            var center = CategoryCenter(i);
            var at = Horizontal
                ? new Point(_plot.Left - 8 - label.Width, center - label.Height / 2)
                : new Point(center - label.Width / 2, _plot.Bottom + 4);
            context.DrawText(label, at);
        }
    }

    private void DrawBars(DrawingContext context)
    {
        var series = _model.Series;
        var thickness = Math.Clamp((BandSize * 0.8 - BarGap * (series.Count - 1)) / series.Count, 1, MaxBarThickness);
        var group = series.Count * thickness + (series.Count - 1) * BarGap;
        var zero = ValueAt(0);
        for (var i = 0; i < Count; i++)
        {
            var start = CategoryCenter(i) - group / 2;
            for (var s = 0; s < series.Count; s++)
            {
                if (series[s].Values[i] is not { } value || Math.Abs(ValueAt(value) - zero) < 0.5)
                    continue;
                var offset = start + s * (thickness + BarGap);
                var end = ValueAt(value);
                context.DrawGeometry(ChartPalette.Series(s), null, BarGeometry(offset, thickness, zero, end));
                if (ShowValues && thickness >= 8)
                {
                    var label = Text(ChartModel.Compact(value), ChartPalette.Secondary);
                    var above = value >= 0;
                    context.DrawText(label, Horizontal
                        ? new Point(above ? end + 3 : end - 3 - label.Width, offset + (thickness - label.Height) / 2)
                        : new Point(offset + (thickness - label.Width) / 2, above ? end - label.Height - 1 : end + 1));
                }
            }
        }
    }

    /// <summary>A bar from the baseline to its value: square at the baseline, 4px rounded at the data end.</summary>
    private Geometry BarGeometry(double offset, double thickness, double zero, double end)
    {
        var length = Math.Abs(end - zero);
        var r = Math.Min(EndRadius, Math.Min(thickness / 2, length));
        var sign = Math.Sign(end - zero);
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        if (Horizontal)
        {
            // Horizontal: from x = zero to x = end, between y = offset and offset + thickness.
            var top = offset;
            var bottom = offset + thickness;
            g.BeginFigure(new Point(zero, top), true);
            g.LineTo(new Point(end - sign * r, top));
            g.ArcTo(new Point(end, top + r), new Size(r, r), 0, false, sign > 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            g.LineTo(new Point(end, bottom - r));
            g.ArcTo(new Point(end - sign * r, bottom), new Size(r, r), 0, false, sign > 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            g.LineTo(new Point(zero, bottom));
        }
        else
        {
            // Vertical: from y = zero to y = end, between x = offset and offset + thickness. Up is negative y.
            var left = offset;
            var right = offset + thickness;
            g.BeginFigure(new Point(left, zero), true);
            g.LineTo(new Point(left, end - sign * r));
            g.ArcTo(new Point(left + r, end), new Size(r, r), 0, false, sign < 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            g.LineTo(new Point(right - r, end));
            g.ArcTo(new Point(right, end - sign * r), new Size(r, r), 0, false, sign < 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            g.LineTo(new Point(right, zero));
        }
        g.EndFigure(true);
        return geometry;
    }

    private void DrawLines(DrawingContext context)
    {
        var markers = Count <= MaxMarkers;
        var ring = new Pen(ChartPalette.Surface, 2);
        for (var s = 0; s < _model.Series.Count; s++)
        {
            var values = _model.Series[s].Values;
            var pen = new Pen(ChartPalette.Series(s), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            if (_kind == ChartKind.Area)
                FillArea(context, s, values);
            Point? previous = null;
            for (var i = 0; i < Count; i++)
            {
                // A missing value breaks the line rather than inventing a point.
                if (values[i] is not { } value)
                {
                    previous = null;
                    continue;
                }
                var point = new Point(CategoryCenter(i), ValueAt(value));
                if (previous is { } p)
                    context.DrawLine(pen, p, point);
                previous = point;
            }
            if (!markers)
                continue;
            for (var i = 0; i < Count; i++)
            {
                if (values[i] is { } value)
                    context.DrawEllipse(ChartPalette.Series(s), ring, new Point(CategoryCenter(i), ValueAt(value)), MarkerRadius, MarkerRadius);
            }
        }
    }


    private void FillArea(DrawingContext context, int series, IReadOnlyList<double?> values)
    {
        var fill = Translucent(ChartPalette.Series(series), 0x59);
        var zero = ValueAt(0);
        var start = -1;
        for (var i = 0; i <= Count; i++)
        {
            var has = i < Count && values[i] is not null;
            if (has && start < 0)
                start = i;
            if ((!has || i == Count) && start >= 0)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(CategoryCenter(start), zero), true);
                    for (var j = start; j < i; j++)
                        g.LineTo(new Point(CategoryCenter(j), ValueAt(values[j]!.Value)));
                    g.LineTo(new Point(CategoryCenter(i - 1), zero));
                    g.EndFigure(true);
                }
                context.DrawGeometry(fill, null, geometry);
                start = -1;
            }
        }
    }

    private static IBrush Translucent(IBrush brush, byte alpha) =>
        brush is ISolidColorBrush solid ? new SolidColorBrush(Color.FromArgb(alpha, solid.Color.R, solid.Color.G, solid.Color.B)) : brush;

    /// <summary>Layers: positive values stack up from zero, negative ones down.</summary>
    private (double Low, double High)[][] Layers()
    {
        var result = new (double, double)[Count][];
        for (var i = 0; i < Count; i++)
        {
            double up = 0, down = 0;
            result[i] = new (double, double)[_model.Series.Count];
            for (var s = 0; s < _model.Series.Count; s++)
            {
                var v = _model.Series[s].Values[i] ?? 0;
                result[i][s] = v >= 0 ? (up, up += v) : (down += v, down - v);
            }
        }
        return result;
    }

    private void DrawStacked(DrawingContext context)
    {
        var layers = Layers();
        var thickness = Math.Clamp(BandSize * 0.6, 1, 48);
        for (var i = 0; i < Count; i++)
        {
            for (var s = 0; s < _model.Series.Count; s++)
            {
                var (low, high) = layers[i][s];
                if (high - low == 0)
                    continue;
                var a = ValueAt(low);
                var b = ValueAt(high);
                var rect = Horizontal
                    ? new Rect(Math.Min(a, b), CategoryCenter(i) - thickness / 2, Math.Abs(b - a), thickness)
                    : new Rect(CategoryCenter(i) - thickness / 2, Math.Min(a, b), thickness, Math.Abs(b - a));
                context.DrawRectangle(ChartPalette.Series(s), new Pen(ChartPalette.Surface, 1), rect);
            }
        }
    }

    private void DrawStackedAreas(DrawingContext context)
    {
        var layers = Layers();
        for (var s = _model.Series.Count - 1; s >= 0; s--)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(CategoryCenter(0), ValueAt(layers[0][s].Low)), true);
                for (var i = 0; i < Count; i++)
                    g.LineTo(new Point(CategoryCenter(i), ValueAt(layers[i][s].High)));
                for (var i = Count - 1; i >= 0; i--)
                    g.LineTo(new Point(CategoryCenter(i), ValueAt(layers[i][s].Low)));
                g.EndFigure(true);
            }
            context.DrawGeometry(ChartPalette.Series(s), new Pen(ChartPalette.Surface, 1), geometry);
        }
    }

    // ---- Pie and donut ----

    private Point _center;
    private double _radius;

    private double Total => _model.Series[0].Values.OfType<double>().Sum();

    private void DrawSlices(DrawingContext context, Rect bounds)
    {
        _radius = Math.Max(10, Math.Min(bounds.Width, bounds.Height) / 2 - 6);
        _center = new Point(bounds.Width / 2, bounds.Height / 2);
        var hole = _kind == ChartKind.Donut ? _radius * 0.55 : 0;
        var values = _model.Series[0].Values;
        var total = Total;
        var angle = -Math.PI / 2;
        for (var i = 0; i < Count; i++)
        {
            var value = values[i] ?? 0;
            if (value <= 0)
                continue;
            var sweep = value / total * 2 * Math.PI;
            var brush = ChartPalette.Series(i);
            if (sweep >= 2 * Math.PI - 1e-9)
            {
                context.DrawEllipse(brush, null, _center, _radius, _radius);
                if (hole > 0)
                    context.DrawEllipse(ChartPalette.Surface, null, _center, hole, hole);
            }
            else
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    var end = angle + sweep;
                    var large = sweep > Math.PI;
                    g.BeginFigure(PointAt(hole, angle), true);
                    g.LineTo(PointAt(_radius, angle));
                    g.ArcTo(PointAt(_radius, end), new Size(_radius, _radius), 0, large, SweepDirection.Clockwise);
                    g.LineTo(PointAt(hole, end));
                    if (hole > 0)
                        g.ArcTo(PointAt(hole, angle), new Size(hole, hole), 0, large, SweepDirection.CounterClockwise);
                    g.EndFigure(true);
                }
                context.DrawGeometry(brush, new Pen(ChartPalette.Surface, 1.5), geometry);
            }
            // Percent labels on slices big enough to hold one, so colour is never the only mark.
            if (value / total >= 0.06)
            {
                var label = Text($"{value / total:P0}", Brushes.White);
                var at = PointAt((_radius + hole) / 2, angle + sweep / 2);
                context.DrawText(label, new Point(at.X - label.Width / 2, at.Y - label.Height / 2));
            }
            angle += sweep;
        }
    }

    private Point PointAt(double radius, double angle) => new(_center.X + radius * Math.Cos(angle), _center.Y + radius * Math.Sin(angle));

    private int? SliceAt(Point point)
    {
        var dx = point.X - _center.X;
        var dy = point.Y - _center.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var hole = _kind == ChartKind.Donut ? _radius * 0.55 : 0;
        if (distance > _radius || distance < hole || _radius <= 0)
            return null;
        var turn = Math.Atan2(dy, dx) + Math.PI / 2;
        if (turn < 0)
            turn += 2 * Math.PI;
        var values = _model.Series[0].Values;
        var total = Total;
        var angle = 0.0;
        for (var i = 0; i < Count; i++)
        {
            angle += Math.Max(0, values[i] ?? 0) / total * 2 * Math.PI;
            if (turn <= angle)
                return i;
        }
        return Count - 1;
    }

    private static FormattedText Text(string text, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, FontSize, brush);

    private static string Shorten(string text) => text.Length <= 18 ? text : text[..17] + "…";

    // ---- Hover and click ----

    /// <summary>The category under a point in this control, or null outside the plot.</summary>
    public int? CategoryAt(Point point)
    {
        if (Round)
            return _model.HasData && Count > 0 ? SliceAt(point) : null;
        if (!_model.HasData || Count == 0 || !_plot.Contains(point))
            return null;
        var along = Horizontal ? point.Y - _plot.Top : point.X - _plot.Left;
        return Math.Clamp((int)(along / BandSize), 0, Count - 1);
    }

    /// <summary>What the tooltip shows for a category: its label, then each series' value.</summary>
    public string Describe(int index) => Round
        ? $"{_model.Categories[index]}\n{ChartModel.FormatValue(_model.Series[0].Values[index])} ({(_model.Series[0].Values[index] ?? 0) / Total:P1})"
        : string.Join("\n", [_model.Categories[index], .. _model.Series.Select(s => $"{s.Name}: {(s.Values[index] is null ? "no value" : ChartModel.FormatValue(s.Values[index]))}")]);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHover(CategoryAt(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (CategoryAt(e.GetPosition(this)) is { } index)
        {
            CategoryClicked?.Invoke(index);
            e.Handled = true;
        }
    }

    private void SetHover(int? index)
    {
        if (index == _hover)
            return;
        _hover = index;
        ToolTip.SetTip(this, index is { } i ? Describe(i) : null);
        ToolTip.SetIsOpen(this, index is not null);
        InvalidateVisual();
    }
}

/// <summary>
/// The validated categorical palette (light mode, white surface) and chart ink. Hues are assigned in
/// this fixed order and never cycled; that order is what keeps neighbors distinguishable with color
/// vision deficiency. Text never uses a series color.
/// </summary>
public static class ChartPalette
{
    private static readonly IBrush[] SeriesBrushes =
    [
        Brush("#2a78d6"), Brush("#eb6834"), Brush("#1baf7a"), Brush("#eda100"),
        Brush("#e87ba4"), Brush("#008300"), Brush("#6250d6"), Brush("#e34948"),
    ];

    public static IBrush Surface { get; } = Brushes.White;
    public static IBrush Primary { get; } = Brush("#0b0b0b");
    public static IBrush Secondary { get; } = Brush("#52514e");
    public static IBrush Muted { get; } = Brush("#898781");
    public static IBrush Gridline { get; } = Brush("#e1e0d9");
    public static IBrush Baseline { get; } = Brush("#c3c2b7");
    public static IBrush HoverWash { get; } = new SolidColorBrush(Color.FromArgb(0x0d, 0x0b, 0x0b, 0x0b));

    public static IBrush Series(int index) => SeriesBrushes[index % SeriesBrushes.Length];

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
