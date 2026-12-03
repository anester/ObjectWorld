using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.DataGrid;

/// <summary>
/// Read-only, virtualized grid over a <see cref="DataResult"/>. Only visible rows get controls, so
/// large results stay responsive. In interact mode: click a header to sort (saved with the world),
/// select rows to raise <c>RowSelected</c>, Ctrl+C copies selected rows as tab-separated text.
/// </summary>
public sealed class DataGridView : ObjectView
{
    private static readonly IBrush HeaderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF3));
    private static readonly IBrush GridLineBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));

    private readonly DataSourceBinding _binding;
    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };
    private readonly ListBox _rows;
    private readonly TextBlock _footer = new() { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(6, 3), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DockPanel _content;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;
    private double _columnWidth = 120;

    public DataGridView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _rows = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            ItemTemplate = new FuncDataTemplate<int>((row, _) => RowControl(row)),
            Padding = new Thickness(0),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_rows, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        _rows.SelectionChanged += OnSelectionChanged;
        _rows.KeyDown += OnKeyDown;

        var header = new Border { Background = HeaderBrush, BorderBrush = GridLineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Child = _header };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        _content = new DockPanel { Children = { header, _footer, _rows } };
        SetContent(new Border
        {
            Background = Brushes.White,
            BorderBrush = GridLineBrush,
            BorderThickness = new Thickness(1),
            Child = _content,
        });

        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            Rebuild();
        });
    }

    protected override Control InteractiveContent => _content;

    /// <summary>What the grid currently shows; public for tests and diagnostics.</summary>
    public GridModel Model { get; private set; } = new(null, "", "", false);

    public string FooterText => _footer.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _columnWidth = snapshot.GetProperty("columnWidth").AsDouble();
        _binding.Update(snapshot); // calls Rebuild when the source changes
        Rebuild();
    }

    private void Rebuild()
    {
        if (_snapshot is not { } s)
            return;
        Model = new GridModel(_result, s.GetProperty("columns").AsString(), s.GetProperty("sortColumn").AsString(), s.GetProperty("sortDescending").AsBool());

        _header.Children.Clear();
        var names = Model.ColumnNames;
        for (var c = 0; c < names.Count; c++)
        {
            var name = names[c];
            var arrow = c == Model.SortColumnIndex ? (s.GetProperty("sortDescending").AsBool() ? " ▼" : " ▲") : "";
            var button = new Button
            {
                Content = new TextBlock { Text = name + arrow, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Width = _columnWidth,
                Padding = new Thickness(6, 3),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0, 0, 1, 0),
                BorderBrush = GridLineBrush,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(0),
            };
            button.Click += (_, _) => SortBy(name);
            _header.Children.Add(button);
        }

        _rows.ItemsSource = Enumerable.Range(0, Model.RowOrder.Count).ToList();
        _footer.Text = Model.Footer();
    }

    private Control RowControl(int displayRow)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        for (var c = 0; c < Model.ColumnNames.Count; c++)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Model.CellText(displayRow, c),
                Width = _columnWidth,
                Padding = new Thickness(6, 1),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brushes.Black,
            });
        }
        return panel;
    }

    /// <summary>Clicking the sorted column flips direction; another column sorts ascending.</summary>
    public void SortBy(string column)
    {
        if (_snapshot is not { } s || Context.Mode != CanvasMode.Interact)
            return;
        var same = string.Equals(s.GetProperty("sortColumn").AsString(), column, StringComparison.OrdinalIgnoreCase);
        Context.Run(new SetPropertiesCommand(Id, new Dictionary<string, WorldValue>
        {
            ["sortColumn"] = WorldValue.Of(column),
            ["sortDescending"] = WorldValue.Of(same && !s.GetProperty("sortDescending").AsBool()),
        }));
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Context.Mode == CanvasMode.Interact && e.AddedItems.Count > 0 && e.AddedItems[^1] is int row && row < Model.RowOrder.Count)
            Context.RaiseObjectEvent(Id, DataGridExtension.RowSelected, Model.RowAsMap(row));
    }

    /// <summary>The selected rows (all rows when none are selected) as tab-separated text.</summary>
    public string SelectedRowsAsText()
    {
        var selected = _rows.SelectedItems?.OfType<int>().Order().ToList() ?? [];
        return Model.ToTsv(selected.Count > 0 ? selected : Enumerable.Range(0, Model.RowOrder.Count));
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;
        e.Handled = true;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(SelectedRowsAsText());
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }
}
