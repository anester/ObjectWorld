using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The world's files (Spec 41 §8): a bar with where you are, a folder tree (when there is room), and a list or icons. The Files pane and
/// the File browser control both show it.
/// </summary>
public sealed class FilesView : DockPanel, IDisposable
{
    /// <summary>Narrower than this, only the list is shown.</summary>
    public const double TreeFrom = 460;

    /// <summary>Icons aren't virtualized: more than this are left to the list.</summary>
    public const int MaxIcons = 500;

    /// <summary>What a drag of files carries: their IDs, one a line.</summary>
    public static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("objectworld-files");

    private const string Columns = "*,90,70,120";
    private readonly FilesViewModel _model;
    private readonly FileViewRegistry _views;
    private readonly UserSettingsStore? _settings;
    private readonly IDialogService _dialogs;
    private readonly TextBox _path = new() { MinWidth = 90 };
    private readonly TextBox _search = new() { PlaceholderText = "Search", Width = 110 };
    private readonly TreeView _tree = new() { MinWidth = 60 };
    private readonly GridSplitter _splitter = new() { Width = 5, ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
    private readonly Grid _body = new() { ColumnDefinitions = new ColumnDefinitions("150,Auto,*") };
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Padding = new Thickness(0) };
    private readonly Grid _header = new() { ColumnDefinitions = new ColumnDefinitions(Columns), Margin = new Thickness(8, 0) };
    private readonly TextBlock _status = new() { Margin = new Thickness(6, 2), FontSize = 12, Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _back, _forward, _up, _new, _import, _bin, _icons;
    private readonly Dictionary<string, IImage> _thumbnails = new(StringComparer.Ordinal);
    private CancellationTokenSource _thumbnailing = new();
    private bool _queued;
    private bool _applying;
    private bool _iconsShown;
    private Point? _pressed;

    public FilesView(FilesViewModel model, FileViewRegistry views, IDialogService dialogs, UserSettingsStore? settings = null)
    {
        (_model, _views, _dialogs, _settings) = (model, views, dialogs, settings);
        _back = Tool("ChevronLeft", "Back", model.Back);
        _forward = Tool("ChevronRight", "Forward", model.Forward);
        _up = Tool("ArrowUp", "Up", model.Up);
        _new = Tool("DocumentAdd", "New", () => { });
        _new.Flyout = new MenuFlyout { ItemsSource = NewItems() };
        _import = Tool("FolderOpen", "Import", () => { });
        _import.Flyout = new MenuFlyout { ItemsSource = new[] { Item("Import a file…", () => _ = _model.ImportFilesAsync()), Item("Import a folder…", () => _ = _model.ImportFolderAsync()) } };
        _icons = Tool("Grid", "List or icons", () => _model.SetIcons(!_model.Icons));
        // What a right-click offers, for touch and for people who don't use a mouse.
        Button? more = null;
        more = Tool("TextBulletList", "Actions for the selected files", () => new MenuFlyout { ItemsSource = ContextItems() }.ShowAt(more!));
        _bin = Tool("Delete", "Recycle bin", () => _model.ShowsRecycleBin = !_model.ShowsRecycleBin);
        AutomationProperties.SetName(_path, "Path");
        AutomationProperties.SetName(_search, "Search files");
        AutomationProperties.SetName(_list, "Files");
        AutomationProperties.SetName(_tree, "Folders");

        _path.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            _model.GoTo(_path.Text ?? "");
            Show();
            e.Handled = true;
        };
        _search.TextChanged += (_, _) =>
        {
            if (!_applying)
                _model.Search = _search.Text ?? "";
        };

        var bar = new WrapPanel { Margin = new Thickness(4, 4, 4, 0) };
        foreach (var control in new Control[] { _back, _forward, _up, _new, _import, _icons, more, _bin, _search })
            bar.Children.Add(control);
        _path.Margin = new Thickness(4, 2);
        foreach (var top in new Control[] { bar, _path })
        {
            SetDock(top, Dock.Top);
            Children.Add(top);
        }
        SetDock(_status, Dock.Bottom);
        Children.Add(_status);

        foreach (var (sort, column) in new[] { (FileSort.Name, 0), (FileSort.Type, 1), (FileSort.Size, 2), (FileSort.Modified, 3) })
        {
            var title = new Button { Tag = sort, Padding = new Thickness(2), Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 12 };
            AutomationProperties.SetName(title, $"Sort by {sort.ToString().ToLowerInvariant()}");
            title.Click += (_, _) => _model.SortBy(sort);
            Grid.SetColumn(title, column);
            _header.Children.Add(title);
        }
        _tree.ItemTemplate = new FuncTreeDataTemplate<FolderNode>((node, _) => new TextBlock { Text = node?.Name }, node => node.Folders);
        _tree.SelectionChanged += (_, _) =>
        {
            if (!_applying && _tree.SelectedItem is FolderNode node)
                _model.GoTo(node.Id);
        };
        var right = new DockPanel();
        SetDock(_header, Dock.Top);
        right.Children.Add(_header);
        right.Children.Add(_list);
        Grid.SetColumn(_splitter, 1);
        Grid.SetColumn(right, 2);
        _body.Children.Add(_tree);
        _body.Children.Add(_splitter);
        _body.Children.Add(right);
        Children.Add(_body);
        _splitter.DragCompleted += (_, _) =>
        {
            _model.TreeWidth = _body.ColumnDefinitions[0].ActualWidth;
        };
        SizeChanged += (_, _) => FitTree();

        _list.ItemTemplate = Row();
        _list.SelectionChanged += (_, _) =>
        {
            if (!_applying)
                _model.Select([.. _list.SelectedItems!.OfType<FileRow>().Select(r => r.Entry.Id)]);
        };
        _list.DoubleTapped += (_, e) =>
        {
            if (RowOf(e.Source) is { } row)
                _model.Open(row.Entry.Id);
        };
        _list.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _list.ContextMenu = new ContextMenu();
        _list.ContextMenu.Opening += (_, _) => _list.ContextMenu.ItemsSource = ContextItems();

        _list.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _pressed = e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed && RowOf(e.Source) is { } row ? e.GetPosition(_list) : null;
            _press = e;
        }, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        _list.AddHandler(PointerReleasedEvent, (_, _) => _pressed = null, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            e.DragEffects = EffectOf(e);
            e.Handled = true;
        });
        DragDrop.AddDropHandler(this, OnDrop);

        _model.Changed += OnModelChanged;
        _model.SelectionChanged += OnModelChanged;
        Show();
    }

    private PointerPressedEventArgs? _press;

    /// <summary>The user's own folders, whose files can be dropped here to copy them. Only the Files pane has it, never a File browser.</summary>
    public PersonalMountsViewModel? Mounted { get; init; }

    /// <summary>The folders the world or app shown asks for, whose files can be dropped here too.</summary>
    public DeclaredMountsViewModel? Declared { get; init; }

    private MountBrowser? MountOf(DragEventArgs e) => PersonalMountsView.IsIn(e, Mounted) ? Mounted : PersonalMountsView.IsIn(e, Declared) ? Declared : null;

    public ListBox List => _list;
    public TreeView Folders => _tree;
    public string Status => _status.Text ?? "";

    private static Button Tool(string icon, string name, Action act)
    {
        var button = new Button { Content = Icons.Create(icon, 14), Padding = new Thickness(6, 4), Margin = new Thickness(0, 0, 2, 2), Background = Brushes.Transparent };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => act();
        return button;
    }

    private static MenuItem Item(string header, Action act, bool enabled = true, string? gesture = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, InputGesture = gesture is null ? null : KeyGesture.Parse(gesture) };
        item.Click += (_, _) => act();
        return item;
    }

    // ---- Showing ----

    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (_queued)
            return;
        _queued = true;
        Dispatcher.UIThread.Post(Show, DispatcherPriority.Normal);
    }

    private void Show()
    {
        _queued = false;
        if (_disposed)
            return;
        _applying = true;
        try
        {
            _path.Text = _model.ShowsRecycleBin ? "Recycle bin" : _model.PathText;
            _path.IsReadOnly = _model.ShowsRecycleBin;
            if (_search.Text != _model.Search)
                _search.Text = _model.Search;
            _back.IsEnabled = _model.CanGoBack;
            _forward.IsEnabled = _model.CanGoForward;
            _up.IsEnabled = _model.CanGoUp;
            _new.IsVisible = _import.IsVisible = _model.CanEdit;
            _bin.IsVisible = _model.AllowEdit;
            _bin.Background = _model.ShowsRecycleBin ? Brushes.LightSteelBlue : Brushes.Transparent;

            var tree = _model.Tree();
            _tree.ItemsSource = new[] { tree };
            if (Chain(tree, _model.Folder) is { } chain)
            {
                _tree.SelectedItem = chain[^1];
                Dispatcher.UIThread.Post(() => Expand(chain), DispatcherPriority.Background);
            }

            if (_iconsShown != _model.Icons)
            {
                _iconsShown = _model.Icons;
                _list.ItemTemplate = _iconsShown ? Tile() : Row();
                _list.ItemsPanel = _iconsShown ? new FuncTemplate<Panel?>(() => new WrapPanel()) : new FuncTemplate<Panel?>(() => new VirtualizingStackPanel());
                ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            }
            _header.IsVisible = !_iconsShown;
            foreach (var title in _header.Children.OfType<Button>())
                title.Content = $"{title.Tag}{(Equals(title.Tag, _model.Sort) ? _model.Descending ? " ▼" : " ▲" : "")}";

            _thumbnailing.Cancel();
            _thumbnailing = new CancellationTokenSource();
            var rows = _model.Rows;
            var shown = _iconsShown && rows.Count > MaxIcons ? [.. rows.Take(MaxIcons)] : rows;
            if (!ReferenceEquals(_list.ItemsSource, shown))
                _list.ItemsSource = shown;
            var selected = _model.Selection.ToHashSet();
            _list.SelectedItems!.Clear();
            if (selected.Count > 0)
                foreach (var row in shown.Where(r => selected.Contains(r.Entry.Id)))
                    _list.SelectedItems.Add(row);
            _status.Text = shown.Count < rows.Count ? $"The first {MaxIcons} of {rows.Count:N0}; use the list or search for the others"
                : rows.Count == 1 ? "1 item" : $"{rows.Count:N0} items";
        }
        finally { _applying = false; }
    }

    private static List<FolderNode>? Chain(FolderNode node, FileId? id)
    {
        if (node.Id == id)
            return [node];
        foreach (var child in node.Folders)
            if (Chain(child, id) is { } rest)
                return [node, .. rest];
        return null;
    }

    private void Expand(List<FolderNode> chain)
    {
        ItemsControl? at = _tree;
        foreach (var node in chain)
        {
            if (at?.ContainerFromItem(node) is not TreeViewItem item)
                return;
            item.IsExpanded = true;
            item.UpdateLayout();
            at = item;
        }
    }

    private void FitTree()
    {
        var room = Bounds.Width >= TreeFrom;
        _tree.IsVisible = _splitter.IsVisible = room;
        _body.ColumnDefinitions[0].Width = new GridLength(room ? Math.Clamp(_model.TreeWidth > 0 ? _model.TreeWidth : 150, 60, Bounds.Width - 200) : 0);
    }

    private FuncDataTemplate<FileRow> Row() => new((row, _) =>
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Background = Brushes.Transparent };
        if (row is null)
            return grid;
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon(row, 14), new TextBlock { Text = row.Name } } };
        if (row.Where.Length > 0)
            name.Children.Add(new TextBlock { Text = row.Where, Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        ToolTip.SetTip(name, row.Name);
        grid.Children.Add(name);
        foreach (var (text, column) in new[] { (row.TypeName, 1), (row.Size, 2), (row.Modified, 3) })
        {
            var cell = new TextBlock { Text = text, FontSize = 12, Foreground = Brushes.Gray, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
        return grid;
    });

    private FuncDataTemplate<FileRow> Tile() => new((row, _) =>
    {
        var panel = new StackPanel { Width = 92, Spacing = 4, Background = Brushes.Transparent };
        if (row is null)
            return panel;
        var picture = new ContentControl { Content = Icon(row, 40), Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(picture);
        panel.Children.Add(new TextBlock { Text = row.Name, FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(panel, row.Name);
        if (!row.Entry.IsFolder)
            ShowThumbnail(row.Entry, picture);
        return panel;
    });

    private async void ShowThumbnail(FileEntry entry, ContentControl into)
    {
        var hash = entry.Content!.Value.Hash;
        if (!_thumbnails.TryGetValue(hash, out var picture))
        {
            picture = await _views.ThumbnailAsync(new FileSnapshotContext(entry, _model.World.Contents), 64, _thumbnailing.Token);
            if (picture is null)
                return;
            if (_disposed)
            {
                (picture as IDisposable)?.Dispose();
                return;
            }
            if (!_thumbnails.TryAdd(hash, picture))
                picture = _thumbnails[hash];
        }
        into.Content = new Image { Source = picture };
    }

    private Control Icon(FileRow row, double size) =>
        Icons.Create(row.Entry.IsFolder ? "FolderOpen" : row.Entry.TypeId switch
        {
            "image" => "Image",
            "table" or "csv" => "Table",
            "csharp" or "sql" or "powershell" or "shell" or "javascript" or "css" => "Code",
            _ => _model.Types.Find(row.Entry.TypeId)?.Icon is { } icon && Icons.Has(icon) ? icon : "Document",
        }, size);

    // ---- Menus and keys ----

    private List<MenuItem> NewItems() =>
    [
        Item("Folder", () => MakeAsync(_model.NewFolder())),
        .. _model.Creatable.Select(type => Item(type.Name, () => MakeAsync(_model.NewFile(type)))),
    ];

    /// <summary>A new file or folder asks for its name at once; Cancel keeps the name it got.</summary>
    private void MakeAsync(FileId? made)
    {
        if (made is not null)
            _ = _model.RenameAsync();
    }

    private List<Control> ContextItems()
    {
        var some = _model.Selection.Count > 0;
        var entry = _model.Selection is [var only] ? _model.Files.Find(only) : null;
        if (_model.ShowsRecycleBin)
            return
            [
                Item("Restore", () => _model.RestoreSelection(), some),
                Item("Remove for good…", () => _ = _model.PurgeAsync(all: false), some),
                new Separator(),
                Item("Empty the recycle bin…", () => _ = _model.PurgeAsync(all: true), _model.Rows.Count > 0),
            ];
        var items = new List<Control> { Item("Open", _model.OpenSelection, some, "Enter") };
        items.AddRange((_model.Sets?.All ?? []).Where(view => _model.SelectedFor(view).Count > 0).Select(view => Item(view.Action, () => _model.OpenTogether(view))));
        if (entry is { IsFolder: false } && _views.Choices(entry.Name, entry.TypeId) is { Count: > 1 } choices)
        {
            var with = new List<MenuItem>();
            foreach (var type in choices)
            {
                with.Add(Item(type.Name, () => _model.Open(entry.Id, type.Id)));
                if (_settings is { } settings)
                    with.Add(Item($"{type.Name}, always for .{WorldPath.ExtensionOf(entry.Name)}", () =>
                    {
                        settings.SetOpenWith(WorldPath.ExtensionOf(entry.Name), type.Id);
                        _model.Open(entry.Id, type.Id);
                    }));
            }
            items.Add(new MenuItem { Header = "Open with…", ItemsSource = with });
        }
        if (_model.IsEditedOutside)
            items.Add(Item("Finish editing", () => _ = _model.FinishOutsideAsync()));
        else if (_model.CanEditOutside)
            items.Add(Item("Edit in another program", () => _ = _model.EditOutsideAsync()));
        items.Add(Item(some ? "Export…" : "Export this folder…", () => _ = _model.ExportAsync()));
        if (_model.CanEdit)
        {
            items.AddRange(
            [
                new MenuItem { Header = "New", ItemsSource = NewItems() },
                new Separator(),
                Item("Cut", _model.Cut, some, "Ctrl+X"),
                Item("Copy", _model.Copy, some, "Ctrl+C"),
                Item("Paste", () => _model.Paste(), _model.CanPaste, "Ctrl+V"),
                Item("Duplicate", () => _model.Duplicate(), some),
                Item("Rename…", () => _ = _model.RenameAsync(), entry is not null, "F2"),
                Item("Delete", () => _model.Delete(), some, "Delete"),
            ]);
            if (entry is not null && !entry.IsFolder)
                items.Add(Item(entry.ReadOnly ? "Allow changes" : "Make read-only", () => _model.SetReadOnly(entry.Id, !entry.ReadOnly)));
        }
        items.Add(new Separator());
        items.Add(Item("Properties", () => _ = _dialogs.ChooseAsync(entry!.Name, _model.Describe(entry.Id), ["Close"]), entry is not null));
        return items;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        Action? act = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter, KeyModifiers.None) => _model.OpenSelection,
            (Key.Back, KeyModifiers.None) => _model.Up,
            (Key.F2, KeyModifiers.None) => () => _ = _model.RenameAsync(),
            (Key.Delete, KeyModifiers.None) => _model.ShowsRecycleBin ? () => _ = _model.PurgeAsync(all: false) : () => _model.Delete(),
            (Key.X, KeyModifiers.Control) => _model.Cut,
            (Key.C, KeyModifiers.Control) => _model.Copy,
            (Key.V, KeyModifiers.Control) => () => _model.Paste(),
            _ => null,
        };
        if (act is null)
            return;
        act();
        e.Handled = true;
    }

    // ---- Dragging ----

    private static FileRow? RowOf(object? source) => (source as StyledElement)?.DataContext as FileRow;

    private async void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is not { } start || _press is not { } press || !_model.CanEdit || _model.Selection.Count == 0)
            return;
        var moved = e.GetPosition(_list) - start;
        if (Math.Abs(moved.X) < 6 && Math.Abs(moved.Y) < 6)
            return;
        _pressed = null;
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(Format, string.Join("\n", _model.Selection.Select(id => id.Value))));
        await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Copy | DragDropEffects.Move);
    }

    /// <summary>The files of a drag that began in a Files pane or File browser; none for any other drag.</summary>
    internal static IReadOnlyList<FileId> FilesOf(DragEventArgs e) =>
        e.DataTransfer.TryGetValue(Format) is { } text ? [.. text.Split('\n').Select(t => Guid.TryParse(t, out var id) ? new FileId(id) : default)] : [];

    private DragDropEffects EffectOf(DragEventArgs e) =>
        !_model.CanEdit ? DragDropEffects.None
        : MountOf(e) is { } mounted ? mounted.CanCopyIntoWorld ? DragDropEffects.Copy : DragDropEffects.None
        : e.DataTransfer.TryGetValue(Format) is not null ? e.KeyModifiers.HasFlag(KeyModifiers.Control) ? DragDropEffects.Copy : DragDropEffects.Move
        : e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        var effect = EffectOf(e);
        if (effect == DragDropEffects.None)
            return;
        e.Handled = true;
        var folder = RowOf(e.Source) is { Entry.IsFolder: true } row ? row.Entry.Id
            : (e.Source as StyledElement)?.DataContext is FolderNode node ? node.Id : _model.Folder;
        if (MountOf(e) is { } mounted)
        {
            _ = mounted.CopyIntoWorldAsync(folder);
            return;
        }
        if (FilesOf(e) is { Count: > 0 } ids)
        {
            // IDs of another world's files aren't found here, so nothing happens to them.
            if (effect == DragDropEffects.Copy)
                _model.CopyTo(ids, folder);
            else
                _model.MoveTo(ids, folder);
            return;
        }
        var paths = (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        _ = _model.ImportAsync(paths, folder);
    }

    private bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        _thumbnailing.Cancel();
        _model.Changed -= OnModelChanged;
        _model.SelectionChanged -= OnModelChanged;
        _list.ItemsSource = null;
        foreach (var picture in _thumbnails.Values)
            (picture as IDisposable)?.Dispose();
        _thumbnails.Clear();
    }
}
