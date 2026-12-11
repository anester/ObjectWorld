using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The taskbar along the bottom of the desktop (Spec 15): a Start button with the world's apps, one button
/// for each open window (app instances and the world's own Windows, in the order they opened) and a clock.
/// It is there only when the world's <c>taskbar</c> setting is on; in design mode it is a dimmed placeholder.
/// </summary>
public sealed class TaskbarView : Border
{
    public const double BarHeight = 34;
    private const double MinButtonWidth = 64;
    private const double MaxButtonWidth = 170;

    private static readonly IBrush Active = new SolidColorBrush(Color.FromRgb(0xC9, 0xDB, 0xF5));
    private static readonly IBrush Idle = new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xF9));

    private readonly ShellViewModel _shell;
    private readonly Func<IEnumerable<WindowView>> _windows;
    private readonly Func<DateTimeOffset> _now;
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _clock = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), FontSize = 13 };
    private readonly Button _start = new() { Content = "⊞ Start", VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(2) };
    private readonly DispatcherTimer _timer;
    private string _signature = "";

    public TaskbarView(ShellViewModel shell, Func<IEnumerable<WindowView>> windows, Func<DateTimeOffset>? now = null)
    {
        _shell = shell;
        _windows = windows;
        _now = now ?? (() => DateTimeOffset.Now);
        Height = BarHeight;
        Background = new SolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xEA));
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB0));
        BorderThickness = new Thickness(0, 1, 0, 0);
        AutomationProperties.SetName(this, "Taskbar");
        AutomationProperties.SetAutomationId(this, "Taskbar");
        AutomationProperties.SetName(_start, "Start");
        AutomationProperties.SetName(_clock, "Clock");

        _start.Click += (_, _) => ShowStartMenu();
        DockPanel.SetDock(_start, Dock.Left);
        DockPanel.SetDock(_clock, Dock.Right);
        _scroller = new ScrollViewer
        {
            Content = _buttons,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Child = new DockPanel { Children = { _start, _clock, _scroller } };

        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ShellViewModel.TaskbarOn) or nameof(ShellViewModel.Mode))
                Refresh();
        };
        _shell.WorldChanged += (_, _) => Dispatcher.UIThread.Post(() => Refresh(), DispatcherPriority.Background);
        _scroller.SizeChanged += (_, _) => Refresh(force: true);
        // Windows change in a world of their own for app instances, so the bar also looks on a timer.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _timer.Tick += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>The button of a window, for tests and automation.</summary>
    public IReadOnlyList<Button> WindowButtons => [.. _buttons.Children.OfType<Button>()];

    public Button StartButton => _start;

    public string ClockText => _clock.Text ?? "";

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _timer.Start();
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Redraws the clock and, when windows opened, closed, changed title or state, the buttons.</summary>
    public void Refresh(bool force = false)
    {
        var on = _shell.TaskbarOn;
        IsVisible = on;
        if (!on)
            return;
        var design = _shell.Mode == CanvasMode.Design;
        Opacity = design ? 0.55 : 1;
        IsHitTestVisible = !design;
        _clock.Text = _now().ToString("HH:mm");

        var windows = design ? [] : _windows()
            .Where(w => w.IsInteractive && w.CurrentState != "closed")
            .OrderBy(w => w.OpenOrder).ToList();
        var signature = string.Join('|', windows.Select(w => $"{w.OpenOrder}:{w.TaskbarTitle}:{w.CurrentState}:{w.IsActive}:{w.TaskbarIcon}"));
        if (!force && signature == _signature)
            return;
        _signature = signature;
        _buttons.Children.Clear();
        var width = windows.Count == 0 ? MaxButtonWidth
            : Math.Clamp((_scroller.Bounds.Width - 4) / windows.Count - 2, MinButtonWidth, MaxButtonWidth);
        foreach (var window in windows)
            _buttons.Children.Add(CreateButton(window, width));
    }

    private Button CreateButton(WindowView window, double width)
    {
        var minimized = window.CurrentState == WindowStates.Minimized;
        var active = window.IsActive && !minimized;
        var title = window.TaskbarTitle;
        var button = new Button
        {
            Width = width,
            Margin = new Thickness(0, 3),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = active ? Active : Idle,
            BorderBrush = active ? new SolidColorBrush(Color.FromRgb(0x2F, 0x6F, 0xD0)) : new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xCC)),
            Opacity = minimized ? 0.75 : 1,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new ContentControl { Content = Icons.Create(window.TaskbarIcon, 16), Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontStyle = minimized ? FontStyle.Italic : FontStyle.Normal },
                },
            },
        };
        AutomationProperties.SetName(button, title);
        AutomationProperties.SetHelpText(button, minimized ? "Minimized" : active ? "Active" : "Open");
        ToolTip.SetTip(button, title);
        button.Click += (_, _) =>
        {
            window.ToggleFromTaskbar();
            Refresh();
        };
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsRightButtonPressed)
            {
                e.Handled = true;
                window.WindowMenu().Open(button);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return button;
    }

    /// <summary>The apps of the world, newest launcher last; clicking one launches it.</summary>
    public IReadOnlyList<(Core.ObjectId Id, string Title)> Apps() =>
        [.. _shell.DocumentWorld.CaptureSnapshot().Objects.Values
            .Where(o => o.TypeKey == TypeKeys.App)
            .Select(o => (o.Id, o.GetProperty(PropertyKeys.Title).AsString() is { Length: > 0 } t ? t : o.Name ?? "App"))
            .OrderBy(a => a.Item2, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The Start menu's entries: one per app, or a disabled note when there are none.</summary>
    public IReadOnlyList<MenuItem> StartMenuItems()
    {
        var items = new List<MenuItem>();
        foreach (var (id, title) in Apps())
        {
            var item = new MenuItem { Header = title };
            AutomationProperties.SetName(item, title);
            var target = id;
            item.Click += (_, _) => _shell.AppLauncher?.Invoke(target);
            items.Add(item);
        }
        if (items.Count == 0)
            items.Add(new MenuItem { Header = "No apps in this world", IsEnabled = false });
        return items;
    }

    private void ShowStartMenu() =>
        new ContextMenu { ItemsSource = StartMenuItems(), Placement = PlacementMode.TopEdgeAlignedLeft }.Open(_start);
}
