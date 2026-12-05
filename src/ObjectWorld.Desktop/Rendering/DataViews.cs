using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>What a stat tile shows: a summary of one column of a result, formatted compactly. Pure, so it is unit-tested.</summary>
public static class StatTileModel
{
    /// <summary>The summary value, or null with the reason there is none.</summary>
    public static WorldValue? Compute(DataResult? result, string column, string aggregate, out string? problem)
    {
        problem = null;
        if (result is null)
        {
            problem = "No data yet";
            return null;
        }
        aggregate = aggregate.ToLowerInvariant();
        if (aggregate == StatAggregates.Count)
            return WorldValue.Of((double)result.RowCount);

        var numeric = aggregate != StatAggregates.First;
        var index = ColumnIndex(result, column, numeric);
        if (index < 0)
        {
            problem = column.Length > 0 ? $"No column named '{column}'" : numeric ? "No numeric column" : "No columns";
            return null;
        }
        if (aggregate == StatAggregates.First)
        {
            if (result.RowCount == 0)
            {
                problem = "No rows";
                return null;
            }
            return result.GetValue(0, index);
        }

        var values = new List<double>();
        for (var r = 0; r < result.RowCount; r++)
        {
            if (result.GetValue(r, index) is IntValue or DoubleValue)
                values.Add(result.GetValue(r, index).AsDouble());
        }
        if (aggregate == StatAggregates.Sum)
            return WorldValue.Of(values.Sum());
        if (values.Count == 0)
        {
            problem = "No numbers";
            return null;
        }
        return WorldValue.Of(aggregate switch
        {
            StatAggregates.Average => values.Average(),
            StatAggregates.Min => values.Min(),
            _ => values.Max(),
        });
    }

    /// <summary>The named column, or with no name the first (numeric, when <paramref name="numeric"/>) column; -1 if none.</summary>
    public static int ColumnIndex(DataResult result, string column, bool numeric = false)
    {
        for (var i = 0; i < result.Columns.Count; i++)
        {
            var c = result.Columns[i];
            if (column.Length > 0 ? c.Name == column : !numeric || c.Kind is ValueKind.Int or ValueKind.Double)
                return i;
        }
        return -1;
    }

    private static readonly (double Size, string Suffix)[] Scales = [(1e12, "T"), (1e9, "B"), (1e6, "M"), (1e3, "K")];

    /// <summary>
    /// Formats a value as a number, currency or percent with <paramref name="decimals"/> digits.
    /// Numbers of 10,000 or more are shortened to one decimal: 12.9K, 3.4M. Non-numbers show as text.
    /// </summary>
    public static string Format(WorldValue value, string format, int decimals, CultureInfo culture)
    {
        if (value is not (IntValue or DoubleValue))
            return value is NullValue ? "—" : ValueText.Format(value);
        var number = value.AsDouble();
        format = format.ToLowerInvariant();
        if (format == NumberFormats.Percent)
            return number.ToString("P" + decimals, culture);
        var code = format == NumberFormats.Currency ? "C" : "N";
        if (Math.Abs(number) >= 10_000)
        {
            var (size, suffix) = Scales.First(s => Math.Abs(number) >= s.Size);
            var scaled = Math.Round(number / size, 1);
            return scaled.ToString(code + (scaled == Math.Truncate(scaled) ? "0" : "1"), culture) + suffix;
        }
        return number.ToString(code + decimals, culture);
    }
}

