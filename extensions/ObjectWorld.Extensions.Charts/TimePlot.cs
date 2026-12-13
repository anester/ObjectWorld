using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ObjectWorld.Extensions.Charts;

/// <summary>Draws a <see cref="TimeChartModel"/>: lines over a time axis, with hover values.</summary>
public sealed class TimePlot : Control
{
    private const double FontSize = 11;
    private const int MaxMarkers = 60;

    private TimeChartModel _model = new(null, "", "", "", "");
    private Rect _plot;
    private DateTimeOffset? _hover;

    public event Action<DateTimeOffset>? TimeClicked;

    public TimeChartModel Model => _model;

    public void Show(TimeChartModel model)
    {
        _model = model;
        _hover = null;
        ToolTip.SetTip(this, null);
        InvalidateVisual();
    }

    private double X(DateTimeOffset time) => _plot.Left + (time - _model.From) / (_model.To - _model.From) * _plot.Width;

    private double Y(double value)
    {
        var ticks = _model.Ticks!;
        return _plot.Bottom - (value - ticks.Min) / (ticks.Max - ticks.Min) * _plot.Height;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (!_model.HasData || _model.Ticks is not { } ticks || bounds.Width < 40 || bounds.Height < 40)
            return;
        // So the whole area takes the pointer, not only the lines.
        context.FillRectangle(Brushes.Transparent, bounds);

        var labels = ticks.Values().Select(v => (Value: v, Text: Text(ChartModel.Compact(v)))).ToList();
        var labelWidth = labels.Max(l => l.Text.Width) + 8;
        _plot = new Rect(labelWidth, 6, Math.Max(10, bounds.Width - labelWidth - 24), Math.Max(10, bounds.Height - FontSize - 16));

        var grid = new Pen(ChartPalette.Gridline, 1);
        foreach (var (value, text) in labels)
        {
            var y = Math.Round(Y(value)) + 0.5;
            context.DrawLine(Math.Abs(value) < ticks.Step / 1e6 ? new Pen(ChartPalette.Baseline, 1) : grid, new Point(_plot.Left, y), new Point(_plot.Right, y));
            context.DrawText(text, new Point(_plot.Left - 6 - text.Width, y - text.Height / 2));
        }
        var (times, format) = _model.TimeTicks(Math.Max(2, (int)(_plot.Width / 80)));
        foreach (var time in times)
        {
            var x = Math.Round(X(time)) + 0.5;
            context.DrawLine(grid, new Point(x, _plot.Top), new Point(x, _plot.Bottom));
            var text = Text(time.ToLocalTime().ToString(format, CultureInfo.CurrentCulture));
            context.DrawText(text, new Point(x - text.Width / 2, _plot.Bottom + 4));
        }
        if (_hover is { } hover)
            context.DrawLine(new Pen(ChartPalette.Secondary, 1), new Point(X(hover), _plot.Top), new Point(X(hover), _plot.Bottom));

        for (var s = 0; s < _model.Series.Count; s++)
        {
            var points = _model.Series[s].Points;
            var pen = new Pen(ChartPalette.Series(s), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                var open = false;
                foreach (var point in points)
                {
                    // A missing value breaks the line rather than inventing a point.
                    if (point.Value is not { } value)
                    {
                        open = false;
                        continue;
                    }
                    var at = new Point(X(point.Time), Y(value));
                    if (open)
                        g.LineTo(at);
                    else
                        g.BeginFigure(at, false);
                    open = true;
                }
            }
            context.DrawGeometry(null, pen, geometry);
            if (points.Count > MaxMarkers)
                continue;
            foreach (var point in points)
            {
                if (point.Value is { } value)
                    context.DrawEllipse(ChartPalette.Series(s), null, new Point(X(point.Time), Y(value)), 2.5, 2.5);
            }
        }
    }

    private static FormattedText Text(string text) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, FontSize, ChartPalette.Muted);

    /// <summary>The time of the data nearest to a point in this control, or null outside the plot.</summary>
    public DateTimeOffset? TimeAt(Point point) =>
        _model.HasData && _plot.Width > 0 && _plot.Contains(point)
            ? _model.Nearest(_model.From + (_model.To - _model.From) * ((point.X - _plot.Left) / _plot.Width))
            : null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHover(TimeAt(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (TimeAt(e.GetPosition(this)) is { } time)
        {
            TimeClicked?.Invoke(time);
            e.Handled = true;
        }
    }

    private void SetHover(DateTimeOffset? time)
    {
        if (time == _hover)
            return;
        _hover = time;
        ToolTip.SetTip(this, time is { } t ? _model.Describe(t) : null);
        ToolTip.SetIsOpen(this, time is not null);
        InvalidateVisual();
    }
}
