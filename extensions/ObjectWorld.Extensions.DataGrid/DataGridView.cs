using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
/// filter, select a row (it becomes <c>row</c> and raises <c>RowSelected</c>), run row actions from
/// buttons or the right-click menu, and Ctrl+C copies selected rows as tab-separated text.
/// </summary>
public sealed class DataGridView : ObjectView
{
    private static readonly IBrush HeaderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF3));
    private static readonly IBrush GridLineBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));

    private readonly DataSourceBinding _binding;
    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };
    private readonly ListBox _rows;
    private readonly TextBlock _footer = new() { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(6, 3), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox _filter = new() { PlaceholderText = "Filter", FontSize = 12, MinHeight = 24, Padding = new Thickness(6, 2), Margin = new Thickness(4) };
    private readonly StackPanel _columnFilters = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 2) };
    private string _headerShape = "";
    private string _rowsShape = "";
    private DataResult? _shown;
    private WorldValue? _selectedKey;
    private bool _rebuilding;
    private ILiveDataSource? _live;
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

        var header = new Border
        {
            Background = HeaderBrush,
            BorderBrush = GridLineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Children = { _header, _columnFilters } },
        };
        AutomationProperties.SetName(_filter, "Filter rows");
        _filter.TextChanged += (_, _) => Write("filter", WorldValue.Of(_filter.Text ?? ""));

        var menu = new ContextMenu();
        menu.Opening += (_, e) =>
        {
            var items = Actions.Select(a => ActionItem(a)).ToList();
            menu.ItemsSource = items;
            e.Cancel = items.Count == 0 || _rows.SelectedIndex < 0;
        };
        _rows.ContextMenu = menu;

        DockPanel.SetDock(_filter, Dock.Top);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        DockPanel.SetDock(_actions, Dock.Bottom);
        _content = new DockPanel { Children = { _filter, header, _footer, _actions, _rows } };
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
            WatchState();
            Rebuild();
        });
    }

    /// <summary>The row actions offered.</summary>
    public IReadOnlyList<string> Actions => _snapshot is { } s
        ? s.GetProperty("rowActions").AsString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : [];

    protected override Control InteractiveContent => _content;

    /// <summary>What the grid currently shows; public for tests and diagnostics.</summary>
    public GridModel Model { get; private set; } = new(null, "", "", false);

    public string FooterText => _footer.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _columnWidth = snapshot.GetProperty("columnWidth").AsDouble();
        _binding.Update(snapshot); // calls Rebuild when the source changes
        WatchState();
        Rebuild();
    }

    /// <summary>Follows a live source's state, so the footer can say it is stale or failed.</summary>
    private void WatchState()
    {
        var live = _binding.SourceId is { } id ? Context.GetDataSource(id) as ILiveDataSource : null;
        if (ReferenceEquals(live, _live))
            return;
        if (_live is not null)
            _live.StateChanged -= OnStateChanged;
        _live = live;
        if (live is not null)
            live.StateChanged += OnStateChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() => _footer.Text = Footer());

    private string Footer() => _live is { State: not (LiveState.Live or LiveState.Off) and var state }
        ? $"{state.ToString().ToLowerInvariant()}{(_live.Problem is { } p ? $": {p}" : "")} · {Model.Footer()}"
        : Model.Footer();

    private void Rebuild()
    {
        if (_snapshot is not { } s)
            return;
        var columns = s.GetProperty("columns").AsString();
        var sortColumn = s.GetProperty("sortColumn").AsString();
        var descending = s.GetProperty("sortDescending").AsBool();
        var filter = s.GetProperty("filter").AsString();
        var rules = s.GetProperty("colorRules").AsString();
        var columnFilters = ((MapValue)s.GetProperty("columnFilters")).Entries
            .ToDictionary(e => e.Key, e => e.Value is StringValue text ? text.Value : e.Value.ToString() ?? "", StringComparer.OrdinalIgnoreCase);
        Model = new GridModel(_result, columns, sortColumn, descending, filter, columnFilters, rules);

        if ((_filter.Text ?? "") != filter && !_filter.IsFocused)
            _filter.Text = filter;
        _filter.IsReadOnly = Context.Mode != CanvasMode.Interact;
        BuildHeader(columnFilters, descending);
        BuildActions(s.GetProperty("rowActions").AsString());

        // Only rebuild rows when what they show changed: writing the selected row must not reset the list.
        var shape = string.Join('\u0001', columns, sortColumn, descending, filter, rules, _columnWidth,
            string.Join('\u0002', columnFilters.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key}={f.Value}")));
        if (!ReferenceEquals(_shown, _result) || shape != _rowsShape)
        {
            _shown = _result;
            _rowsShape = shape;
            _rebuilding = true;
            try
            {
                _rows.ItemsSource = Enumerable.Range(0, Model.RowOrder.Count).ToList();
                Reselect(s);
            }
            finally
            {
                _rebuilding = false;
            }
        }
        _footer.Text = Footer();
    }

    private void BuildHeader(IReadOnlyDictionary<string, string> filters, bool descending)
    {
        var names = Model.ColumnNames;
        var shape = string.Join('\u0001', names) + $"|{Model.SortColumnIndex}|{descending}|{_columnWidth}";
        if (shape != _headerShape)
        {
            _headerShape = shape;
            _header.Children.Clear();
            _columnFilters.Children.Clear();
            for (var c = 0; c < names.Count; c++)
            {
                var name = names[c];
                var arrow = c == Model.SortColumnIndex ? (descending ? " ▼" : " ▲") : "";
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

                var box = new TextBox { Width = _columnWidth, MinWidth = 0, MinHeight = 20, FontSize = 11, Padding = new Thickness(6, 0), Tag = name };
                AutomationProperties.SetName(box, $"Filter {name}");
                box.TextChanged += (_, _) => SetColumnFilter(name, box.Text ?? "");
                _columnFilters.Children.Add(box);
            }
        }
        foreach (var box in _columnFilters.Children.OfType<TextBox>())
        {
            var text = filters.GetValueOrDefault((string)box.Tag!, "");
            if ((box.Text ?? "") != text && !box.IsFocused)
                box.Text = text;
            box.IsReadOnly = Context.Mode != CanvasMode.Interact;
        }
    }

    private void BuildActions(string actions)
    {
        if (_actions.Tag as string != actions)
        {
            _actions.Tag = actions;
            _actions.Children.Clear();
            foreach (var action in Actions)
            {
                var button = new Button { Content = action, FontSize = 12, Padding = new Thickness(8, 1) };
                button.Click += (_, _) => RunAction(action);
                _actions.Children.Add(button);
            }
        }
        _actions.IsVisible = _actions.Children.Count > 0;
        _actions.IsEnabled = _snapshot?.GetProperty("row") is MapValue;
    }

    private MenuItem ActionItem(string action)
    {
        var item = new MenuItem { Header = action };
        item.Click += (_, _) => RunAction(action);
        return item;
    }

    /// <summary>Runs the RowAction behavior with the selected row.</summary>
    public void RunAction(string action)
    {
        if (Context.Mode != CanvasMode.Interact || _rows.SelectedIndex < 0 || _rows.SelectedIndex >= Model.RowOrder.Count)
            return;
        Context.RaiseObjectEvent(Id, DataGridExtension.RowAction, WorldValue.Map(
        [
            new("action", WorldValue.Of(action)),
            new("row", Model.RowAsMap(_rows.SelectedIndex)),
        ]));
    }

    /// <summary>Selects the row with the selected key again, and brings <c>row</c> up to date.</summary>
    private void Reselect(ObjectSnapshot s)
    {
        // Before the first result there is nothing to compare with.
        if (_result is null || Model.KeyColumn(s.GetProperty("keyColumn").AsString()) is not { } key)
            return;
        var row = _selectedKey is { } selected ? Model.FindRow(key, selected) : -1;
        if (row >= 0)
            _rows.SelectedIndex = row;
        SetRow(row >= 0 ? Model.RowAsMap(row) : WorldValue.Null);
    }

    private void SetRow(WorldValue row)
    {
        if (_snapshot is { } s && !s.GetProperty("row").Equals(row))
        {
            // Posted: this may run while the world is telling views about a change.
            Dispatcher.UIThread.Post(() =>
            {
                if (_snapshot is { } now && !now.GetProperty("row").Equals(row))
                    Context.Run(new SetPropertyCommand(Id, "row", row));
            });
        }
    }

    private void Write(string key, WorldValue value)
    {
        if (!_rebuilding && Context.Mode == CanvasMode.Interact && _snapshot is { } s && !s.GetProperty(key).Equals(value))
            Context.Run(new SetPropertyCommand(Id, key, value));
    }

    private void SetColumnFilter(string column, string text)
    {
        if (_snapshot?.GetProperty("columnFilters") is not MapValue map)
            return;
        Write("columnFilters", WorldValue.Map(text.Length == 0 ? map.Entries.Remove(column) : map.Entries.SetItem(column, WorldValue.Of(text))));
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
        // A rule's colour, pale enough to read the text on.
        return Model.RowColor(displayRow) is { } name && Color.TryParse(name, out var color)
            ? new Border { Background = new SolidColorBrush(color, 0.3), Child = panel }
            : panel;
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
        if (_rebuilding || Context.Mode != CanvasMode.Interact || _snapshot is not { } s)
            return;
        var added = e.AddedItems.Count > 0 && e.AddedItems[^1] is int a && a < Model.RowOrder.Count;
        var row = added ? (int)e.AddedItems[^1]! : _rows.SelectedIndex;
        if (row >= 0 && row < Model.RowOrder.Count && Model.KeyColumn(s.GetProperty("keyColumn").AsString()) is { } key)
        {
            _selectedKey = Model.KeyOf(row, key);
            SetRow(Model.RowAsMap(row));
        }
        else
        {
            _selectedKey = null;
            SetRow(WorldValue.Null);
        }
        if (added)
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
        if (_live is not null)
            _live.StateChanged -= OnStateChanged;
        base.Dispose();
    }
}
