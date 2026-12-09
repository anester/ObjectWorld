using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
