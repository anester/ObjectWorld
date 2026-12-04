using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Objects grouped under Screen, Connections, Queries and Other; each row shows the name and the
/// type's friendly name. Right-click for Rename, Delete and z-order.
/// </summary>
public sealed class ExplorerView : DockPanel
{
    private readonly ShellViewModel _shell;
    private readonly EditOperations? _edits;
    private readonly ListBox _list;
    private bool _syncing;

    /// <param name="edits">Adds Cut, Copy, Paste and Duplicate to the context menu.</param>
    public ExplorerView(ShellViewModel shell, EditOperations? edits = null)
    {
        _shell = shell;
        _edits = edits;
        var explorer = shell.Explorer;

        var search = new TextBox { PlaceholderText = "Search name, type or ID", Margin = new Thickness(0, 0, 0, 6) };
        search.TextChanged += (_, _) => explorer.SearchText = search.Text ?? "";
        SetDock(search, Dock.Top);

        _list = new ListBox
        {
            ItemsSource = explorer.Nodes,
            ItemTemplate = new FuncDataTemplate<ExplorerNode>((node, _) => node is null ? new TextBlock() : Row(node)),
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_syncing)
                return;
            if (_list.SelectedItem is ExplorerNode { IsHeader: false } node)
                _shell.SelectedId = node.Id;
            else if (_list.SelectedItem is ExplorerNode { IsHeader: true })
                SyncSelection(); // headings are not selectable
        };
        _list.ContextMenu = BuildContextMenu();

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

        Children.Add(search);
        Children.Add(_list);
    }

    private static Control Row(ExplorerNode node)
    {
        if (node.IsHeader)
        {
            return new TextBlock
            {
                Text = node.Header,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 6, 0, 0),
                IsHitTestVisible = false,
            };
        }
        var name = new TextBlock
        {
            Text = node.Name ?? node.TypeName,
            FontStyle = node.Name is null ? FontStyle.Italic : FontStyle.Normal,
            Foreground = node.Name is null ? Brushes.Gray : null,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var type = new TextBlock
        {
            Text = node.Name is null ? "" : node.TypeName,
            FontSize = 11,
            Foreground = Brushes.Gray,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var icon = Icons.Create(node.Icon, 16);
        icon.Margin = new Thickness(0, 0, 6, 0);
        icon.Foreground = Brushes.DimGray;
        var row = new DockPanel { Margin = new Thickness(8 + node.Depth * 14, 0, 0, 0), Children = { WithDock(icon, Dock.Left), WithDock(type, Dock.Right), name } };
        ToolTip.SetTip(row, $"{node.TypeName} ({node.TypeKey})");
        return row;
    }

    private ContextMenu BuildContextMenu()
    {
        MenuItem Item(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            return item;
        }
        var items = new List<object> { Item("Rename", () => _shell.Inspector.RequestRename()) };
        if (_edits is { } edits)
        {
            items.Add(Item("Duplicate", () => edits.Duplicate()));
            items.Add(Item("Cut", () => _ = edits.CutAsync()));
            items.Add(Item("Copy", () => _ = edits.CopyAsync()));
            items.Add(Item("Paste", () => _ = edits.PasteAsync()));
        }
        items.Add(Item("Delete", () => _shell.DeleteSelected()));
        items.Add(new Separator());
        items.Add(Item("Bring to front", () => _shell.BringToFront()));
        items.Add(Item("Send to back", () => _shell.SendToBack()));
        var menu = new ContextMenu { ItemsSource = items };
        // Only for objects, not headings or empty space.
        menu.Opening += (_, e) => e.Cancel = _list.SelectedItem is not ExplorerNode { IsHeader: false };
        return menu;
    }

    private static Control WithDock(Control control, Dock dock)
    {
        SetDock(control, dock);
        return control;
    }

    private void SyncSelection()
    {
        _syncing = true;
        try
        {
            _list.SelectedItem = _shell.Explorer.Nodes.FirstOrDefault(n => !n.IsHeader && n.Id == _shell.SelectedId);
        }
        finally
        {
            _syncing = false;
        }
    }
}
