using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using Xunit;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 33 §1 and §2: right-click on the canvas selects what is under the pointer and offers its menu, in both modes.</summary>
public sealed class CanvasContextMenuTests
{
    private static MainWindow Open(out ShellViewModel shell)
    {
        shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void RightClick(MainWindow window, Avalonia.Controls.Control view, Point inside)
    {
        var point = view.TranslatePoint(inside, window)!.Value;
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
    }

    [AvaloniaTheory]
    [InlineData(CanvasMode.Design)]
    [InlineData(CanvasMode.Interact)]
    public void RightClick_SelectsTheObjectUnderThePointer_AndItsMenuHasNoDockToo(CanvasMode mode)
    {
        var window = Open(out var shell);
        var button = shell.World.Create<ButtonObject>("Go");
        button.X = 40;
        button.Y = 40;
        var other = shell.World.Create<LabelObject>("Other");
        other.X = 300;
        other.Y = 300;
        shell.Mode = mode;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        RightClick(window, window.ViewHost.Views[button.Id], new Point(10, 10));

        Assert.Equal(button.Id, shell.SelectedId);
        var entries = window.ViewHost.MenuEntries();
        Assert.Contains(entries, e => e.Header == "Click");
        Assert.Contains(entries, e => e.Header == "Rename");
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RightClick_OnAnObjectInsideAPanel_SelectsTheInnerOne()
    {
        var window = Open(out var shell);
        var panel = shell.World.Create<PanelObject>("Box");
        panel.X = 20;
        panel.Y = 20;
        panel.Width = 300;
        panel.Height = 200;
        var label = shell.World.Create<LabelObject>("Inner");
        shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        label.X = 10;
        label.Y = 10;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        RightClick(window, window.ViewHost.Views[label.Id], new Point(4, 4));

        Assert.Equal(label.Id, shell.SelectedId);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RightClick_OnEmptyDesktop_ClearsTheSelection_AndOffersPasteAndAddHere()
    {
        var window = Open(out var shell);
        var label = shell.World.Create<LabelObject>("Only");
        shell.SelectedId = label.Id;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        RightClick(window, window.ViewHost.DesktopCanvas, new Point(500, 400));

        Assert.Null(shell.SelectedId);
        Assert.Equal(["Paste", "Add here"], window.ViewHost.MenuEntries().Select(e => e.Header));
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void AnObjectWithoutADock_StillGetsAMenu()
    {
        var window = Open(out var shell);
        var timer = shell.World.Create<CounterObject>("Count"); // nonvisual: no dock, no view
        shell.SelectedId = timer.Id;

        Assert.Null(window.ViewHost.SelectedDock());
        Assert.NotEmpty(window.ViewHost.MenuEntries());
        window.CloseAndFlush();
    }
}
