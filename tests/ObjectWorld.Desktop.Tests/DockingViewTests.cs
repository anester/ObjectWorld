using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 9 §4: containers dock their children in the view, without changing the world.</summary>
public class DockingViewTests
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

    private static void Set(ShellViewModel shell, ObjectHandle obj, string key, object value) =>
        Assert.True(shell.Run(new SetPropertyCommand(obj.Id, key, WorldValue.FromObject(value))).Succeeded);

    private static T In<T>(ShellViewModel shell, ObjectHandle parent) where T : ObjectHandle
    {
        var child = shell.World.Create<T>();
        Assert.True(shell.World.Execute(new ReparentCommand(child.Id, parent.Id)).Succeeded);
        return child;
    }

    [AvaloniaFact]
    public void DockedObjects_AreLaidOutOnTheDesktop_InChildOrder()
    {
        var window = Open(out var shell);
        var header = shell.World.Create<LabelObject>();
        var nav = shell.World.Create<LabelObject>();
        var body = shell.World.Create<PanelObject>();
        Set(shell, header, PropertyKeys.Dock, DockModes.Top);
        Set(shell, nav, PropertyKeys.Dock, DockModes.Left);
        Set(shell, body, PropertyKeys.Dock, DockModes.Fill);
        Pump(window);

        var views = window.ViewHost.Views;
        Assert.Equal(new DockRect(0, 0, 1600, 24), views[header.Id].ActualBounds);
        Assert.Equal(new DockRect(0, 24, 120, 976), views[nav.Id].ActualBounds);
        Assert.Equal(new DockRect(120, 24, 1480, 976), views[body.Id].ActualBounds);
        Assert.Equal(new ActualBounds(120, 24, 1480, 976), shell.World.TryGetActualBounds(body.Id));
        Assert.Equal(1480, views[body.Id].Width);
        Assert.Equal(300, body.Width); // stored geometry untouched

        Set(shell, shell.World.Desktop, PropertyKeys.Padding, 10.0);
        Pump(window);
        Assert.Equal(new DockRect(10, 10, 1580, 24), views[header.Id].ActualBounds);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ResizingAContainer_MovesItsDockedChildren_WithoutACommand()
    {
        var window = Open(out var shell);
        var panel = shell.World.Create<PanelObject>();
        var status = In<LabelObject>(shell, panel);
        Set(shell, status, PropertyKeys.Dock, DockModes.Bottom);
        Pump(window);
        var before = window.ViewHost.Views[status.Id].ActualBounds;
        Assert.Equal(24, before.Height);
        Assert.Equal(before.Y + before.Height, window.ViewHost.Views[panel.Id].ChildHost!.Bounds.Height, 1);

        var revision = status.Revision;
        var undo = shell.History.Count;
        Set(shell, panel, PropertyKeys.Width, 500.0);
        Set(shell, panel, PropertyKeys.Height, 400.0);
        Pump(window);
        var after = window.ViewHost.Views[status.Id].ActualBounds;
        Assert.True(after.Width > before.Width);
        Assert.True(after.Y > before.Y);
        Assert.Equal(revision, status.Revision); // the child itself never changed
        Assert.Equal(undo + 2, shell.History.Count); // only the panel's own two edits
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void StretchingTheDesktop_MovesDockedObjects_AndTheWorldStaysClean()
    {
        var window = Open(out var shell);
        var footer = shell.World.Create<LabelObject>();
        Set(shell, footer, PropertyKeys.Dock, DockModes.Bottom);
        shell.World.Desktop.MinWidth = 100;
        shell.World.Desktop.MinHeight = 100;
        shell.World.Root.SetProperty(PropertyKeys.DesktopSize, DesktopSizes.Stretch);
        Pump(window);
        window.Document.SaveNow();
        var saved = shell.World.PersistentRevision;

        window.ViewHost.Viewport = new Avalonia.Size(700, 500);
        Pump(window);
        Assert.Equal(new DockRect(0, 476, 700, 24), window.ViewHost.Views[footer.Id].ActualBounds);
        window.ViewHost.Viewport = new Avalonia.Size(900, 600);
        Pump(window);
        Assert.Equal(new DockRect(0, 576, 900, 24), window.ViewHost.Views[footer.Id].ActualBounds);
        Assert.Equal(saved, shell.World.PersistentRevision);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Undocking_KeepsTheObjectWhereItWasShown_InOneUndoStep()
    {
        var window = Open(out var shell);
        var side = shell.World.Create<LabelObject>();
        side.SetProperty(PropertyKeys.Dock, DockModes.Right); // not recorded, so it doesn't merge with the next edit
        Pump(window);
        Assert.Equal(new DockRect(1480, 0, 120, 1000), window.ViewHost.Views[side.Id].ActualBounds);

        Set(shell, side, PropertyKeys.Dock, DockModes.None);
        Pump(window);
        Assert.Equal((1480.0, 0.0, 120.0, 1000.0), (side.X, side.Y, side.Width, side.Height));
        Assert.Equal(new DockRect(1480, 0, 120, 1000), window.ViewHost.Views[side.Id].ActualBounds);
        Assert.Null(shell.World.TryGetActualBounds(side.Id));

        shell.History.Undo();
        Pump(window);
        Assert.Equal(DockModes.Right, side.GetProperty(PropertyKeys.Dock).AsString());
        Assert.Equal((0.0, 0.0, 120.0, 24.0), (side.X, side.Y, side.Width, side.Height));
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TabsPages_DockSeparately_InTheView()
    {
        var window = Open(out var shell);
        var tabs = shell.World.Create<TabsObject>();
        var first = In<PanelObject>(shell, tabs);
        var second = In<PanelObject>(shell, tabs);
        second.Tab = 1;
        Set(shell, first, PropertyKeys.Dock, DockModes.Fill);
        Set(shell, second, PropertyKeys.Dock, DockModes.Fill);
        Pump(window);
        var a = window.ViewHost.Views[first.Id];
        var b = window.ViewHost.Views[second.Id];
        Assert.False(a.NoRoom || b.NoRoom);
        Assert.Equal(a.ActualBounds, b.ActualBounds);
        Assert.True(a.ActualBounds.Width > 300);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void DesignMode_OnlyTheFreeEdgeHasAHandle()
    {
        var window = Open(out var shell);
        var obj = shell.World.Create<PanelObject>();
        shell.SelectedId = obj.Id;
        var view = window.ViewHost.Views[obj.Id];
        void Dock(string mode)
        {
            Set(shell, obj, PropertyKeys.Dock, mode);
            Pump(window);
        }

        Assert.Equal((HorizontalAlignment.Right, VerticalAlignment.Bottom), (view.ResizeHandle.HorizontalAlignment, view.ResizeHandle.VerticalAlignment));
        Dock(DockModes.Left);
        Assert.True(view.ResizeHandle.IsVisible);
        Assert.Equal((HorizontalAlignment.Right, VerticalAlignment.Center), (view.ResizeHandle.HorizontalAlignment, view.ResizeHandle.VerticalAlignment));
        Dock(DockModes.Bottom);
        Assert.Equal((HorizontalAlignment.Center, VerticalAlignment.Top), (view.ResizeHandle.HorizontalAlignment, view.ResizeHandle.VerticalAlignment));
        Dock(DockModes.Right);
        Assert.Equal(HorizontalAlignment.Left, view.ResizeHandle.HorizontalAlignment);
        Dock(DockModes.Fill);
        Assert.False(view.ResizeHandle.IsVisible);
        window.CloseAndFlush();
    }

    [Theory]
    [InlineData(DockModes.None, 10, 20, 110, 70)]
    [InlineData(DockModes.Left, 10, 20, 110, 50)]
    [InlineData(DockModes.Right, 10, 20, 90, 50)]
    [InlineData(DockModes.Top, 10, 20, 100, 70)]
    [InlineData(DockModes.Bottom, 10, 20, 100, 30)]
    [InlineData(DockModes.Center, 10, 20, 120, 90)]
    public void ResizeDrags_ChangeOnlyTheFreeDimension(string mode, double dx, double dy, double width, double height) =>
        Assert.Equal((width, height), ObjectView.Resized(mode, 100, 50, dx, dy));

    [AvaloniaFact]
    public void TheContextMenu_DocksTheSelection_AndTheInspectorSaysWhenThereIsNoRoom()
    {
        var window = Open(out var shell);
        var fill = shell.World.Create<PanelObject>();
        var late = shell.World.Create<LabelObject>();
        shell.SelectedId = fill.Id;
        Assert.Equal(DockModes.None, window.ViewHost.SelectedDock());
        Assert.True(window.ViewHost.SetDock(DockModes.Fill));
        shell.SelectedId = late.Id;
        Assert.True(window.ViewHost.SetDock(DockModes.Left));
        Pump(window);
        Assert.True(window.ViewHost.Views[late.Id].NoRoom);
        var dockRow = shell.Inspector.Properties.Single(r => r.Key == PropertyKeys.Dock);
        Assert.Equal(DockLayout.NoRoomMessage, dockRow.Note);

        shell.Mode = CanvasMode.Interact;
        Assert.NotNull(window.ViewHost.SelectedDock()); // the menu works in both modes (Spec 33 §1)
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheInspectorsDockPicker_SetsDock()
    {
        var shell = TestApp.CreateShell();
        var label = shell.World.Create<LabelObject>();
        var view = new InspectorView(shell.Inspector);
        var window = new Window { Content = view, Width = 500, Height = 800 };
        window.Show();
        shell.SelectedId = label.Id;
        window.UpdateLayout();
        ToggleButton Button(string mode) => view.GetLogicalDescendants().OfType<ToggleButton>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == $"Dock {mode}");

        Assert.True(Button(DockModes.None).IsChecked);
        Button(DockModes.Top).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(DockModes.Top, label.GetProperty(PropertyKeys.Dock).AsString());
        Assert.True(Button(DockModes.Top).IsChecked);
        Assert.False(Button(DockModes.None).IsChecked);
        window.Close();
    }
}
