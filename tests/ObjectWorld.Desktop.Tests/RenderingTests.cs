using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Headless Avalonia tests: renderer mapping, view reconciliation and input routing.</summary>
public class RenderingTests
{
    [AvaloniaFact]
    public void EveryVisualType_HasARenderer()
    {
        var registry = RendererRegistry.CreateBuiltIn();
        foreach (var type in BuiltInTypes.Definitions().Where(t => t.IsVisual && t.IsUserCreatable))
            Assert.True(registry.Has(type.RenderKey!), $"No renderer for {type.Key}");
    }

    [AvaloniaFact]
    public void ViewHost_CreatesUpdatesAndRemovesViews() // A01 (canvas side)
    {
        var shell = TestApp.CreateShell();
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());

        var label = shell.World.Create<LabelObject>("L");
        var counter = shell.World.Create<CounterObject>();
        var view = Assert.IsType<LabelView>(host.Views[label.Id]);
        Assert.False(host.Views.ContainsKey(counter.Id));
        Assert.Contains(view, host.DesktopCanvas.Children);

        label.Text = "updated";
        label.X = 42;
        Assert.Equal("updated", view.DisplayedText);
        Assert.Equal(42, Canvas.GetLeft(view));

        shell.World.Delete(label.Id);
        Assert.Empty(host.Views);
        Assert.Empty(host.DesktopCanvas.Children);
        Assert.True(view.IsDisposed);
    }

    [AvaloniaFact]
    public void ViewHost_MovesViewsBetweenContainers_AndAppliesZOrder()
    {
        var shell = TestApp.CreateShell();
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var panel = shell.World.Create<PanelObject>();
        var a = shell.World.Create<LabelObject>();
        var b = shell.World.Create<LabelObject>();

        shell.World.ExecuteOrThrow(new ReparentCommand(a.Id, panel.Id));
        var panelView = Assert.IsType<PanelView>(host.Views[panel.Id]);
        Assert.Contains(host.Views[a.Id], panelView.ChildHost.Children);
        Assert.DoesNotContain(host.Views[a.Id], host.DesktopCanvas.Children);

        shell.World.ExecuteOrThrow(new ReparentCommand(b.Id, shell.World.DesktopId, Index: 0));
        Assert.Equal(0, host.Views[b.Id].ZIndex);
        Assert.Equal(1, host.Views[panel.Id].ZIndex);

        shell.World.ExecuteOrThrow(new DeleteCommand(panel.Id, Subtree: true));
        Assert.Equal([b.Id], host.Views.Keys);
    }

    [AvaloniaFact]
    public void WorldReplacement_DisposesAllViews() // A15 (view subscriptions)
    {
        var shell = TestApp.CreateShell();
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var view = host.Views[shell.World.Create<ButtonObject>().Id];

        shell.NewWorld();

        Assert.True(view.IsDisposed);
        Assert.Empty(host.Views);
        Assert.Empty(host.DesktopCanvas.Children);
    }

    [AvaloniaFact]
    public void ButtonClick_FiresOnlyInInteractMode()
    {
        var shell = TestApp.CreateShell();
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var button = shell.World.Create<ButtonObject>();
        var view = Assert.IsType<ButtonView>(host.Views[button.Id]);
        var events = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => events.Add(e);

        view.Click();
        Assert.Empty(events);

        shell.Mode = CanvasMode.Interact;
        view.Click();
        Assert.Equal([new ObjectEvent(button.Id, SlotNames.Click)], events);
    }

    [AvaloniaFact]
    public void DesignModeDrag_MovesObjectThroughRuntime() // A03 (input side)
    {
        var shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        var label = shell.World.Create<LabelObject>();
        label.X = 100;
        label.Y = 100;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var view = window.ViewHost.Views[label.Id];
        var start = view.TranslatePoint(new Point(20, 10), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(30, 15));
        window.MouseMove(start + new Point(60, 40));
        window.MouseUp(start + new Point(60, 40), MouseButton.Left);

        Assert.Equal(label.Id, shell.SelectedId);
        Assert.Equal((160.0, 140.0), (label.X, label.Y));
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void InteractMode_PointerDoesNotDragOrSelect()
    {
        var shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        var note = shell.World.Create<NoteObject>();
        note.X = 100;
        note.Y = 100;
        shell.Mode = CanvasMode.Interact;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var start = window.ViewHost.Views[note.Id].TranslatePoint(new Point(20, 10), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(60, 40));
        window.MouseUp(start + new Point(60, 40), MouseButton.Left);

        Assert.Null(shell.SelectedId);
        Assert.Equal(100, note.X);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ClosingWithUnsavedChanges_Prompts_AndCancelKeepsWindowOpen()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var dialogs = new FakeDialogs();
        dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Cancel);
        dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Discard);
        var document = new DocumentViewModel(shell, scripting, new Persistence.WorldFileStore(), dialogs,
            new DocumentOptions { RecoveryDirectory = Path.Combine(Path.GetTempPath(), "objectworld-tests", "recovery") });
        var window = new MainWindow(shell, scripting, RendererRegistry.CreateBuiltIn(), document);
        window.Show();
        shell.World.Create<NoteObject>();

        window.CloseAndFlush();
        Assert.True(window.IsVisible);
        Assert.False(shell.World.IsClosed);

        window.CloseAndFlush();
        Assert.False(window.IsVisible);
        Assert.True(shell.World.IsClosed);
        Assert.Equal(2, dialogs.UnsavedPrompts);
    }

    [AvaloniaFact]
    public void MainWindow_BuildsAndClosesCleanly()
    {
        var shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        shell.CreateFromPalette(TypeKeys.Panel);
        shell.CreateFromPalette(TypeKeys.Clock);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        window.CloseAndFlush();
        Assert.Empty(window.ViewHost.Views);
    }
}
