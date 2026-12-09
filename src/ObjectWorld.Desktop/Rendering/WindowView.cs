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
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { MinimizeButton, MaximizeButton, CloseButton } };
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
        AddHandler(PointerPressedEvent, OnInteractPressed, RoutingStrategies.Tunnel);
        PointerMoved += OnInteractMoved;
        PointerReleased += OnInteractReleased;
    }

    public Button MinimizeButton { get; }
    public Button MaximizeButton { get; }
    public Button CloseButton { get; }

    /// <summary>The title bar, which the user drags to move the window in interact mode.</summary>
    public Control TitleBar => _titleBar;

    public override Canvas ChildHost => _scroll.Canvas;

    public string DisplayedTitle => _title.Text ?? "";

    /// <summary>True when this is the frontmost shown window of its container.</summary>
    public bool IsActive { get; private set; }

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

        IsActive = IsFrontmost(Context.World, snapshot);
        _titleBar.Background = IsActive ? ActiveBar : InactiveBar;
        _title.Foreground = IsActive ? ActiveText : InactiveText;
        foreach (var button in new[] { MinimizeButton, MaximizeButton, CloseButton })
            button.Foreground = _title.Foreground;
        _icon.Foreground = _title.Foreground;
        _scroll.Apply(snapshot);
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
        if (Snapshot is not { ParentId: { } parent } || Context.World.TryGetSnapshot(parent) is not { } container)
            return;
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
        var onButton = e.Source is Visual v && (v.FindAncestorOfType<Button>(includeSelf: true) is { } b) && (b == MinimizeButton || b == MaximizeButton || b == CloseButton);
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
