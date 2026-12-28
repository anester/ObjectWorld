using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>
/// Connection picker, Load button, filter and a tree of tables and their columns. Double-click a
/// table (or use New query) to create a query for it.
/// </summary>
public sealed class SchemaBrowserView : UserControl, IDisposable
{
    private readonly ComboBox _connections = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Connection" };
    private readonly Button _load = new() { Content = "Load", Margin = new Thickness(4, 0, 0, 0) };
    private readonly TextBox _filter = new() { PlaceholderText = "Filter tables", Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 6) };
    private readonly TreeView _tree = new();
    private readonly Button _newQuery = new() { Content = "New query from table", IsEnabled = false, Margin = new Thickness(0, 6, 0, 0) };
    private bool _syncing;

    public SchemaBrowserView(SchemaBrowserModel model)
    {
        Model = model;

        _tree.ItemTemplate = new FuncTreeDataTemplate<object>(
            (item, _) => item switch
            {
                SqlTableInfo table => new TextBlock { Text = table.IsView ? $"{table.DisplayName} (view)" : table.DisplayName },
                SqlColumnInfo column => new TextBlock
                {
                    Inlines = [new Avalonia.Controls.Documents.Run(column.Name), new Avalonia.Controls.Documents.Run($"  {column.DisplayType}{(column.Nullable ? "" : ", required")}{(column.Computed ? ", computed" : "")}") { Foreground = Brushes.Gray }],
                },
                _ => new TextBlock { Text = item?.ToString() },
            },
            item => item is SqlTableInfo table ? [.. table.Columns, .. SchemaBrowserModel.DescribeKeys(Model.Schema, table)] : Array.Empty<object>());

        _connections.SelectionChanged += (_, _) =>
        {
            if (!_syncing)
                Model.ConnectionId = (_connections.SelectedItem as ConnectionChoice)?.Id;
        };
        _load.Click += async (_, _) => await Model.LoadAsync();
        _filter.TextChanged += (_, _) => Model.Filter = _filter.Text ?? "";
        _tree.SelectionChanged += (_, _) => _newQuery.IsEnabled = _tree.SelectedItem is SqlTableInfo;
        _tree.DoubleTapped += (_, e) =>
        {
            if (_tree.SelectedItem is SqlTableInfo table)
            {
                Model.CreateQuery(table);
                e.Handled = true;
            }
        };
        var newPage = new Button { Content = "New data page…", Margin = new Thickness(6, 6, 0, 0) };
        newPage.Click += (_, _) => DataPageView.Open(Model.Context, Model.ConnectionId, _tree.SelectedItem as SqlTableInfo);
        _newQuery.Click += (_, _) =>
        {
            if (_tree.SelectedItem is SqlTableInfo table)
                Model.CreateQuery(table);
        };
        Model.PropertyChanged += (_, _) => Sync();

        var top = new DockPanel { Children = { Docked(_load, Dock.Right), _connections } };
        var header = new StackPanel { Children = { top, _filter, _status } };
        Content = new DockPanel
        {
            Margin = new Thickness(4, 8),
            Children = { Docked(header, Dock.Top), Docked(new WrapPanel { Children = { _newQuery, newPage } }, Dock.Bottom), _tree },
        };
        Sync();
    }

    public SchemaBrowserModel Model { get; }

    private void Sync()
    {
        _syncing = true;
        try
        {
            if (!ReferenceEquals(_connections.ItemsSource, Model.Connections))
                _connections.ItemsSource = Model.Connections;
            _connections.SelectedItem = Model.Connections.FirstOrDefault(c => c.Id == Model.ConnectionId);
        }
        finally
        {
            _syncing = false;
        }
        _load.Content = Model.State is SchemaState.Loaded or SchemaState.Failed ? "Reload" : "Load";
        _load.IsEnabled = Model.ConnectionId is not null && Model.State != SchemaState.Loading;
        _status.Text = Model.Status;
        _status.Foreground = Model.State == SchemaState.Failed ? Brushes.IndianRed : Brushes.Gray;
        if (!ReferenceEquals(_tree.ItemsSource, Model.VisibleTables))
            _tree.ItemsSource = Model.VisibleTables;
        _newQuery.IsEnabled = _tree.SelectedItem is SqlTableInfo;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    public void Dispose() => Model.Dispose();
}
