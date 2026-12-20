using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Charts;

/// <summary>
/// A chart over any data source: title, a legend when there are two or more series, the plot and a
/// footer. In interact mode, hover shows values, clicking raises <c>PointSelected</c> with the
/// category and its values, and Ctrl+C copies the plotted data as tab-separated text.
/// </summary>
public sealed class ChartView : ObjectView
{
    private static readonly IBrush FrameBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));

    private readonly DataSourceBinding _binding;
    private readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = ChartPalette.Primary, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly WrapPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ChartPlot _plot = new() { Focusable = true };
    private readonly TimePlot _time = new() { Focusable = true, IsVisible = false };
    private readonly ShapePlot _shape = new() { Focusable = true, IsVisible = false };
    private readonly TextBlock _message = new()
    {
        Foreground = ChartPalette.Secondary,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        Margin = new Thickness(16),
    };
    private readonly TextBlock _footer = new() { FontSize = 11, Foreground = ChartPalette.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Grid _body;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;

    public ChartView(IRenderContext context, ObjectId id) : base(context, id)
    {
        var header = new StackPanel { Children = { _title, _legend } };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        _body = new Grid { Children = { _plot, _time, _shape, _message } };
        SetContent(new Border
        {
            Background = ChartPalette.Surface,
            BorderBrush = FrameBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8),
            Child = new DockPanel { Children = { header, _footer, _body } },
        });

        _plot.CategoryClicked += index => { _plot.Focus(); SelectCategory(index); };
        _plot.KeyDown += OnKeyDown;
        _time.TimeClicked += at => { _time.Focus(); SelectTime(at); };
        _time.KeyDown += OnKeyDown;
        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            Rebuild();
        });
    }

    protected override Control InteractiveContent => _body;

    public ChartModel Model => _plot.Model;
    public ChartKind Kind => _time.IsVisible ? ChartKind.Time : _shape.IsVisible ? _shapeKind : _plot.Kind;

    private ChartKind _shapeKind;

    /// <summary>What a scatter, bubble, histogram, gauge or stat chart shows; null for the other kinds.</summary>
    public ShapeModel? ShapeModel => _shape.IsVisible ? _shape.Model : null;

    /// <summary>What a time chart shows.</summary>
    public TimeChartModel TimeModel => _time.Model;
    public string TitleText => _title.Text ?? "";
    public string MessageText => _message.IsVisible ? _message.Text ?? "" : "";
    public string FooterText => _footer.Text ?? "";
    public IReadOnlyList<string> LegendEntries => [.. _legend.Children.OfType<StackPanel>().Select(p => p.Children.OfType<TextBlock>().Single().Text ?? "")];

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _binding.Update(snapshot); // calls Rebuild when the source changes
        Rebuild();
    }

    private void Rebuild()
    {
        if (_snapshot is not { } s)
            return;
        var kind = ChartsExtension.ParseKind(s.GetProperty("kind").AsString());
        var time = kind == ChartKind.Time;
        var shaped = kind is ChartKind.Scatter or ChartKind.Bubble or ChartKind.Histogram or ChartKind.Gauge or ChartKind.Stat;
        _time.IsVisible = time;
        _shape.IsVisible = shaped;
        _plot.IsVisible = !time && !shaped;
        if (time)
        {
            RebuildTime(s);
            return;
        }
        if (shaped)
        {
            RebuildShape(s, kind);
            return;
        }
        var model = new ChartModel(_result, s.GetProperty("xColumn").AsString(), s.GetProperty("yColumns").AsString(),
            ChartsExtension.ParseAggregate(s.GetProperty("aggregate").AsString()), ChartsExtension.ParseKind(s.GetProperty("kind").AsString()));
        _plot.ShowValues = s.GetProperty("showValues").AsBool();
        _plot.Show(model, ChartsExtension.ParseKind(s.GetProperty("kind").AsString()));

        var title = s.GetProperty("title").AsString();
        _title.Text = title.Length > 0 ? title : model.DefaultTitle;
        _title.IsVisible = _title.Text.Length > 0;
        _message.Text = _binding.SourceId is null && _result is null
            ? "Pick a query as this chart's source in the inspector."
            : model.Message;
        _message.IsVisible = model.Message is not null;
        _footer.Text = model.Footer();

        Legend(model.Kind is ChartKind.Pie or ChartKind.Donut ? [.. model.Categories] : [.. model.Series.Select(series => series.Name)]);
    }

    private void RebuildShape(ObjectSnapshot s, ChartKind kind)
    {
        var y = s.GetProperty("yColumns").AsString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        var x = s.GetProperty("xColumn").AsString();
        ShapeModel model = kind switch
        {
            ChartKind.Scatter => new ScatterModel(_result, x, y, "", false),
            ChartKind.Bubble => new ScatterModel(_result, x, y, s.GetProperty("sizeColumn").AsString(), true),
            ChartKind.Histogram => new HistogramModel(_result, y.Length > 0 ? y : x, (int)s.GetProperty("bins").AsInt()),
            ChartKind.Gauge => new GaugeModel(_result, y, s.GetProperty("min").AsDouble(), s.GetProperty("max").AsDouble(), s.GetProperty("bands").AsString()),
            _ => new StatModel(_result, y),
        };
        _shapeKind = kind;
        _shape.Show(model);
        var title = s.GetProperty("title").AsString();
        _title.Text = title.Length > 0 ? title : model.DefaultTitle;
        _title.IsVisible = _title.Text.Length > 0;
        _message.Text = _binding.SourceId is null && _result is null ? "Pick a query as this chart's source in the inspector." : model.Message;
        _message.IsVisible = model.Message is not null;
        _footer.Text = model.Footer();
        Legend([]);
    }

    private void RebuildTime(ObjectSnapshot s)
    {
        var model = new TimeChartModel(_result, s.GetProperty("xColumn").AsString(), s.GetProperty("yColumns").AsString(),
            s.GetProperty("seriesColumn").AsString(), s.GetProperty("window").AsString());
        _time.Show(model);
        var title = s.GetProperty("title").AsString();
        _title.Text = title.Length > 0 ? title : model.Series.Count == 1 ? model.Series[0].Name : "";
        _title.IsVisible = _title.Text.Length > 0;
        _message.Text = _binding.SourceId is null && _result is null ? "Pick a source for this chart in the inspector." : model.Message;
        _message.IsVisible = model.Message is not null;
        _footer.Text = model.Footer();
        Legend([.. model.Series.Select(series => series.Name)]);
    }

    // A single series is named by the title; two or more always get a legend.
    private void Legend(IReadOnlyList<string> names)
    {
        _legend.Children.Clear();
        _legend.IsVisible = names.Count >= 2;
        if (_legend.IsVisible)
        {
            for (var i = 0; i < names.Count; i++)
            {
                _legend.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 0, 12, 2),
                    Children =
                    {
                        new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = ChartPalette.Series(i), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = names[i], FontSize = 11, Foreground = ChartPalette.Secondary, VerticalAlignment = VerticalAlignment.Center },
                    },
                });
            }
        }
    }

    /// <summary>What a click on a category does: in interact mode, raises PointSelected with the category and its values.</summary>
    public void SelectCategory(int index)
    {
        if (Context.Mode != CanvasMode.Interact || index < 0 || index >= _plot.Model.Categories.Count)
            return;
        var model = _plot.Model;
        var data = new Dictionary<string, WorldValue> { ["category"] = WorldValue.Of(model.Categories[index]) };
        var values = new Dictionary<string, WorldValue>();
        foreach (var series in model.Series)
            values[series.Name] = series.Values[index] is { } v ? WorldValue.Of(v) : WorldValue.Null;
        data["values"] = WorldValue.Map(values);
        Context.RaiseObjectEvent(Id, ChartsExtension.PointSelected, WorldValue.Map(data));
    }

    /// <summary>A click on a time chart: in interact mode, raises PointSelected with the time and each series' value.</summary>
    public void SelectTime(DateTimeOffset at)
    {
        if (Context.Mode != CanvasMode.Interact || !_time.Model.HasData)
            return;
        var values = _time.Model.ValuesAt(at).ToDictionary(v => v.Name, v => v.Value is { } n ? WorldValue.Of(n) : WorldValue.Null);
        Context.RaiseObjectEvent(Id, ChartsExtension.PointSelected, WorldValue.Map(
        [
            new("time", WorldValue.Of(at)),
            new("values", WorldValue.Map(values)),
        ]));
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;
        e.Handled = true;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(_time.IsVisible ? _time.Model.ToTsv() : _plot.Model.ToTsv());
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }
}
