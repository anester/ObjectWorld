using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Styling;
using Avalonia.Media;
using Avalonia.VisualTree;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Objects in the Objects, Queries and Other tabs; each row shows the name and the type's friendly
/// name. Containers have a chevron that collapses them (spec 6).
/// Right-click for Rename, Delete and z-order.
/// </summary>
public sealed class ExplorerView : DockPanel
{
    private readonly ShellViewModel _shell;
    private readonly EditOperations? _edits;
    private readonly ListBox _list;
    private bool _syncing;

    /// <summary>Asks for a code file's new name, and confirms deleting one.</summary>
    public IDialogService? Dialogs { get; init; }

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
        var tabs = BuildTabStrip();
        SetDock(tabs, Dock.Top);

        _list = new ListBox
        {
            ItemsSource = explorer.Nodes,
            ItemTemplate = new FuncDataTemplate<ExplorerNode>((node, _) => node is null ? new TextBlock() : Row(node)),
        };
        ApplyDensity();
        explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExplorerViewModel.Comfortable))
                ApplyDensity();
        };
        // Report the scroll position so it can be remembered, and scroll where the world was left.
        explorer.ScrollRequested += (_, offset) => Avalonia.Threading.Dispatcher.UIThread.Post(() => ScrollTo(offset), Avalonia.Threading.DispatcherPriority.Loaded);
        _list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) =>
        {
            if (_list.Scroll is ScrollViewer viewer && !_restoringScroll)
                explorer.ScrollOffset = viewer.Offset.Y;
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (_syncing)
                return;
            if (_list.SelectedItem is ExplorerNode { CodeFile: { } file })
            {
                _syncing = true; // the row stays selected while no object is
                _shell.SelectedId = null;
                _syncing = false;
                _shell.SharedCode.Open(file);
            }
            else if (_list.SelectedItem is ExplorerNode { IsObject: true } node)
                _shell.SelectedId = node.Id;
        };
        _list.ContextMenu = BuildContextMenu();
        _list.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _list.DoubleTapped += (sender, e) =>
        {
            if (NodeAt(_list, e.GetPosition(_list), out var _) is { TypeKey: Core.Schema.TypeKeys.App } && _shell.SelectedId is { } id)
                _shell.EditApp(id);
        };
        _list.AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _list.AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        _list.PointerCaptureLost += (_, _) => EndDrag();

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
        Children.Add(tabs);
        Children.Add(_list);
    }

    private bool _restoringScroll;

    private void ScrollTo(double offset)
    {
        if (_list.Scroll is not ScrollViewer viewer)
            return;
        _restoringScroll = true;
        viewer.Offset = new Vector(viewer.Offset.X, offset);
        _restoringScroll = false;
    }

    private const double CompactIndent = 12;
    private const double ComfortableIndent = 14;

    /// <summary>Compact: rows about 20 px high with 2 px between them. Comfortable: the theme's own rows.</summary>
    private void ApplyDensity()
    {
        _list.Styles.Clear();
        if (!_shell.Explorer.Comfortable)
        {
            _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(MinHeightProperty, 20.0),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(4, 0)),
                    new Setter(MarginProperty, new Thickness(0, 1)),
                },
            });
        }
        // A new template makes the list draw its rows again in the new layout.
        _list.ItemTemplate = new FuncDataTemplate<ExplorerNode>((node, _) => node is null ? new TextBlock() : Row(node));
    }

    private Control BuildTabStrip()
    {
        var explorer = _shell.Explorer;
        var strip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), Spacing = 2 };
        var buttons = new Dictionary<ExplorerTab, ToggleButton>();
        foreach (var tab in Enum.GetValues<ExplorerTab>())
        {
            var button = new ToggleButton { Padding = new Thickness(8, 2), FontSize = 12 };
            Avalonia.Automation.AutomationProperties.SetAutomationId(button, "ExplorerTab" + tab);
            button.Click += (_, _) =>
            {
                explorer.SelectedTab = tab;
                button.IsChecked = true;
            };
            buttons[tab] = button;
            strip.Children.Add(button);
        }
        void Refresh()
        {
            foreach (var (tab, button) in buttons)
            {
                var label = explorer.TabLabel(tab);
                button.Content = label;
                Avalonia.Automation.AutomationProperties.SetName(button, label);
                button.IsChecked = tab == explorer.SelectedTab;
            }
        }
        explorer.PropertyChanged += (_, _) => Refresh();
        Refresh();
        return strip;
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

    // Drag to reparent or reorder (spec 6 §5), kept inside the list with pointer capture rather than
    // the system drag and drop, since rows never leave the explorer.
    private const double DragThreshold = 4;
    private ExplorerNode? _dragSource;
    private Point _dragStart;
    private bool _dragging;
    private ListBoxItem? _dropIndicator;
    private (ExplorerNode Target, ExplorerDropPosition Position)? _drop;

    private static ExplorerNode? NodeAt(ListBox list, Point point, out ListBoxItem? item)
    {
        item = (list.InputHitTest(point) as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return item?.DataContext as ExplorerNode;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        EndDrag();
        if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed)
            return;
        var node = NodeAt(_list, e.GetPosition(_list), out _);
        if (node is not null && _shell.Explorer.CanDrag(node))
            (_dragSource, _dragStart) = (node, e.GetPosition(_list));
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSource is not { } source)
            return;
        var point = e.GetPosition(_list);
        if (!_dragging)
        {
            if (Math.Abs(point.X - _dragStart.X) < DragThreshold && Math.Abs(point.Y - _dragStart.Y) < DragThreshold)
                return;
            _dragging = true;
            e.Pointer.Capture(_list);
        }

        var target = NodeAt(_list, point, out var item);
        _drop = null;
        if (target is not null && item is not null)
        {
            var position = DropPosition(target, e.GetPosition(item).Y / Math.Max(1, item.Bounds.Height));
            if (_shell.Explorer.PlanDrop(source, target, position) is not null)
                _drop = (target, position);
        }
        ShowIndicator(_drop is null ? null : item, _drop?.Position);
        _list.Cursor = new Cursor(_drop is null ? StandardCursorType.No : StandardCursorType.DragMove);
        e.Handled = true;
    }

    /// <summary>Containers in their middle half; elsewhere the nearer edge.</summary>
    private ExplorerDropPosition DropPosition(ExplorerNode target, double fraction)
    {
        var container = _shell.World.Types.TryGet(target.TypeKey, out var type) && type.IsContainer;
        return container && fraction is >= 0.25 and <= 0.75 ? ExplorerDropPosition.Into
            : fraction < 0.5 ? ExplorerDropPosition.Before
            : ExplorerDropPosition.After;
    }

    private void ShowIndicator(ListBoxItem? item, ExplorerDropPosition? position)
    {
        if (_dropIndicator is not null && _dropIndicator != item)
        {
            _dropIndicator.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BorderThicknessProperty);
            _dropIndicator.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty);
        }
        _dropIndicator = item;
        if (item is null)
            return;
        item.BorderBrush = Brushes.DodgerBlue;
        item.BorderThickness = position switch
        {
            ExplorerDropPosition.Before => new Thickness(0, 2, 0, 0),
            ExplorerDropPosition.After => new Thickness(0, 0, 0, 2),
            _ => new Thickness(2),
        };
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging && _dragSource is { } source && _drop is { } drop)
        {
            e.Handled = true;
            EndDrag();
            _shell.Explorer.Drop(source, drop.Target, drop.Position);
            return;
        }
        // Dropped on the empty part of the Objects tab: onto the screen itself.
        if (_dragging && _dragSource is { } loose && _shell.Explorer.SelectedTab == ExplorerTab.Objects &&
            NodeAt(_list, e.GetPosition(_list), out _) is null)
        {
            e.Handled = true;
            EndDrag();
            _shell.Explorer.DropOnScreen(loose);
            return;
        }
        if (_dragging)
            e.Handled = true;
        EndDrag();
    }

    private void EndDrag()
    {
        (_dragSource, _dragging, _drop) = (null, false, null);
        ShowIndicator(null, null);
        _list.Cursor = null;
    }

    private void Select(ExplorerNode? node)
    {
        if (node is { IsObject: true })
            _shell.SelectedId = node.Id;
        else if (node is { CodeFile: not null })
            _list.SelectedItem = node;
    }

    private const double ChevronWidth = 14;

    /// <summary>▸/▾ for expandable rows (a button, so UI Automation can invoke it); otherwise a spacer.</summary>
    private Control Chevron(ExplorerNode node)
    {
        if (!node.IsExpandable || _shell.Explorer.IsSearching)
            return new Control { Width = ChevronWidth };
        var label = node.Name ?? node.TypeName;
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
        var name = new TextBlock
        {
            Text = (node.Name ?? node.TypeName) + node.CountSuffix,
            FontStyle = node.Name is null ? FontStyle.Italic : FontStyle.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        // Only when unnamed: setting a null Foreground would draw the name with no colour at all.
        if (node.Name is null)
            name.Foreground = Brushes.Gray;
        var compact = !_shell.Explorer.Comfortable;
        var typeText = node.Name is null || node.CodeFile is not null ? "" : node.TypeName;
        if (compact)
        {
            // One line: the name, then the type in a dimmer colour right after it.
            var first = name.Text;
            name.Text = null;
            name.Inlines ??= [];
            name.Inlines.Add(new Avalonia.Controls.Documents.Run(first));
            if (typeText.Length > 0)
                name.Inlines.Add(new Avalonia.Controls.Documents.Run("  " + typeText) { Foreground = Brushes.Gray, FontSize = 11 });
            typeText = "";
        }
        var type = new TextBlock
        {
            Text = typeText,
            FontSize = 11,
            Foreground = Brushes.Gray,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var icon = Icons.Create(node.Icon, compact ? 14 : 16);
        icon.Margin = new Thickness(0, 0, compact ? 4 : 6, 0);
        icon.Foreground = Brushes.DimGray;
        var row = new DockPanel { Margin = new Thickness(node.Depth * (compact ? CompactIndent : ComfortableIndent), 0, 0, 0), Children = { WithDock(Chevron(node), Dock.Left), WithDock(icon, Dock.Left), WithDock(type, Dock.Right), name } };
        ToolTip.SetTip(row, node.CodeFile is null ? $"{node.TypeName} ({node.TypeKey})" : "Shared code file");
        return row;
    }

    /// <summary>The shared object menu (Spec 30 §5); without it the Explorer keeps its own short list.</summary>
    public ObjectMenu? ObjectMenu { get; set; }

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
        var newFile = Item("New code file", () => _shell.SharedCode.Add());
        var renameFile = Item("Rename", () => _ = RenameCodeFileAsync());
        var deleteFile = Item("Delete", () => _ = DeleteCodeFileAsync());
        var menu = new ContextMenu();
        // Objects get their commands, code files theirs; empty space only adds a code file.
        menu.Opening += (_, e) =>
        {
            var node = _list.SelectedItem as ExplorerNode;
            newFile.IsEnabled = _shell.SharedCode.CanAdd;
            menu.ItemsSource = null;
            menu.ItemsSource = node switch
            {
                { IsObject: true } when ObjectMenu is { } shared && node.Id is { } nodeId => MenuEntryItems.Create(shared.For(nodeId)),
                { IsObject: true } => items,
                { CodeFile: not null } => [renameFile, deleteFile, new Separator(), newFile],
                _ => new List<object> { newFile },
            };
        };
        return menu;
    }

    private async Task RenameCodeFileAsync()
    {
        if (_list.SelectedItem is ExplorerNode { CodeFile: { } name } && Dialogs is { } dialogs &&
            await dialogs.PromptTextAsync("Rename code file", "Name", name) is { } newName)
            _shell.SharedCode.Rename(name, newName);
    }

    private async Task DeleteCodeFileAsync()
    {
        if (_list.SelectedItem is ExplorerNode { CodeFile: { } name } && Dialogs is { } dialogs &&
            await dialogs.ConfirmAsync("Delete code file", $"Delete '{name}'? Undo brings it back.", "Delete"))
            _shell.SharedCode.Delete(name);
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
            var item = _shell.SelectedId is { } selected
                ? _shell.Explorer.Nodes.FirstOrDefault(n => n.IsObject && n.Id == selected)
                : _list.SelectedItem is ExplorerNode { CodeFile: { } file } ? _shell.Explorer.Nodes.FirstOrDefault(n => n.CodeFile == file) : null;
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