/// <summary>
/// One big number with a label: a summary of its source's column, or its <c>value</c> when no source
/// is set. Clicking it in interact mode raises Click.
/// </summary>
public sealed class StatTileView : ObjectView
{
    private readonly TextBlock _label = new() { FontSize = 12, Foreground = Brushes.DimGray, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _value = new() { FontSize = 28, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _message = new() { FontSize = 11, Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _host;
    private readonly DataSourceBinding _binding;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;

    public StatTileView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _host = new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8),
            Child = new StackPanel { Children = { _label, _value, _message } },
        };
        _host.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
                Click();
        };
        SetContent(_host);
        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            Render();
        });
    }

    protected override Control InteractiveContent => _host;

    public string DisplayedLabel => _label.Text ?? "";
    public string DisplayedValue => _value.Text ?? "";
    public string MessageText => _message.IsVisible ? _message.Text ?? "" : "";

    public void Click()
    {
        if (Context.Mode == CanvasMode.Interact)
            Context.RaiseObjectEvent(Id, SlotNames.Click);
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _binding.Update(snapshot);
        Render();
    }

    private void Render()
    {
        if (_snapshot is not { } s)
            return;
        var label = s.GetProperty(PropertyKeys.Label).AsString();
        _label.Text = label;
        string? problem = null;
        var value = _binding.SourceId is null
            ? s.GetProperty(PropertyKeys.Value)
            : StatTileModel.Compute(_result, s.GetProperty(PropertyKeys.Column).AsString(), s.GetProperty(PropertyKeys.Aggregate).AsString(), out problem);
        _value.Text = value is null ? "—" : StatTileModel.Format(value, s.GetProperty(PropertyKeys.NumberFormat).AsString(), (int)s.GetProperty(PropertyKeys.Decimals).AsInt(), CultureInfo.CurrentCulture);
        _message.Text = problem ?? "";
        _message.IsVisible = problem is not null;
        ControlViews.SetAutomationName(_host, label.Length > 0 ? $"{label}: {_value.Text}" : null, s);
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }
}

/// <summary>
/// A one-column list of its source's values. A user's pick in interact mode stores the value as text
/// in <c>selected</c> and raises SelectionChanged with the whole row as a map.
/// </summary>
public sealed class DataListView : ObjectView
{
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBlock _message = new()
    {
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(8),
    };
    private readonly Grid _host;
    private readonly DataSourceBinding _binding;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;
    private int _column = -1;
    private string[] _items = [];
    private string _selected = "";
    private bool _applying;

    public DataListView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _host = new Grid { Children = { _list, _message } };
        _list.SelectionChanged += (_, _) => OnUserSelect();
        SetContent(new Border { BorderBrush = Brushes.Silver, BorderThickness = new Thickness(1), Child = _host });
        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            Render();
        });
    }

    protected override Control InteractiveContent => _list;

    public IReadOnlyList<string> Items => _items;
    public int SelectedIndex => _list.SelectedIndex;
    public string MessageText => _message.IsVisible ? _message.Text ?? "" : "";

    /// <summary>What clicking an item does in interact mode.</summary>
    public void Select(int index)
    {
        if (Context.Mode == CanvasMode.Interact)
            _list.SelectedIndex = index;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _binding.Update(snapshot);
        Render();
    }

    private void Render()
    {
        if (_snapshot is not { } s)
            return;
        _selected = s.GetProperty(PropertyKeys.Selected).AsString();
        var column = s.GetProperty(PropertyKeys.Column).AsString();
        string? problem = null;
        _column = _result is null ? -1 : StatTileModel.ColumnIndex(_result, column);
        if (_binding.SourceId is null)
            problem = "Pick a source (a query or request) in the inspector";
        else if (_result is null)
            problem = "No data yet";
        else if (_column < 0)
            problem = column.Length > 0 ? $"No column named '{column}'" : "No columns";

        var items = _column < 0 ? [] : Enumerable.Range(0, _result!.RowCount).Select(r => ValueText.Format(_result.GetValue(r, _column))).ToArray();
        _applying = true;
        try
        {
            if (!items.SequenceEqual(_items))
            {
                _items = items;
                _list.ItemsSource = items;
            }
            _list.SelectedIndex = _selected.Length > 0 ? Array.IndexOf(_items, _selected) : -1;
        }
        finally { _applying = false; }
        _message.Text = problem ?? "";
        _message.IsVisible = problem is not null;
        ControlViews.SetAutomationName(_list, null, s);
    }

    private void OnUserSelect()
    {
        if (_applying || IsDisposed)
            return;
        var index = _list.SelectedIndex;
        if (Context.Mode != CanvasMode.Interact || _result is null || index < 0 || index >= _items.Length)
        {
            Render(); // design mode, or a cleared selection: show the stored one again
            return;
        }
        var text = _items[index];
        var row = WorldValue.Map(_result.Columns.Select((c, i) => new KeyValuePair<string, WorldValue>(c.Name, _result.GetValue(index, i))));
        if (text != _selected && !Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of(text))).Succeeded)
        {
            Render();
            return;
        }
        Context.RaiseObjectEvent(Id, SlotNames.SelectionChanged, row);
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }
}
