using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

public sealed class ExplorerView : DockPanel
{
    private readonly ShellViewModel _shell;
    private readonly ListBox _list;
    private bool _syncing;

    public ExplorerView(ShellViewModel shell)
    {
        _shell = shell;
        var explorer = shell.Explorer;

        var search = new TextBox { PlaceholderText = "Search name, type or ID", Margin = new Thickness(0, 0, 0, 6) };
        search.TextChanged += (_, _) => explorer.SearchText = search.Text ?? "";
        SetDock(search, Dock.Top);

        var header = new TextBlock { Text = "Objects", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        SetDock(header, Dock.Top);

        _list = new ListBox
        {
            ItemsSource = explorer.Nodes,
            ItemTemplate = new FuncDataTemplate<ExplorerNode>((node, _) => new TextBlock
            {
                Text = node?.Display,
                Margin = new Thickness((node?.Depth ?? 0) * 14, 0, 0, 0),
            }),
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (!_syncing && _list.SelectedItem is ExplorerNode node)
                _shell.SelectedId = node.Id;
        };

        explorer.Nodes.CollectionChanged += (_, e) =>
        {
            if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)
                SyncSelection();
        };
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedId))
                SyncSelection();
        };

        Children.Add(header);
        Children.Add(search);
        Children.Add(_list);
    }

    private void SyncSelection()
    {
        _syncing = true;
        try
        {
            _list.SelectedItem = _shell.Explorer.Nodes.FirstOrDefault(n => n.Id == _shell.SelectedId);
        }
        finally
        {
            _syncing = false;
        }
    }
}
