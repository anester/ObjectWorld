using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Objects grouped under Screen, Connections, Queries and Other; each row shows the name and the
/// type's friendly name. Headings and containers have a chevron that collapses them (spec 6).
/// Right-click for Rename, Delete and z-order.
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

        var search = new TextBox { PlaceholderText = "Search name, type or ID" };
        search.TextChanged += (_, _) => explorer.SearchText = search.Text ?? "";
        var header = new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 6),
            Children =
            {
                WithDock(HeaderButton("ChevronDown", "Expand all", explorer.ExpandAll), Dock.Right),
                WithDock(HeaderButton("ChevronRight", "Collapse all", explorer.CollapseAll), Dock.Right),
                search,
            },
        };
        SetDock(header, Dock.Top);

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
        _list.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);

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
        Children.Add(_list);
    }

    private static Button HeaderButton(string icon, string tip, Action action)
    {
        var button = new Button { Content = Icons.Create(icon, 14), Padding = new Thickness(4), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Stretch };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>→ expands or moves to the first child, ← collapses or moves to the parent, keypad * expands everything under the row.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_list.SelectedItem is not ExplorerNode node)
            return;
        var explorer = _shell.Explorer;
        switch (e.Key)
        {
            case Key.Right:
                Select(explorer.ExpandOrFirstChild(node));
                break;
            case Key.Left:
                Select(explorer.CollapseOrParent(node));
                break;
            case Key.Multiply:
                explorer.ExpandSubtree(node);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Select(ExplorerNode? node)
    {
        if (node is { IsHeader: false })
            _shell.SelectedId = node.Id;
    }

    private const double ChevronWidth = 14;

    /// <summary>▸/▾ for expandable rows (a button, so UI Automation can invoke it); otherwise a spacer.</summary>
    private Control Chevron(ExplorerNode node)
    {
        if (!node.IsExpandable || _shell.Explorer.IsSearching)
            return new Control { Width = ChevronWidth };
        var label = node.Header ?? node.Name ?? node.TypeName;
        var button = new Button
        {
            Content = node.IsExpanded ? "▾" : "▸",
            Width = ChevronWidth,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Brushes.DimGray,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, (node.IsExpanded ? "Collapse " : "Expand ") + label);
        ToolTip.SetTip(button, node.IsExpanded ? "Collapse" : "Expand");
        button.Click += (_, e) =>
        {
            e.Handled = true;
            _shell.Explorer.Toggle(node);
        };
        return button;
    }

    private Control Row(ExplorerNode node)
    {
        if (node.IsHeader)
        {
            var heading = new TextBlock
            {
                Text = node.Header + node.CountSuffix,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.Gray,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
            };
            return new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { WithDock(Chevron(node), Dock.Left), heading } };
        }
        var name = new TextBlock
        {
            Text = (node.Name ?? node.TypeName) + node.CountSuffix,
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
        var row = new DockPanel { Margin = new Thickness(node.Depth * 14, 0, 0, 0), Children = { WithDock(Chevron(node), Dock.Left), WithDock(icon, Dock.Left), WithDock(type, Dock.Right), name } };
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
            var item = _shell.Explorer.Nodes.FirstOrDefault(n => !n.IsHeader && n.Id == _shell.SelectedId);
            _list.SelectedItem = item;
            if (item is not null)
                _list.ScrollIntoView(item);
        }
        finally
        {
            _syncing = false;
        }
    }
}
