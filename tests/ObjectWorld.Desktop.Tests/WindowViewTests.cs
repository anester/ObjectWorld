using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 10: the Window container's view.</summary>
public class WindowViewTests
{
    private static MainWindow Open(out ShellViewModel shell)
    {
        shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        Assert.True(window.Document.New());
        Pump(window);
        return window;
    }

    private static void Pump(MainWindow window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static WindowView View(MainWindow window, ObjectHandle obj) => (WindowView)window.ViewHost.Views[obj.Id];

    [AvaloniaFact]
    public void TitleBarButtons_WorkInDesignMode_AndTheCanvasMenuIsShared()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>("Orders");
        Pump(main);
        Assert.Equal(CanvasMode.Design, shell.Mode);
        Assert.NotNull(main.ViewHost.ObjectMenu);
        var view = View(main, w);
        view.MaximizeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(WindowStates.Maximized, shell.World.GetSnapshot(w.Id).GetProperty(PropertyKeys.WindowState).AsString());
        view.MinimizeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(WindowStates.Minimized, shell.World.GetSnapshot(w.Id).GetProperty(PropertyKeys.WindowState).AsString());
        Assert.Contains(main.ViewHost.ObjectMenu!.For(w.Id), e => e.Header == "Restore");
        Assert.NotNull(view.TitleBar.ContextMenu);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheView_HasATitleBar_ButtonsPerCanFlags_AndAClientArea()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>("Orders");
        w.Title = "Orders";
        var label = shell.World.Create<LabelObject>();
        Assert.True(shell.World.Execute(new ReparentCommand(label.Id, w.Id)).Succeeded);
        Pump(main);

        var view = View(main, w);
        Assert.Equal("Orders", view.DisplayedTitle);
        Assert.True(view.MinimizeButton.IsVisible && view.MaximizeButton.IsVisible && view.CloseButton.IsVisible);
        Assert.Same(view.ChildHost, main.ViewHost.Views[label.Id].Parent);
        var clientTop = view.ChildHost!.TranslatePoint(new Avalonia.Point(0, 0), view)!.Value.Y;
        Assert.True(clientTop >= WindowView.TitleBarHeight); // children start below the title bar

        w.SetProperty(PropertyKeys.CanMinimize, false);
        w.SetProperty(PropertyKeys.CanClose, false);
        Pump(main);
        Assert.False(view.MinimizeButton.IsVisible || view.CloseButton.IsVisible);
        w.Dock = DockModes.Left; // a docked window can't be maximized
        Pump(main);
        Assert.False(view.MaximizeButton.IsVisible);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheFrontmostWindow_IsActive()
    {
        var main = Open(out var shell);
        var a = shell.World.Create<WindowObject>();
        var b = shell.World.Create<WindowObject>();
        Pump(main);
        Assert.True(View(main, b).IsActive);
        Assert.False(View(main, a).IsActive);
        a.BringToFront();
        Pump(main);
        Assert.True(View(main, a).IsActive);
        Assert.False(View(main, b).IsActive);
        main.CloseAndFlush();
    }

    [Fact]
    public void Dragging_MovesWithinReach_AndResizesDownToTheMinimum()
    {
        var start = new DockRect(100, 50, 400, 300);
        Assert.Equal(new DockRect(130, 70, 400, 300), WindowDrag.Apply(WindowEdges.None, start, 30, 20, 120, 80, 1600, 1000));
        // The title bar stays reachable: 40px inside on the left and right, never above the top.
        Assert.Equal(-360, WindowDrag.Apply(WindowEdges.None, start, -5000, 0, 120, 80, 1600, 1000).X);
        Assert.Equal(1560, WindowDrag.Apply(WindowEdges.None, start, 5000, 0, 120, 80, 1600, 1000).X);
        Assert.Equal(0, WindowDrag.Apply(WindowEdges.None, start, 0, -500, 120, 80, 1600, 1000).Y);
        Assert.Equal(972, WindowDrag.Apply(WindowEdges.None, start, 0, 5000, 120, 80, 1600, 1000).Y);

        Assert.Equal(new DockRect(100, 50, 450, 300), WindowDrag.Apply(WindowEdges.Right, start, 50, 99, 120, 80, 1600, 1000));
        Assert.Equal(new DockRect(150, 50, 350, 300), WindowDrag.Apply(WindowEdges.Left, start, 50, 0, 120, 80, 1600, 1000));
        Assert.Equal(new DockRect(380, 50, 120, 300), WindowDrag.Apply(WindowEdges.Left, start, 900, 0, 120, 80, 1600, 1000)); // minimum width
        Assert.Equal(new DockRect(100, 50, 400, 80), WindowDrag.Apply(WindowEdges.Bottom, start, 0, -900, 120, 80, 1600, 1000)); // minimum height
        Assert.Equal(new DockRect(100, 40, 410, 310), WindowDrag.Apply(WindowEdges.Top | WindowEdges.Right, start, 10, -10, 120, 80, 1600, 1000));

        Assert.Equal(WindowEdges.Left | WindowEdges.Bottom, WindowDrag.EdgesAt(2, 298, 400, 300));
        Assert.Equal(WindowEdges.None, WindowDrag.EdgesAt(200, 14, 400, 300)); // the title bar
    }

    private static Point At(MainWindow main, Avalonia.Visual view, double x, double y) => view.TranslatePoint(new Point(x, y), main)!.Value;

    [AvaloniaFact]
    public void InteractMode_DraggingTheTitleBar_IsOneCommand_AndClickingBringsToFront()
    {
        var main = Open(out var shell);
        var back = shell.World.Create<WindowObject>("Back");
        back.X = 100;
        back.Y = 100;
        var front = shell.World.Create<WindowObject>("Front");
        front.X = 700;
        front.Y = 100;
        var moved = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => moved.Add(e);
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        var undo = shell.History.Count;

        var view = View(main, back);
        var from = At(main, view, 100, 14);
        main.MouseDown(from, MouseButton.Left);
        main.MouseMove(from + new Point(20, 5));
        main.MouseMove(from + new Point(60, 30));
        Assert.Equal((100.0, 100.0), (back.X, back.Y)); // nothing written during the drag
        main.MouseUp(from + new Point(60, 30), MouseButton.Left);
        Pump(main);

        Assert.Equal((160.0, 130.0), (back.X, back.Y));
        Assert.Equal(back.Id, shell.World.Desktop.Children[^1]); // brought to front by the click
        Assert.Equal(undo + 2, shell.History.Count); // the reorder and one move
        Assert.Contains(moved, e => e.Slot == SlotNames.Moved && e.Target == back.Id);
        Assert.True(View(main, back).IsActive);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void DockedWindows_DontMove_AndDesignModeUsesTheNormalHandles()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>();
        w.X = 300;
        w.Y = 200;
        shell.Mode = CanvasMode.Interact;
        w.Dock = DockModes.Left;
        Pump(main);
        var view = View(main, w);
        var from = At(main, view, 100, 14);
        main.MouseDown(from, MouseButton.Left);
        main.MouseMove(from + new Point(50, 50));
        main.MouseUp(from + new Point(50, 50), MouseButton.Left);
        Pump(main);
        Assert.Equal((300.0, 200.0), (w.X, w.Y));

        // Design mode: the title bar buttons and double-click don't act.
        w.Dock = DockModes.None;
        shell.Mode = CanvasMode.Design;
        Pump(main);
        view.ToggleMaximize(); // the API still works; the pointer path is interact-only
        Assert.Equal(WindowStates.Maximized, w.WindowState);
        w.WindowState = WindowStates.Normal;
        Pump(main);
        var title = At(main, view, 100, 14);
        main.MouseDown(title, MouseButton.Left, RawInputModifiers.None);
        main.MouseUp(title, MouseButton.Left);
        main.MouseDown(title, MouseButton.Left);
        main.MouseUp(title, MouseButton.Left);
        Pump(main);
        Assert.Equal(WindowStates.Normal, w.WindowState);
        Assert.Equal(w.Id, shell.SelectedId);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Minimize_ShowsAnIconInTheNextFreeSlot_AndRestoreReturnsToThePreviousState()
    {
        var main = Open(out var shell);
        var a = shell.World.Create<WindowObject>("A");
        var b = shell.World.Create<WindowObject>("B");
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        View(main, a).SetState(WindowStates.Maximized);
        View(main, a).MinimizeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        View(main, b).MinimizeButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump(main);

        Assert.True(View(main, a).ShowsIcon && View(main, b).ShowsIcon);
        Assert.Equal((8.0, 8.0), (Avalonia.Controls.Canvas.GetLeft(View(main, a)), Avalonia.Controls.Canvas.GetTop(View(main, a))));
        Assert.Equal((8.0, 98.0), (Avalonia.Controls.Canvas.GetLeft(View(main, b)), Avalonia.Controls.Canvas.GetTop(View(main, b))));

        // Dragging an icon stores its place.
        var from = At(main, View(main, b), 40, 30);
        main.MouseDown(from, MouseButton.Left);
        main.MouseMove(from + new Point(100, 50));
        main.MouseUp(from + new Point(100, 50), MouseButton.Left);
        Pump(main);
        Assert.Equal((108.0, 148.0), (b.GetProperty(PropertyKeys.IconX).AsDouble(), b.GetProperty(PropertyKeys.IconY).AsDouble()));

        View(main, a).RestoreFromIcon();
        Pump(main);
        Assert.Equal(WindowStates.Maximized, a.WindowState);
        Assert.False(View(main, a).ShowsIcon);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Maximize_FillsTheContainer_AboveSiblings_AndRestoreKeepsTheStoredBounds()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>();
        w.X = 50;
        w.Y = 60;
        var later = shell.World.Create<LabelObject>();
        shell.World.Desktop.Padding = 10;
        w.Maximize();
        Pump(main);
        var view = View(main, w);
        Assert.Equal((10.0, 10.0, 1580.0, 980.0), (Avalonia.Controls.Canvas.GetLeft(view), Avalonia.Controls.Canvas.GetTop(view), view.Width, view.Height));
        Assert.True(view.ZIndex > main.ViewHost.Views[later.Id].ZIndex);
        Assert.Equal((50.0, 60.0, 420.0, 300.0), (w.X, w.Y, w.Width, w.Height));

        shell.World.Desktop.Width = 1200; // follows the container's size
        Pump(main);
        Assert.Equal(1180, view.Width);

        w.Restore();
        Pump(main);
        Assert.Equal((50.0, 60.0, 420.0, 300.0), (Avalonia.Controls.Canvas.GetLeft(view), Avalonia.Controls.Canvas.GetTop(view), view.Width, view.Height));
        Assert.True(view.ZIndex < main.ViewHost.Views[later.Id].ZIndex);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task Close_CanBeCancelled_HidesOrDeletes()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>();
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        var view = View(main, w);

        shell.CancellableEventRaiser = (_, _) => Task.FromResult(true);
        Assert.False(await view.CloseAsync());
        Assert.True(w.Visible);

        shell.CancellableEventRaiser = (_, _) => Task.FromResult(false);
        Assert.True(await view.CloseAsync());
        Assert.False(w.Visible);
        Pump(main);
        Assert.Equal(0, view.Opacity); // shown nowhere in interact mode
        shell.Mode = CanvasMode.Design;
        Pump(main);
        Assert.True(view.Opacity is > 0 and < 1); // dimmed in design mode

        var temp = shell.World.Create<WindowObject>();
        temp.SetProperty(PropertyKeys.CloseAction, CloseActions.Delete);
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        Assert.True(await View(main, temp).CloseAsync());
        Assert.False(shell.World.Contains(temp.Id));
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Automation_ExposesTheWindowAndItsIcon()
    {
        var main = Open(out var shell);
        var w = shell.World.Create<WindowObject>();
        w.Title = "Notes";
        Pump(main);
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        var view = View(main, w);
        var peer = (WindowViewAutomationPeer)Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(view);
        Assert.Equal("Notes", peer.GetName());
        Assert.Equal(Avalonia.Automation.Peers.AutomationControlType.Window, peer.GetAutomationControlType());
        Assert.Equal(WindowStates.Normal, peer.Value);

        peer.SetValue(WindowStates.Minimized);
        Pump(main);
        Assert.Equal(WindowStates.Minimized, w.WindowState);
        var icon = (DesktopIconAutomationPeer)Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(view.IconTile);
        Assert.Equal("Notes", icon.GetName());
        icon.Invoke();
        Pump(main);
        Assert.Equal(WindowStates.Normal, w.WindowState);
        main.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Keyboard_CtrlTabCycles_AndCtrlF4Closes()
    {
        var main = Open(out var shell);
        var a = shell.World.Create<WindowObject>();
        var b = shell.World.Create<WindowObject>();
        a.SetProperty(PropertyKeys.CloseAction, CloseActions.Hide);
        b.SetProperty(PropertyKeys.CloseAction, CloseActions.Hide);
        Pump(main);
        shell.Mode = CanvasMode.Interact;
        Pump(main);
        Assert.True(View(main, b).IsActive);
        Assert.True(WindowKeys.Handle(main, Key.Tab, KeyModifiers.Control));
        Pump(main);
        Assert.True(View(main, a).IsActive);
        Assert.True(WindowKeys.Handle(main, Key.F4, KeyModifiers.Control));
        for (var i = 0; i < 5; i++) Pump(main);
        Assert.False(a.Visible);
        Assert.False(WindowKeys.Handle(main, Key.F4, KeyModifiers.None));
        main.CloseAndFlush();
    }
}
