using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Values;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The Window container (Spec 10 §2): a 28px title bar with the icon, the title and the minimize,
/// maximize/restore and close buttons (each only when its <c>can…</c> property is true), above a
/// client area that holds the children. The active window (the frontmost one shown) has an accent
/// title bar.
/// </summary>
public sealed class WindowView : ObjectView
{
    public const double TitleBarHeight = 28;

    private static readonly IBrush ActiveBar = new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xD0));
    private static readonly IBrush InactiveBar = new SolidColorBrush(Color.FromRgb(0xE3, 0xE6, 0xEA));
    private static readonly IBrush ActiveText = Brushes.White;
    private static readonly IBrush InactiveText = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));

    private readonly ScrollingChildHost _scroll;
    private readonly Border _titleBar;
    private readonly ContentControl _icon = new() { Width = 16, Height = 16, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold };
    private readonly Border _frame;

    public WindowView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _scroll = new ScrollingChildHost(context, id);
        MinimizeButton = TitleButton("─", "Minimize");
        MaximizeButton = TitleButton("□", "Maximize");
        CloseButton = TitleButton("✕", "Close");
        var buttons = _buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { MinimizeButton, MaximizeButton, CloseButton } };
        DockPanel.SetDock(buttons, Dock.Right);
        DockPanel.SetDock(_icon, Dock.Left);
        _titleBar = new Border
        {
            Height = TitleBarHeight,
            Child = new DockPanel { Children = { buttons, _icon, _title } },
        };
        DockPanel.SetDock(_titleBar, Dock.Top);
        _frame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB0)),
            BorderThickness = new Thickness(1),
            Background = Brushes.White,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 8, Color = Color.FromArgb(0x40, 0, 0, 0) }),
            Child = new DockPanel { Children = { _titleBar, _scroll.Viewer } },
        };
        SetContent(_frame);
        _tileTitle = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = Brushes.Black };
        IconTile = new DesktopIconTile(this) { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4), Children = { _tileIcon, _tileTitle }, IsVisible = false, Background = Brushes.Transparent, Focusable = true };
        IconTile.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Context.Mode == CanvasMode.Interact)
            {
                RestoreFromIcon();
                e.Handled = true;
            }
        };
        SetContent(IconTile);
        MinimizeButton.Click += (_, _) => SetState(WindowStates.Minimized);
        MaximizeButton.Click += (_, _) => ToggleMaximize();
        CloseButton.Click += async (_, _) => await CloseAsync();
        // Spec 30 §2: right-click on the title bar opens the window commands in interact mode; design mode uses the canvas menu.
        var titleMenu = new ContextMenu();
        titleMenu.Opening += (_, e) =>
        {
            e.Cancel = Context.Mode != CanvasMode.Interact;
            titleMenu.ItemsSource = WindowMenu().ItemsSource;
        };
        _titleBar.ContextMenu = titleMenu;
        Context.PropertyChanged += OnModeChanged;
        AddHandler(PointerPressedEvent, OnIconPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnInteractPressed, RoutingStrategies.Tunnel);
        PointerMoved += OnIconMoved;
        PointerReleased += OnIconReleased;
        PointerMoved += OnInteractMoved;
        PointerReleased += OnInteractReleased;
    }

    private static int _openCounter;

    /// <summary>Counts up as windows are created, so the taskbar can list them in the order they opened.</summary>
    public int OpenOrder { get; } = ++_openCounter;

    /// <summary>True when the world's taskbar is on and this is interact mode: minimized windows go to the bar.</summary>
    private bool TaskbarOn => Context.Mode == CanvasMode.Interact && (Context as ShellViewModel)?.TaskbarOn == true;

    /// <summary>The taskbar button's click (Spec 15 §2): restore if minimized; minimize if active; else bring to front.</summary>
    public void ToggleFromTaskbar()
    {
        if (Snapshot is not { } s)
            return;
        if (State(s) == WindowStates.Minimized)
        {
            RestoreFromIcon();
            BringToFront();
        }
        else if (IsActive && s.GetProperty(PropertyKeys.CanMinimize).AsBool())
            SetState(WindowStates.Minimized);
        else
            BringToFront();
    }

    /// <summary>The window's title and icon name, for the taskbar.</summary>
    public string TaskbarTitle => Snapshot?.GetProperty(PropertyKeys.Title).AsString() ?? "";

    public string TaskbarIcon => Snapshot is { } s && Icons.Has(s.GetProperty(PropertyKeys.Icon).AsString()) ? s.GetProperty(PropertyKeys.Icon).AsString() : "Window";

    public const double TileWidth = 80;
    public const double TileHeight = 90;

    private readonly ContentControl _tileIcon = new() { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _tileTitle;

    /// <summary>The desktop icon shown instead of the window while it is minimized (Spec 10 §4).</summary>
    public DesktopIconTile IconTile { get; }

    /// <summary>The window's state for automation: its windowState, or "closed" while hidden.</summary>
    public string CurrentState => Snapshot is not { } s ? "closed"
        : !s.GetProperty(PropertyKeys.Visible).AsBool() ? "closed" : State(s);

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new WindowViewAutomationPeer(this);

    /// <summary>
    /// Alt+Space (Spec 10 §5): the window menu with Restore, Minimize, Maximize and Close, as allowed.
    /// </summary>
    public ContextMenu WindowMenu()
    {
        MenuItem Item(string header, bool enabled, Action action)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }
        var s = Snapshot;
        var state = s is null ? WindowStates.Normal : State(s);
        bool Can(string key) => s is not null && s.GetProperty(key).AsBool();
        var menu = new ContextMenu
        {
            ItemsSource = new object[]
            {
                Item("_Restore", state != WindowStates.Normal, () => { if (state == WindowStates.Minimized) RestoreFromIcon(); else SetState(WindowStates.Normal); }),
                Item("Mi_nimize", Can(PropertyKeys.CanMinimize) && state != WindowStates.Minimized, () => SetState(WindowStates.Minimized)),
                Item("Ma_ximize", Can(PropertyKeys.CanMaximize) && state != WindowStates.Maximized && s is not null && !Docked(s), () => SetState(WindowStates.Maximized)),
                new Separator(),
                Item("_Close", Can(PropertyKeys.CanClose), () => _ = CloseAsync()),
            },
        };
        return menu;
    }

    /// <summary>True while the view shows the desktop icon.</summary>
    public bool ShowsIcon => IconTile.IsVisible;

    public Button MinimizeButton { get; }

    private readonly StackPanel _buttons;
    private readonly List<Button> _extraButtons = [];

    /// <summary>Adds a button before the window's own, e.g. an app instance's menu.</summary>
    public Button AddTitleButton(string glyph, string name)
    {
        var button = TitleButton(glyph, name);
        button.Foreground = _title.Foreground;
        _buttons.Children.Insert(_extraButtons.Count, button);
        _extraButtons.Add(button);
        return button;
    }
    public Button MaximizeButton { get; }
    public Button CloseButton { get; }

    /// <summary>The title bar, which the user drags to move the window in interact mode.</summary>
    public Control TitleBar => _titleBar;

    public override Canvas ChildHost => _scroll.Canvas;

    public string DisplayedTitle => _title.Text ?? "";

    /// <summary>True when this is the frontmost shown window of its container.</summary>
    public bool IsActive { get; private set; }

    /// <summary>True while the canvas is in interact mode, where window commands work.</summary>
    public bool IsInteractive => Context.Mode == CanvasMode.Interact;

    private static Button TitleButton(string glyph, string name)
    {
        var button = new Button
        {
            Content = glyph,
            Width = 34,
            Height = TitleBarHeight,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, name);
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var title = snapshot.GetProperty(PropertyKeys.Title).AsString();
        _title.Text = title;
        ControlViews.SetAutomationName(_frame, title, snapshot);
        var icon = snapshot.GetProperty(PropertyKeys.Icon).AsString();
        _icon.Content = Icons.Create(Icons.Has(icon) ? icon : "Window", 16);
        MinimizeButton.IsVisible = snapshot.GetProperty(PropertyKeys.CanMinimize).AsBool();
        MaximizeButton.IsVisible = snapshot.GetProperty(PropertyKeys.CanMaximize).AsBool() &&
            snapshot.GetProperty(PropertyKeys.Dock).AsString() == DockModes.None;
        CloseButton.IsVisible = snapshot.GetProperty(PropertyKeys.CanClose).AsBool();
        var maximized = snapshot.GetProperty(PropertyKeys.WindowState).AsString() == WindowStates.Maximized;
        MaximizeButton.Content = maximized ? "❐" : "□";
        Avalonia.Automation.AutomationProperties.SetName(MaximizeButton, maximized ? "Restore" : "Maximize");

        _tileIcon.Content = Icons.Create(Icons.Has(icon) ? icon : "Window", 48);
        _tileTitle.Text = title;
        var state = State(snapshot);
        var minimized = state == WindowStates.Minimized;
        // With the taskbar on, a minimized window lives only on the bar (Spec 15 §2): no desktop icon.
        var onTaskbar = minimized && TaskbarOn;
        IconTile.IsVisible = minimized && !onTaskbar;
        _frame.IsVisible = !minimized;
        Avalonia.Automation.AutomationProperties.SetName(IconTile, title);
        var shown = snapshot.GetProperty(PropertyKeys.Visible).AsBool();
        // A closed (hidden) window shows nowhere in interact mode; in design mode it is dimmed so it can be edited.
        Opacity = onTaskbar ? 0 : shown ? 1 : Context.Mode == CanvasMode.Design ? 0.4 : 0;
        IsHitTestVisible = !onTaskbar && (shown || Context.Mode == CanvasMode.Design);
        PlaceSelf(snapshot);

        IsActive = IsFrontmost(Context.World, snapshot);
        _titleBar.Background = IsActive ? ActiveBar : InactiveBar;
        _title.Foreground = IsActive ? ActiveText : InactiveText;
        foreach (var button in _extraButtons.Concat([MinimizeButton, MaximizeButton, CloseButton]))
            button.Foreground = _title.Foreground;
        _icon.Foreground = _title.Foreground;
        _scroll.Apply(snapshot);
    }

    protected override bool TakesPartInDocking(ObjectSnapshot snapshot) => State(snapshot) == WindowStates.Normal;

    // Above anything else a container holds, in the order the user (or a script) last brought them forward.
    private const int FloatingZIndex = 200_000;
    private const int MaximizedZIndex = 100_000;
    private static int _stackTop;
    private int _stackOrder = ++_stackTop;
    private ObjectId[] _siblingsAbove = [];

    public override bool CoversNativeSurfaces => IsHitTestVisible;

    public override void Activate()
    {
        if (Context.Mode == CanvasMode.Interact)
            BringToFront();
    }

    /// <summary>
    /// In interact mode a window floats above everything else in its container, the app windows
    /// included, newest or last used on top. In design mode (and as a desktop icon) it keeps its place
    /// among its siblings, except that a maximized one goes above them.
    /// </summary>
    private void Stack(ObjectSnapshot snapshot)
    {
        if (snapshot.ParentId is not { } parent || Context.World.TryGetSnapshot(parent) is not { } container)
            return;
        var index = container.Children.IndexOf(Id);
        // Moved to the front by a script or an undo: windows that were above it are now below.
        if (index == container.Children.Length - 1 && _siblingsAbove.Any(container.Children.Contains))
            _stackOrder = ++_stackTop;
        _siblingsAbove = [.. container.Children.Skip(index + 1)];
        var state = State(snapshot);
        ZIndex = Context.Mode == CanvasMode.Interact && state != WindowStates.Minimized ? FloatingZIndex + _stackOrder
            : state == WindowStates.Maximized ? MaximizedZIndex + index
            : index;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // A change of z-order alone runs no layout pass, which native surfaces watch to see what covers them.
        if (change.Property == ZIndexProperty)
            InvalidateArrange();
    }

    /// <summary>A minimized window sits at its icon slot; a maximized one fills its container's client area, above its siblings.</summary>
    private void PlaceSelf(ObjectSnapshot snapshot)
    {
        var state = State(snapshot);
        if (state == WindowStates.Maximized && Parent is Canvas host)
        {
            var area = DockHost.For(host)?.Area ?? host.Bounds.Size;
            var padding = snapshot.ParentId is { } p && Context.World.TryGetSnapshot(p) is { } container &&
                container.Properties.TryGetValue(PropertyKeys.Padding, out var pad) ? pad.AsDouble() : 0;
            Canvas.SetLeft(this, padding);
            Canvas.SetTop(this, padding);
            Width = Math.Max(0, area.Width - 2 * padding);
            Height = Math.Max(0, area.Height - 2 * padding);
        }
        else if (state == WindowStates.Minimized)
        {
            var (x, y) = IconPosition(Context.World, snapshot, Parent is Canvas c ? (DockHost.For(c)?.Area.Height ?? c.Bounds.Height) : 0);
            Canvas.SetLeft(this, x);
            Canvas.SetTop(this, y);
            Width = TileWidth;
            Height = TileHeight;
        }
        Stack(snapshot);
    }

    /// <summary>
    /// Where a minimized window's icon goes: at iconX/iconY when set, else the next free 80 × 90 slot in a
    /// grid along the container's left edge, top to bottom, then the next column.
    /// </summary>
    public static (double X, double Y) IconPosition(WorldRuntime world, ObjectSnapshot window, double containerHeight)
    {
        if (window.GetProperty(PropertyKeys.IconX) is { IsNull: false } ix && window.GetProperty(PropertyKeys.IconY) is { IsNull: false } iy)
            return (ix.AsDouble(), iy.AsDouble());
        var slot = 0;
        if (window.ParentId is { } parent && world.TryGetSnapshot(parent) is { } container)
        {
            foreach (var id in container.Children)
            {
                if (id == window.Id)
                    break;
                if (world.TryGetSnapshot(id) is { TypeKey: TypeKeys.Window } other &&
                    other.GetProperty(PropertyKeys.WindowState).AsString() == WindowStates.Minimized &&
                    other.GetProperty(PropertyKeys.Visible).AsBool() && other.GetProperty(PropertyKeys.IconX).IsNull)
                    slot++;
            }
        }
        var rows = Math.Max(1, (int)((containerHeight - 8) / TileHeight));
        return (8 + slot / rows * TileWidth, 8 + slot % rows * TileHeight);
    }

    /// <summary>
    /// The close button (Spec 10 §4): Closing runs first and may cancel; then the window is hidden or
    /// deleted as closeAction says, and Closed is raised. False when cancelled.
    /// </summary>
    public async Task<bool> CloseAsync()
    {
        if (Snapshot is not { } s || !s.GetProperty(PropertyKeys.CanClose).AsBool())
            return false;
        var answer = Context.RaiseCancellableAsync(Id, SlotNames.Closing);
        var cancelled = await Task.WhenAny(answer, Task.Delay(TimeSpan.FromSeconds(10))) == answer && answer.Result;
        if (cancelled || Snapshot is not { } now)
            return false;
        var deleting = now.GetProperty(PropertyKeys.CloseAction).AsString() == CloseActions.Delete;
        Context.RaiseObjectEvent(Id, SlotNames.Closed);
        var result = deleting
            ? Context.RunUserEdit(new DeleteCommand(Id, Subtree: true))
            : Context.RunUserEdit(new SetPropertyCommand(Id, PropertyKeys.Visible, WorldValue.Of(false)));
        return result.Succeeded;
    }

    private Canvas? _host;

    // Hidden windows are dimmed in design mode and invisible in interact mode.
    private void OnModeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IRenderContext.Mode) or nameof(ShellViewModel.TaskbarOn) && !IsDisposed && Snapshot is { } s)
            Apply(s);
    }

    public override void Dispose()
    {
        Context.PropertyChanged -= OnModeChanged;
        base.Dispose();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _host = Parent as Canvas;
        if (_host is not null)
            _host.SizeChanged += OnHostSizeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_host is not null)
            _host.SizeChanged -= OnHostSizeChanged;
        _host = null;
        base.OnDetachedFromVisualTree(e);
    }

    // A maximized window follows its container's size, including a stretched desktop (Spec 8).
    private void OnHostSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (Snapshot is { } s && State(s) != WindowStates.Normal)
            PlaceSelf(s);
    }

    // ---- The desktop icon: double-click (interact) restores, dragging stores iconX/iconY ----

    private (Point Pointer, double X, double Y)? _iconDrag;
    private (double X, double Y)? _iconPreview;

    /// <summary>Restores a minimized window to the state it had before (the icon's double-click or Enter).</summary>
    public void RestoreFromIcon()
    {
        if (Snapshot is { } s && State(s) == WindowStates.Minimized)
            SetState(s.GetProperty(PropertyKeys.RestoreState).AsString());
    }

    private void OnIconPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Snapshot is not { } s || State(s) != WindowStates.Minimized || Parent is not Visual container || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        e.Handled = true; // the icon handles itself in both modes, so the window's own geometry isn't dragged
        if (Context.Mode == CanvasMode.Design)
            Context.SelectedId = Id;
        else if (e.ClickCount == 2)
        {
            RestoreFromIcon();
            return;
        }
        _iconDrag = (e.GetPosition(container), Canvas.GetLeft(this), Canvas.GetTop(this));
        _iconPreview = null;
        e.Pointer.Capture(this);
    }

    private void OnIconMoved(object? sender, PointerEventArgs e)
    {
        if (_iconDrag is not { } drag || Parent is not Visual container)
            return;
        var delta = e.GetPosition(container) - drag.Pointer;
        var (x, y) = (Math.Round(Math.Max(0, drag.X + delta.X)), Math.Round(Math.Max(0, drag.Y + delta.Y)));
        Canvas.SetLeft(this, x);
        Canvas.SetTop(this, y);
        _iconPreview = (x, y);
        e.Handled = true;
    }

    private void OnIconReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_iconDrag is null)
            return;
        _iconDrag = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (_iconPreview is { } p)
            Context.RunUserEdit(new SetPropertiesCommand(Id, new Dictionary<string, WorldValue>
            {
                [PropertyKeys.IconX] = WorldValue.Of(p.X),
                [PropertyKeys.IconY] = WorldValue.Of(p.Y),
            }));
    }

    // ---- Interact mode (Spec 10 §3): move by the title bar, resize by the edges, bring to front ----

    private (WindowEdges Edges, DockRect Start, Point Pointer)? _drag;
    private DockRect? _preview;

    private ObjectSnapshot? Snapshot => Context.World.IsClosed ? null : Context.World.TryGetSnapshot(Id);

    private static DockRect Stored(ObjectSnapshot s) => new(
        s.GetProperty(PropertyKeys.X).AsDouble(), s.GetProperty(PropertyKeys.Y).AsDouble(),
        s.GetProperty(PropertyKeys.Width).AsDouble(), s.GetProperty(PropertyKeys.Height).AsDouble());

    private bool Docked(ObjectSnapshot s) => s.GetProperty(PropertyKeys.Dock).AsString() != DockModes.None;

    private string State(ObjectSnapshot s) => s.GetProperty(PropertyKeys.WindowState).AsString();

    /// <summary>Moves the window to the top of its container's z-order, as one user edit.</summary>
    public void BringToFront()
    {
        if (Snapshot is not { ParentId: { } parent } snapshot || Context.World.TryGetSnapshot(parent) is not { } container)
            return;
        // Even when it is already the last of its siblings, an app window may be above it.
        _stackOrder = ++_stackTop;
        Stack(snapshot);
        if (container.Children.Length > 0 && container.Children[^1] != Id)
            Context.RunUserEdit(new ReparentCommand(Id, parent, container.Children.Length - 1));
    }

    /// <summary>Sets <c>windowState</c> as a user edit and raises StateChanged.</summary>
    public void SetState(string state)
    {
        if (Snapshot is not { } s || State(s) == state)
            return;
        var values = new Dictionary<string, WorldValue> { [PropertyKeys.WindowState] = WorldValue.Of(state) };
        if (state == WindowStates.Minimized)
            values[PropertyKeys.RestoreState] = WorldValue.Of(State(s));
        if (Context.RunUserEdit(new SetPropertiesCommand(Id, values)).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.StateChanged, WorldValue.Of(state));
    }

    /// <summary>The title bar's double-click: maximize, or restore.</summary>
    public void ToggleMaximize()
    {
        if (Snapshot is not { } s || Docked(s) || !s.GetProperty(PropertyKeys.CanMaximize).AsBool())
            return;
        SetState(State(s) == WindowStates.Maximized ? WindowStates.Normal : WindowStates.Maximized);
    }

    private void OnInteractPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Context.Mode != CanvasMode.Interact || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Snapshot is not { } s || Parent is not Visual container)
            return;
        BringToFront();
        var pos = e.GetPosition(this);
        var onButton = e.Source is Visual v && (v.FindAncestorOfType<Button>(includeSelf: true) is { } b) && (b == MinimizeButton || b == MaximizeButton || b == CloseButton || _extraButtons.Contains(b));
        var onTitle = pos.Y <= TitleBarHeight && !onButton;
        var normal = State(s) == WindowStates.Normal;
        var edges = s.GetProperty(PropertyKeys.CanResize).AsBool() && !Docked(s) && normal
            ? WindowDrag.EdgesAt(pos.X, pos.Y, Bounds.Width, Bounds.Height) : WindowEdges.None;
        if (onTitle && edges == WindowEdges.None && e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        var start = Stored(s);
        if (edges == WindowEdges.None)
        {
            if (!onTitle || !s.GetProperty(PropertyKeys.CanMove).AsBool() || Docked(s))
                return;
            if (State(s) == WindowStates.Maximized)
            {
                // Like Windows: dragging a maximized window's title bar restores it under the pointer.
                SetState(WindowStates.Normal);
                var at = e.GetPosition(container);
                start = start with { X = Math.Round(at.X - start.Width / 2), Y = Math.Max(0, Math.Round(at.Y - TitleBarHeight / 2)) };
            }
        }
        _drag = (edges, start, e.GetPosition(container));
        _preview = null;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnInteractMoved(object? sender, PointerEventArgs e)
    {
        if (_drag is not { } drag || Parent is not Visual container || Snapshot is not { } s)
            return;
        var delta = e.GetPosition(container) - drag.Pointer;
        var bounds = WindowDrag.Apply(drag.Edges, drag.Start, delta.X, delta.Y,
            s.GetProperty(PropertyKeys.MinWidth).AsDouble(), s.GetProperty(PropertyKeys.MinHeight).AsDouble(),
            container.Bounds.Width, container.Bounds.Height);
        // Only the view moves while dragging; the world changes once, on release.
        Canvas.SetLeft(this, bounds.X);
        Canvas.SetTop(this, bounds.Y);
        Width = bounds.Width;
        Height = bounds.Height;
        _preview = bounds;
        e.Handled = true;
    }

    private void OnInteractReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is not { } drag)
            return;
        _drag = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (_preview is not { } b || Snapshot is not { } s)
            return;
        var was = Stored(s);
        var values = new Dictionary<string, WorldValue>();
        if (b.X != was.X) values[PropertyKeys.X] = WorldValue.Of(b.X);
        if (b.Y != was.Y) values[PropertyKeys.Y] = WorldValue.Of(b.Y);
        if (b.Width != was.Width) values[PropertyKeys.Width] = WorldValue.Of(b.Width);
        if (b.Height != was.Height) values[PropertyKeys.Height] = WorldValue.Of(b.Height);
        if (values.Count == 0 || !Context.RunUserEdit(new SetPropertiesCommand(Id, values)).Succeeded)
        {
            Apply(s); // put the view back where the world says
            return;
        }
        if (values.ContainsKey(PropertyKeys.X) || values.ContainsKey(PropertyKeys.Y))
            Context.RaiseObjectEvent(Id, SlotNames.Moved, WorldValue.Map([new("x", WorldValue.Of(b.X)), new("y", WorldValue.Of(b.Y))]));
        if (values.ContainsKey(PropertyKeys.Width) || values.ContainsKey(PropertyKeys.Height))
            Context.RaiseObjectEvent(Id, SlotNames.Resized, WorldValue.Map([new("width", WorldValue.Of(b.Width)), new("height", WorldValue.Of(b.Height))]));
    }

    /// <summary>The frontmost window of its container that is shown and not minimized.</summary>
    public static bool IsFrontmost(WorldRuntime world, ObjectSnapshot window)
    {
        if (window.ParentId is not { } parent || world.TryGetSnapshot(parent) is not { } container)
            return false;
        for (var i = container.Children.Length - 1; i >= 0; i--)
        {
            if (world.TryGetSnapshot(container.Children[i]) is { TypeKey: TypeKeys.Window } sibling &&
                sibling.GetProperty(PropertyKeys.Visible).AsBool() &&
                sibling.GetProperty(PropertyKeys.WindowState).AsString() != WindowStates.Minimized)
                return sibling.Id == window.Id;
        }
        return false;
    }
}
