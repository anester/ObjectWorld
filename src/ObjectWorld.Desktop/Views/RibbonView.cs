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
    private (PointerPressedEventArgs Args, string Payload, Point At)? _pressedTool;

    private readonly IDialogService? _dialogs;

    private readonly Border _dropFrame;

    /// <summary>True while a tool is dragged over the ribbon and would be taken: the ribbon shows an accent frame so the target is clear (Spec 40.17).</summary>
    public bool IsDropTarget { get; private set; }

    private void ShowDropTarget(bool on)
    {
        IsDropTarget = on;
        _dropFrame.BorderBrush = on ? Brushes.DodgerBlue : Brushes.Transparent;
        _dropFrame.Background = on ? new SolidColorBrush(Color.FromArgb(0x14, 0x1E, 0x90, 0xFF)) : Brushes.Transparent;
    }

    public RibbonView(RibbonViewModel ribbon, IDialogService? dialogs = null)
    {
        _ribbon = ribbon;
        _dialogs = dialogs;

        var row = new Grid { MinHeight = 36, Background = Brushes.Transparent };
        row.Children.Add(_emptyHint);
        row.Children.Add(_items);
        var scroller = new ScrollViewer
        {
            Content = row,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _dropFrame = new Border { Margin = new Thickness(8, 4, 8, 6), Child = scroller, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4) };
        Content = _dropFrame;

        ContextMenu = BuildRibbonMenu();
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            var payload = ToolDrag.PayloadOf(e);
            e.DragEffects = payload is not null && (payload.StartsWith(ToolDrag.TypePrefix, StringComparison.Ordinal) ||
                payload.StartsWith(ToolDrag.CategoryPrefix, StringComparison.Ordinal) || payload.StartsWith(ToolDrag.RibbonPrefix, StringComparison.Ordinal) ||
                payload.StartsWith(ToolDrag.SectionToolPrefix, StringComparison.Ordinal))
                ? DragDropEffects.Copy | DragDropEffects.Move : DragDropEffects.None;
            ShowDropTarget(e.DragEffects != DragDropEffects.None);
            e.Handled = true;
        });
        DragDrop.AddDragLeaveHandler(this, (_, _) => ShowDropTarget(false));
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            ShowDropTarget(false);
            if (ToolDrag.PayloadOf(e) is { } payload && DropPayload(payload, e.GetPosition(_items).X))
                e.Handled = true;
        });
        AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => { _pressed = null; _pressedTool = null; }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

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
    /// Drops a dragged tool, category or ribbon item at a horizontal position in the item row. On a section's button
    /// it goes inside the section, at the end; between entries it goes on the ribbon itself, before the first
    /// item whose middle is to the right of it (Spec 33 §4). Returns false for data that isn't ours or can't go there.
    /// </summary>
    public bool DropPayload(string payload, double x)
    {
        if (SectionAt(x) is { } section)
            return DropIntoSection(payload, section, null);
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
        if (ParseSectionTool(payload) is { } source)
        {
            // Dragged out of a section onto the ribbon: the tool moves there.
            if (_ribbon.Sections.GetValueOrDefault(source.Section)?.Tools is not { } tools || source.Index >= tools.Count || !_ribbon.AddTool(tools[source.Index], index))
                return false;
            _ribbon.RemoveFromSection(source.Section, tools[source.Index]);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Drops onto a section: a tool or category from the Tools panel is added (at <paramref name="at"/>, or the end), a tool
    /// from the ribbon moves in, a tool of another section moves over, and one of its own is reordered.
    /// </summary>
    public bool DropIntoSection(string payload, string section, int? at)
    {
        if (payload.StartsWith(ToolDrag.TypePrefix, StringComparison.Ordinal))
            return _ribbon.AddToSection(section, RibbonViewModel.CreateId(payload[ToolDrag.TypePrefix.Length..]), at);
        if (payload.StartsWith(ToolDrag.CategoryPrefix, StringComparison.Ordinal))
            return _ribbon.AddCategoryToSection(section, payload[ToolDrag.CategoryPrefix.Length..]) > 0;
        if (payload.StartsWith(ToolDrag.RibbonPrefix, StringComparison.Ordinal) && int.TryParse(payload[ToolDrag.RibbonPrefix.Length..], out var from) &&
            from >= 0 && from < _ribbon.Items.Count)
        {
            var item = _ribbon.Items[from];
            if (item.Kind == RibbonItemKind.Tool && _ribbon.AddToSection(section, item.Key, at))
            {
                _ribbon.RemoveItem(from);
                return true;
            }
            if (item.Kind == RibbonItemKind.Category)
                return _ribbon.AddCategoryToSection(section, item.Key) > 0;
            return false;
        }
        if (ParseSectionTool(payload) is { } source && _ribbon.Sections.GetValueOrDefault(source.Section)?.Tools is { } tools && source.Index < tools.Count)
        {
            if (source.Section == section)
                return _ribbon.MoveInSection(section, source.Index, at ?? tools.Count);
            var tool = tools[source.Index];
            if (!_ribbon.AddToSection(section, tool, at))
                return false;
            _ribbon.RemoveFromSection(source.Section, tool);
            return true;
        }
        return false;
    }

    private static (string Section, int Index)? ParseSectionTool(string payload)
    {
        if (!payload.StartsWith(ToolDrag.SectionToolPrefix, StringComparison.Ordinal))
            return null;
        var rest = payload[ToolDrag.SectionToolPrefix.Length..];
        var bar = rest.LastIndexOf('|');
        return bar > 0 && int.TryParse(rest[(bar + 1)..], out var index) && index >= 0 ? (rest[..bar], index) : null;
    }

    /// <summary>The section whose button is at this horizontal position, or null (between entries or on something else).</summary>
    public string? SectionAt(double x)
    {
        for (var i = 0; i < _items.Children.Count && i < _ribbon.Items.Count; i++)
        {
            var bounds = _items.Children[i].Bounds;
            if (_ribbon.Items[i].Kind == RibbonItemKind.Section && x >= bounds.X && x <= bounds.Right)
                return _ribbon.Items[i].Key;
        }
        return null;
    }

    // ---- Sections (Spec 33 §3) ----

    /// <summary>Asks for a name and adds a section at the end of the ribbon; a bad name is explained and refused.</summary>
    public async Task<bool> AddSectionAsync()
    {
        if (_dialogs is null || await _dialogs.PromptTextAsync("Add section", "Name", "") is not { } name)
            return false;
        return await Report(_ribbon.AddSection(name));
    }

    public async Task<bool> RenameSectionAsync(string section)
    {
        if (_dialogs is null || await _dialogs.PromptTextAsync("Rename section", "Name", section) is not { } name)
            return false;
        return await Report(_ribbon.RenameSection(section, name));
    }

    /// <summary>Asks what to do with the tools, then deletes the section. Closing the question keeps everything.</summary>
    public async Task<bool> DeleteSectionAsync(string section)
    {
        if (_dialogs is null)
            return false;
        const string Keep = "Keep its tools on the ribbon";
        const string Remove = "Remove them too";
        var choice = await _dialogs.ChooseAsync("Delete section", $"Delete the section '{section}'?", [Keep, Remove]);
        if (choice is null)
            return false;
        _ribbon.DeleteSection(section, keepTools: choice == Keep);
        return true;
    }

    private async Task<bool> Report(string? error)
    {
        if (error is null)
            return true;
        if (_dialogs is not null)
            await _dialogs.ShowErrorAsync("Ribbon", error);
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
        if (_pressedTool is { } tool && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            var at = e.GetPosition(this);
            if (Math.Abs(at.X - tool.At.X) >= DragThreshold || Math.Abs(at.Y - tool.At.Y) >= DragThreshold)
            {
                _pressedTool = null;
                _ = ToolDrag.StartAsync(tool.Args, tool.Payload);
            }
            return;
        }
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
        var addSection = new MenuItem { Header = "Add section…" };
        addSection.Click += async (_, _) => await AddSectionAsync();
        var menu = new ContextMenu { ItemsSource = new object[] { addSection, separator, labels, new Separator(), reset } };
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
            case RibbonItemKind.Section:
                var section = new DropDownButton
                {
                    Content = _ribbon.IconsOnly ? Icons.Create(item.Icon!) : Icons.WithText(item.Icon!, item.Key),
                    Tag = item.Key,
                    Margin = new Thickness(2),
                    Padding = new Thickness(10, 4),
                    Flyout = SectionFlyout(item),
                };
                Avalonia.Automation.AutomationProperties.SetName(section, item.Key);
                ToolTip.SetTip(section, item.Key);
                control = section;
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
        var entries = new List<object>();
        if (item.Kind == RibbonItemKind.Section)
        {
            var rename = new MenuItem { Header = "Rename…" };
            rename.Click += async (_, _) => await RenameSectionAsync(item.Key);
            var icon = new MenuItem { Header = "Change icon", ItemsSource = SectionIcons.Select(name =>
            {
                var choice = new MenuItem { Header = name, Icon = Icons.Create(name) };
                choice.Click += (_, _) => _ribbon.SetSectionIcon(item.Key, name);
                return choice;
            }).ToList() };
            var delete = new MenuItem { Header = "Delete…" };
            delete.Click += async (_, _) => await DeleteSectionAsync(item.Key);
            entries.AddRange([rename, icon, new Separator(), left, right, new Separator(), delete]);
        }
        else
        {
            if (item.Kind == RibbonItemKind.Category)
            {
                var copy = new MenuItem { Header = "Copy to a section" };
                copy.Click += async (_, _) => await Report(_ribbon.CopyCategoryToSection(item.Key, index + 1));
                entries.Add(copy);
            }
            entries.AddRange([remove, left, right]);
        }
        control.ContextMenu = new ContextMenu { ItemsSource = entries };
        return control;
    }

    /// <summary>The icons offered for a section: every icon the app has.</summary>
    private static IReadOnlyList<string> SectionIcons => [.. Icons.Names.Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// A section's list: its tools, or "Drag tools here" while it is empty. A tool's right-click has Remove, the tools
    /// can be dragged out or to reorder, and a drop on a tool puts the dragged one before it (Spec 33 §4).
    /// </summary>
    private MenuFlyout SectionFlyout(RibbonItem item)
    {
        var commands = item.Group!.Commands;
        var items = new List<object>();
        if (commands.Count == 0)
        {
            var hint = new MenuItem { Header = "Drag tools here", IsEnabled = false };
            Avalonia.Automation.AutomationProperties.SetName(hint, "Drag tools here");
            items.Add(hint);
        }
        IReadOnlyList<string> tools = _ribbon.Sections.GetValueOrDefault(item.Key)?.Tools ?? [];
        foreach (var menuItem in MenuItems(commands))
        {
            var command = commands[items.Count];
            var at = tools.ToList().IndexOf(command.Id);
            var remove = new MenuItem { Header = "Remove from section" };
            remove.Click += (_, _) => _ribbon.RemoveFromSection(item.Key, command.Id);
            menuItem.ContextMenu = new ContextMenu { ItemsSource = new[] { remove } };
            DragDrop.SetAllowDrop(menuItem, true);
            DragDrop.AddDragOverHandler(menuItem, (_, e) => { e.DragEffects = DragDropEffects.Move | DragDropEffects.Copy; e.Handled = true; });
            DragDrop.AddDropHandler(menuItem, (_, e) =>
            {
                if (ToolDrag.PayloadOf(e) is { } payload && DropIntoSection(payload, item.Key, at))
                    e.Handled = true;
            });
            menuItem.AddHandler(PointerPressedEvent, (_, e) => _pressedTool = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? (e, ToolDrag.SectionToolPrefix + item.Key + "|" + at, e.GetPosition(this)) : null,
                Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            items.Add(menuItem);
        }
        return new MenuFlyout { ItemsSource = items };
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
