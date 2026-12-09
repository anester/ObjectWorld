using Avalonia;
using Avalonia.Headless.XUnit;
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
}
