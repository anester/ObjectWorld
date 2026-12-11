using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 15: the taskbar.</summary>
public class TaskbarTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly MainWindow _main;

    public TaskbarTests()
    {
        _main = TestApp.CreateWindow(_shell);
        _main.Show();
        Assert.True(_main.Document.New());
        Pump();
    }

    private void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        _main.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private WindowObject AddWindow(string title)
    {
        var w = _shell.World.Create<WindowObject>(title);
        w.Title = title;
        Pump();
        return w;
    }

    private WindowView View(WindowObject w) => (WindowView)_main.ViewHost.Views[w.Id];

    private void TaskbarOn(bool on)
    {
        _shell.World.Root.SetProperty(PropertyKeys.Taskbar, on);
        Pump();
    }

    [AvaloniaFact]
    public void TheBar_IsOffByDefault_AndShowsWithTheSetting()
    {
        _shell.Mode = CanvasMode.Interact;
        Pump();
        Assert.False(_main.Taskbar.IsVisible);
        TaskbarOn(true);
        Assert.True(_main.Taskbar.IsVisible);
        Assert.Matches(@"^\d\d:\d\d$", _main.Taskbar.ClockText);
    }

    [AvaloniaFact]
    public void Buttons_FollowOpeningOrder_AndClickingMinimizesRestoresAndRaises()
    {
        var a = AddWindow("Alpha");
        var b = AddWindow("Beta");
        TaskbarOn(true);
        _shell.Mode = CanvasMode.Interact;
        Pump();
        _main.Taskbar.Refresh();

        var names = _main.Taskbar.WindowButtons.Select(x => Avalonia.Automation.AutomationProperties.GetName(x)).ToList();
        Assert.Equal(["Alpha", "Beta"], names);

        var alpha = _main.Taskbar.WindowButtons[0];
        alpha.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        Assert.True(View(a).IsActive); // brought to front
        _main.Taskbar.WindowButtons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        Assert.Equal(WindowStates.Minimized, View(a).CurrentState); // active: minimizes
        Assert.False(View(a).IconTile.IsVisible); // no desktop icon with the bar on
        _main.Taskbar.WindowButtons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
        Assert.NotEqual(WindowStates.Minimized, View(a).CurrentState); // minimized: restores
        Assert.True(View(a).IsActive);
        Assert.NotNull(b);
    }

    [AvaloniaFact]
    public void WithTheBarOff_AMinimizedWindowStillBecomesADesktopIcon()
    {
        var a = AddWindow("Alpha");
        _shell.Mode = CanvasMode.Interact;
        View(a).SetState(WindowStates.Minimized);
        Pump();
        Assert.True(View(a).IconTile.IsVisible);
    }

    [AvaloniaFact]
    public void DesignMode_ShowsAPlaceholder_WithoutButtons()
    {
        AddWindow("Alpha");
        TaskbarOn(true);
        _shell.Mode = CanvasMode.Design;
        Pump();
        _main.Taskbar.Refresh();
        Assert.True(_main.Taskbar.IsVisible);
        Assert.Empty(_main.Taskbar.WindowButtons);
    }

    [AvaloniaFact]
    public void StartMenu_ListsTheWorldsApps()
    {
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        Assert.True(_shell.Run(new SetPropertyCommand(app, PropertyKeys.Title, Core.Values.WorldValue.Of("Notes"))).Succeeded);
        Pump();
        Assert.Equal(["Notes"], _main.Taskbar.Apps().Select(a => a.Title));
    }
}
