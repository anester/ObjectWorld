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
        if (!_model.HasData || _model.Ticks is not { } ticks || bounds.Width < 40 || bounds.Height < 40)
            return;

        var tickLabels = ticks.Values().Select(v => (Value: v, Text: Text(ChartModel.Compact(v), ChartPalette.Muted))).ToList();
        var categoryLabels = _model.Categories.Select(c => Text(Shorten(c), ChartPalette.Muted)).ToList();
        if (_kind == ChartKind.Bar)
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
        if (_kind == ChartKind.Line)
            DrawLines(context);
        else
            DrawBars(context);
    }

    // ---- Geometry ----

    private int Count => _model.Categories.Count;
    private double BandSize => (_kind == ChartKind.Bar ? _plot.Height : _plot.Width) / Count;

    /// <summary>Screen position along the value axis.</summary>
    private double ValueAt(double value)
    {
        var t = _model.Ticks!;
        var f = (value - t.Min) / (t.Max - t.Min);
        return _kind == ChartKind.Bar ? _plot.Left + f * _plot.Width : _plot.Bottom - f * _plot.Height;
    }

    /// <summary>Center of a category along the category axis.</summary>
    private double CategoryCenter(int index) =>
        _kind == ChartKind.Bar ? _plot.Top + (index + 0.5) * BandSize : _plot.Left + (index + 0.5) * BandSize;

    private Rect Band(int index) => _kind == ChartKind.Bar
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
            if (_kind == ChartKind.Bar)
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
        var size = _kind == ChartKind.Bar ? FontSize + 4 : labels.Max(l => l.Width) + 8;
        var every = Math.Max(1, (int)Math.Ceiling(size / BandSize));
        for (var i = 0; i < labels.Count; i += every)
        {
            var label = labels[i];
            var center = CategoryCenter(i);
            var at = _kind == ChartKind.Bar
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
        if (_kind == ChartKind.Bar)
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

    private static FormattedText Text(string text, IBrush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, FontSize, brush);

    private static string Shorten(string text) => text.Length <= 18 ? text : text[..17] + "…";

    // ---- Hover and click ----

    /// <summary>The category under a point in this control, or null outside the plot.</summary>
    public int? CategoryAt(Point point)
    {
        if (!_model.HasData || Count == 0 || !_plot.Contains(point))
            return null;
        var along = _kind == ChartKind.Bar ? point.Y - _plot.Top : point.X - _plot.Left;
        return Math.Clamp((int)(along / BandSize), 0, Count - 1);
    }

    /// <summary>What the tooltip shows for a category: its label, then each series' value.</summary>
    public string Describe(int index) =>
        string.Join("\n", [_model.Categories[index], .. _model.Series.Select(s => $"{s.Name}: {(s.Values[index] is null ? "no value" : ChartModel.FormatValue(s.Values[index]))}")]);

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
