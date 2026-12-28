using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Views;

/// <summary>Folders of this computer, to look at and to copy from (Spec 42 §3, §4): the user's own, or those a world or an app asks for.</summary>
public sealed class PersonalMountsView : DockPanel
{
    /// <summary>Marks a drag from here. It carries nothing, so whatever else it is dropped on learns nothing.</summary>
    public static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("objectworld-mounted");

    private readonly MountBrowser _model;
    private readonly ComboBox _mounts = new() { PlaceholderText = "No folder", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _search = new() { PlaceholderText = "Search this folder", MinWidth = 90 };
    private readonly TextBlock _path = new() { Margin = new Thickness(6, 2), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Padding = new Thickness(0) };
    private readonly Button _add, _up, _refresh, _more, _cancel;
    private bool _applying;
    private Point? _pressed;
    private PointerPressedEventArgs? _press;

    public PersonalMountsView(MountBrowser model)
    {
        _model = model;
        _add = model is PersonalMountsViewModel personal ? Text("Add folder…", () => _ = personal.AddAsync())
            : Text("Choose folder…", () => _ = model.Current is { } mount ? ((DeclaredMountsViewModel)model).ChooseFolderAsync(mount.Name) : null);
        var of = model is PersonalMountsViewModel ? "on this computer" : "in mounts";
        _up = Text("Up", model.Up);
        _refresh = Text("Refresh", model.Refresh);
        _cancel = Text("Cancel", model.Cancel);
        _more = Text("Actions", () => new MenuFlyout { ItemsSource = Items() }.ShowAt(_more!));
        AutomationProperties.SetName(_mounts, $"Folders {of}");
        AutomationProperties.SetName(_search, $"Search {of}");
        AutomationProperties.SetName(_list, $"Files {of}");

        _mounts.ItemTemplate = new FuncDataTemplate<PersonalMount>((m, _) => new TextBlock { Text = m?.Name });
        _mounts.SelectionChanged += (_, _) =>
        {
            if (!_applying && _mounts.SelectedItem is PersonalMount mount)
                _model.Choose(mount);
        };
        _search.TextChanged += (_, _) =>
        {
            if (!_applying)
                _model.Search = _search.Text ?? "";
        };
        _list.ItemTemplate = new FuncDataTemplate<MountRow>((row, _) =>
        {
            var line = new DockPanel { Background = Brushes.Transparent };
            if (row is null)
                return line;
            var size = new TextBlock { Text = row.Size, FontSize = 12, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
            SetDock(size, Dock.Right);
            line.Children.Add(size);
            line.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { Icons.Create(row.Entry.IsFolder ? "FolderOpen" : "Document", 14), new TextBlock { Text = row.Name }, new TextBlock { Text = row.Where, FontSize = 11, Foreground = Brushes.Gray } },
            });
            ToolTip.SetTip(line, row.Name);
            return line;
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (!_applying)
                _model.Selection = [.. _list.SelectedItems!.OfType<MountRow>()];
        };
        _list.DoubleTapped += (_, e) =>
        {
            if (RowOf(e.Source) is not null)
                _ = _model.OpenAsync();
        };
        _list.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Back) || e.KeyModifiers != KeyModifiers.None)
                return;
            if (e.Key == Key.Enter)
                _ = _model.OpenAsync();
            else
                _model.Up();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _list.ContextMenu = new ContextMenu();
        _list.ContextMenu.Opening += (_, _) => _list.ContextMenu.ItemsSource = Items();
        _list.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _pressed = e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed && RowOf(e.Source) is not null ? e.GetPosition(_list) : null;
            _press = e;
        }, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerReleasedEvent, (_, _) => _pressed = null, RoutingStrategies.Tunnel);

        var bar = new WrapPanel { Children = { _add, _up, _refresh, _more, _search } };
        var foot = new DockPanel { Margin = new Thickness(6, 2) };
        SetDock(_cancel, Dock.Right);
        foot.Children.Add(_cancel);
        foot.Children.Add(_status);
        foreach (var top in new Control[] { _mounts, bar, _path })
        {
            SetDock(top, Dock.Top);
            Children.Add(top);
        }
        SetDock(foot, Dock.Bottom);
        Children.Add(foot);
        Children.Add(_list);

        _model.Changed += (_, _) => Show();
        _model.MountsChanged += (_, _) => Show();
        Show();
    }

    public ListBox List => _list;
    public ComboBox Folders => _mounts;
    public string Status => _status.Text ?? "";

    /// <summary>Whether a drag came from here.</summary>
    internal static bool IsIn(DragEventArgs e, MountBrowser? model) => e.DataTransfer.TryGetValue(Format) is { } mark && mark == model?.DragMark;

    /// <summary>Makes a place where a file of the computer can't be used offer to copy it into the world, and do nothing else.</summary>
    internal static void OfferCopyOn(Control place, MountBrowser model)
    {
        DragDrop.SetAllowDrop(place, true);
        place.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (!IsIn(e, model))
                return;
            e.DragEffects = model.CanCopyIntoWorld ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        place.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (!IsIn(e, model))
                return;
            e.Handled = true;
            _ = model.OfferCopyAsync();
        }, RoutingStrategies.Tunnel);
    }

    private static Button Text(string text, Action act)
    {
        var button = new Button { Content = text, FontSize = 12, Padding = new Thickness(6, 3), Margin = new Thickness(0, 2, 4, 2) };
        button.Click += (_, _) => act();
        return button;
    }

    private void Show()
    {
        _applying = true;
        try
        {
            if (!ReferenceEquals(_mounts.ItemsSource, _model.Mounts))
                _mounts.ItemsSource = _model.Mounts;
            _mounts.SelectedItem = _model.Current;
            if (_search.Text != _model.Search)
                _search.Text = _model.Search;
            var chosen = _model.Current is not null;
            _search.IsVisible = _refresh.IsVisible = _up.IsVisible = _more.IsVisible = chosen;
            _add.IsVisible = _model is PersonalMountsViewModel || (chosen && !_model.HasFolder);
            ToolTip.SetTip(_mounts, _model is DeclaredMountsViewModel asked && _model.Current is { } one ? asked.Declaration(one.Name)?.Purpose : null);
            _up.IsEnabled = _model.CanGoUp;
            _path.Text = _model.Current is { } mount ? _model.Search.Trim().Length > 0 ? $"Found in {mount.Name}" : string.Join(" / ", _model.Folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Prepend(mount.Name)) : "";
            _status.Text = chosen ? _model.Status : _model is DeclaredMountsViewModel ? "The folders this world or app asks for. Choose one to look in it." : "Add a folder of this computer to look in it. Worlds and scripts can't see these.";
            _cancel.IsVisible = _model.IsLoading;
            if (!ReferenceEquals(_list.ItemsSource, _model.Rows))
                _list.ItemsSource = _model.Rows;
        }
        finally { _applying = false; }
    }

    private List<Control> Items()
    {
        static MenuItem Item(string header, Action act, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => act();
            return item;
        }
        var items = new List<Control>
        {
            Item("Open", () => _ = _model.OpenAsync(), _model.Selection.Count == 1),
            Item("Copy into world", () => _ = _model.CopyIntoWorldAsync(), _model.CanCopyIntoWorld),
        };
        items.InsertRange(1, (_model.Sets?.All ?? []).Where(_model.CanOpenTogether).Select(view => Item(view.Action, () => _ = _model.OpenTogetherAsync(view))));
        if (_model.ShowInExplorer is not null)
            items.Add(Item("Show in Windows Explorer", _model.ShowSelectedInExplorer));
        items.Add(new Separator());
        if (_model is PersonalMountsViewModel personal)
        {
            items.Add(Item("Rename this folder's entry…", () => _ = personal.RenameAsync()));
            items.Add(Item("Remove from this list…", () => _ = personal.RemoveAsync()));
        }
        else if (_model is DeclaredMountsViewModel declared && _model.Current is { } mount)
        {
            items.Add(Item("Choose folder…", () => _ = declared.ChooseFolderAsync(mount.Name)));
            items.Add(Item("Forget the folder", () => declared.ClearFolder(mount.Name), _model.HasFolder));
        }
        return items;
    }

    private static MountRow? RowOf(object? source) => (source as StyledElement)?.DataContext as MountRow;

    private async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } start || _press is not { } press || _model.Selection.Count == 0)
            return;
        var moved = e.GetPosition(_list) - start;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6)
            return;
        _pressed = null;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(Format, _model.DragMark));
        await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Copy);
    }

    /// <summary>The Mounts section of the Files pane and of a File browser; there only while something is asked for.</summary>
    internal static Expander Section(DeclaredMountsViewModel model)
    {
        var section = new Expander { Header = "Mounts", HorizontalAlignment = HorizontalAlignment.Stretch, Content = new PersonalMountsView(model) { Height = 240 }, IsVisible = model.Mounts.Count > 0 };
        model.MountsChanged += (_, _) => section.IsVisible = model.Mounts.Count > 0;
        return section;
    }
}
