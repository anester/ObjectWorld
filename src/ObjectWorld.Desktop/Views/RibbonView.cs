using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The ribbon under the menu bar (Spec 28 §3): what the user put on it, in order: single tools, whole
/// categories as dropdowns, and separators. Drag a tool or category from the Tools panel onto it to add it,
/// drag its items to reorder, right-click to remove them or to reset it.
/// </summary>
public sealed class RibbonView : UserControl
{
    private const double DragThreshold = 6;

    private readonly RibbonViewModel _ribbon;
    private readonly StackPanel _items = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _emptyHint = new()
    {
        Text = "Drag a tool or category from the Tools panel here.",
        Foreground = Brushes.Gray,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0),
    };
    private (PointerPressedEventArgs Args, int Index, Point At)? _pressed;

    public RibbonView(RibbonViewModel ribbon)
    {
        _ribbon = ribbon;

        var row = new Grid { MinHeight = 36, Background = Brushes.Transparent };
        row.Children.Add(_emptyHint);
        row.Children.Add(_items);
        var scroller = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Content = new Border { Margin = new Thickness(8, 4, 8, 6), Child = scroller, Background = Brushes.Transparent };

        ContextMenu = BuildRibbonMenu();
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            var payload = ToolDrag.PayloadOf(e);
            e.DragEffects = payload is not null && (payload.StartsWith(ToolDrag.TypePrefix, StringComparison.Ordinal) ||
                payload.StartsWith(ToolDrag.CategoryPrefix, StringComparison.Ordinal) || payload.StartsWith(ToolDrag.RibbonPrefix, StringComparison.Ordinal))
                ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            if (ToolDrag.PayloadOf(e) is { } payload && DropPayload(payload, e.GetPosition(_items).X))
                e.Handled = true;
        });
        AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => _pressed = null, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        _ribbon.Items.CollectionChanged += (_, _) => Build();
        _ribbon.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RibbonViewModel.Groups) or nameof(RibbonViewModel.IconsOnly))
                Build();
        };
        Build();
    }

    /// <summary>The controls of the shown items, in order.</summary>
    public IReadOnlyList<Control> ItemControls => [.. _items.Children];

    public IReadOnlyList<DropDownButton> GroupButtons => [.. _items.Children.OfType<DropDownButton>()];

    /// <summary>
    /// Drops a dragged tool, category or ribbon item at a horizontal position in the item row: before the first
    /// item whose middle is to the right of it. Returns false for data that isn't ours or can't go there.
    /// </summary>
    public bool DropPayload(string payload, double x)
    {
        var index = IndexAt(x);
        if (payload.StartsWith(ToolDrag.TypePrefix, StringComparison.Ordinal))
            return _ribbon.AddTool(RibbonViewModel.CreateId(payload[ToolDrag.TypePrefix.Length..]), index);
        if (payload.StartsWith(ToolDrag.CategoryPrefix, StringComparison.Ordinal))
            return _ribbon.AddCategory(payload[ToolDrag.CategoryPrefix.Length..], index);
        if (payload.StartsWith(ToolDrag.RibbonPrefix, StringComparison.Ordinal) && int.TryParse(payload[ToolDrag.RibbonPrefix.Length..], out var from))
        {
            _ribbon.MoveItem(from, index ?? _ribbon.Items.Count);
            return true;
        }
        return false;
    }

    private int? IndexAt(double x)
    {
        for (var i = 0; i < _items.Children.Count; i++)
        {
            var bounds = _items.Children[i].Bounds;
            if (x < bounds.X + bounds.Width / 2)
                return i;
        }
        return null;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } press || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - press.At.X) < DragThreshold && Math.Abs(point.Y - press.At.Y) < DragThreshold)
            return;
        _pressed = null;
        _ = ToolDrag.StartAsync(press.Args, ToolDrag.RibbonPrefix + press.Index);
    }

    private ContextMenu BuildRibbonMenu()
    {
        var reset = new MenuItem { Header = "Reset to default" };
        reset.Click += (_, _) => _ribbon.Reset();
        var labels = new MenuItem { Header = "Show icons only" };
        labels.Click += (_, _) => _ribbon.SetIconsOnly(!_ribbon.IconsOnly);
        var separator = new MenuItem { Header = "Add a separator" };
        separator.Click += (_, _) => _ribbon.AddSeparator();
        var menu = new ContextMenu { ItemsSource = new object[] { reset, labels, separator } };
        menu.Opening += (_, _) => labels.Header = _ribbon.IconsOnly ? "Show labels" : "Show icons only";
        return menu;
    }

    private void Build()
    {
        _items.Children.Clear();
        for (var i = 0; i < _ribbon.Items.Count; i++)
            _items.Children.Add(ItemControl(_ribbon.Items[i], i));
        _emptyHint.IsVisible = _ribbon.Items.Count == 0;
    }

    private Control ItemControl(RibbonItem item, int index)
    {
        Control control;
        switch (item.Kind)
        {
            case RibbonItemKind.Category:
                var button = new DropDownButton
                {
                    Content = _ribbon.IconsOnly ? Icons.Create(RibbonGroups.Icon(item.Key)) : Icons.WithText(RibbonGroups.Icon(item.Key), item.Key),
                    Tag = item.Key,
                    Margin = new Thickness(2),
                    Padding = new Thickness(10, 4),
                    Flyout = MenuFor(item.Group!.Commands),
                };
                Avalonia.Automation.AutomationProperties.SetName(button, item.Key);
                ToolTip.SetTip(button, item.Key);
                control = button;
                break;
            case RibbonItemKind.Tool:
                var command = item.Command!;
                var tool = new Button { Content = ToolContent(command), Tag = command.Id, Margin = new Thickness(2) };
                tool.Click += async (_, _) => await _ribbon.ExecuteAsync(command);
                Bind(tool, command);
                Avalonia.Automation.AutomationProperties.SetName(tool, command.Label); // the content is icon + text
                ToolTip.SetTip(tool, command.Description ?? command.Label);
                control = tool;
                break;
            default:
                control = new Border { Width = 1, Margin = new Thickness(6, 6), Background = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), Tag = RibbonViewModel.SeparatorKey };
                break;
        }
        control.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? (e, index, e.GetPosition(this)) : null;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        var remove = new MenuItem { Header = "Remove from ribbon" };
        remove.Click += (_, _) => _ribbon.RemoveItem(index);
        var left = new MenuItem { Header = "Move left" };
        left.Click += (_, _) => _ribbon.MoveItem(index, index - 1);
        var right = new MenuItem { Header = "Move right" };
        right.Click += (_, _) => _ribbon.MoveItem(index, index + 2);
        control.ContextMenu = new ContextMenu { ItemsSource = new[] { remove, left, right } };
        return control;
    }

    /// <summary>Icon and label, the icon alone when the ribbon shows icons only, or just the label when there is no icon.</summary>
    private object ToolContent(ShellCommand command) =>
        command.Icon is { } icon ? _ribbon.IconsOnly ? Icons.Create(icon) : Icons.WithText(icon, command.Label) : command.Label;

    /// <summary>Keeps a control's enabled state following the command while it is shown.</summary>
    private static void Bind(Control control, ShellCommand command)
    {
        void Apply() => control.IsEnabled = command.IsEnabled;
        void OnChanged(object? sender, PropertyChangedEventArgs e) => Apply();
        control.AttachedToVisualTree += (_, _) => { command.PropertyChanged += OnChanged; Apply(); };
        control.DetachedFromVisualTree += (_, _) => command.PropertyChanged -= OnChanged;
        Apply();
    }

    /// <summary>
    /// A menu whose items exist from the start; opening only refreshes their checks and dimming.
    /// (Filling an empty menu while it opens leaves it closed on real windows: the flyout decides it has
    /// nothing to show before the Opening handler runs.)
    /// </summary>
    private MenuFlyout MenuFor(IReadOnlyList<ShellCommand> commands)
    {
        var items = MenuItems(commands);
        var flyout = new MenuFlyout { ItemsSource = items };
        flyout.Opening += (_, _) =>
        {
            _ribbon.RefreshState();
            for (var i = 0; i < items.Count; i++)
                UpdateItem(items[i], commands[i]);
        };
        return flyout;
    }

    private static void UpdateItem(MenuItem item, ShellCommand command)
    {
        item.Opacity = command.IsEnabled ? 1 : 0.45;
        if (command.IsToggle)
            item.IsChecked = command.IsChecked;
    }

    /// <summary>The menu items for a group: label (dimmed when the command can't run now). Items stay enabled so a click still explains why.</summary>
    public IReadOnlyList<MenuItem> MenuItems(IReadOnlyList<ShellCommand> commands) =>
        [.. commands.Select(command =>
        {
            var item = new MenuItem { Header = command.Label, Tag = command.Id, Opacity = command.IsEnabled ? 1 : 0.45 };
            Avalonia.Automation.AutomationProperties.SetName(item, command.Label);
            if (command.Icon is { } icon)
                item.Icon = Icons.Create(icon);
            if (command.IsToggle)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = command.IsChecked;
            }
            if (command.Description is { } description)
                ToolTip.SetTip(item, description);
            item.Click += async (_, _) => await _ribbon.ExecuteAsync(command);
            return item;
        })];
}
