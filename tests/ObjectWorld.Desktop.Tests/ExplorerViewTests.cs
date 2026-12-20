using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 6 in the explorer view itself: chevrons and dragging rows with the mouse.</summary>
public sealed class ExplorerViewTests
{
    private static (ShellViewModel Shell, Window Window, ListBox List) Open()
    {
        var shell = TestApp.CreateShell();
        var window = new Window { Width = 400, Height = 600, Content = new ExplorerView(shell) };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (shell, window, window.GetLogicalDescendants().OfType<ListBox>().Single());
    }

    private static Point Center(Window window, ListBox list, ObjectId id, double fraction = 0.5)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext is ExplorerNode n && n.Id == id);
        return item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height * fraction), window)!.Value;
    }

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(from + new Point(0, 6));
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void NamedRows_DrawTheirName()
    {
        var (shell, window, list) = Open();
        shell.World.Create<LabelObject>("Greeting");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var name = list.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().FirstOrDefault()?.Text == "Greeting");
        Assert.NotNull(name.Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public void ChevronButton_CollapsesTheRow()
    {
        var (shell, window, list) = Open();
        var panel = shell.World.Create<PanelObject>("P");
        var label = shell.World.Create<LabelObject>("L");
        shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var chevron = list.GetVisualDescendants().OfType<Button>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Collapse P");
        chevron.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.DoesNotContain(label.Id, shell.Explorer.ObjectNodes.Select(n => n.Id));
        window.Close();
    }

    [AvaloniaFact]
    public void DraggingARow_OntoAPanel_Reparents()
    {
        var (shell, window, list) = Open();
        var panel = shell.World.Create<PanelObject>("P");
        var label = shell.World.Create<LabelObject>("L");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Drag(window, Center(window, list, label.Id), Center(window, list, panel.Id));
        Assert.Equal(panel.Id, shell.World.GetSnapshot(label.Id).ParentId);
        Assert.Null(list.Cursor); // the drag is over
        window.Close();
    }

    [AvaloniaFact]
    public void DraggingARow_ToTheTopEdge_Reorders_AndRefusedDropsDoNothing()
    {
        var (shell, window, list) = Open();
        var a = shell.World.Create<LabelObject>("A");
        var b = shell.World.Create<LabelObject>("B");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Drag(window, Center(window, list, b.Id), Center(window, list, a.Id, 0.2));
        Assert.Equal([b.Id, a.Id], shell.World.GetSnapshot(shell.World.DesktopId).Children);

        var revision = shell.World.Revision;
        Drag(window, Center(window, list, a.Id), Center(window, list, b.Id)); // a label accepts no children
        Assert.Equal(revision, shell.World.Revision);
        window.Close();
    }

    [AvaloniaFact]
    public void CompactRows_AreShorterThanComfortableOnes_AndShowTheTypeOnTheSameLine()
    {
        var (shell, window, list) = Open();
        var label = shell.World.Create<LabelObject>("Greeting");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        ListBoxItem Item() => list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext is ExplorerNode n && n.Id == label.Id);
        var compact = Item().Bounds.Height;
        Assert.InRange(compact, 18, 26);
        Assert.True(list.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Inlines?.Count == 2 && t.Inlines.OfType<Avalonia.Controls.Documents.Run>().Any(r => r.Text!.Contains("Label"))), string.Join("|", list.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text + "#" + t.Inlines?.Count)));

        shell.Explorer.Comfortable = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(Item().Bounds.Height > compact);
        window.Close();
    }
    [AvaloniaFact]
    public void DoubleClickingAnApp_OpensTheAppEditor()
    {
        var (shell, window, list) = Open();
        var id = shell.CreateFromPalette(Core.Schema.TypeKeys.App).ObjectId!.Value;
        shell.Explorer.SelectedTab = ExplorerTab.Apps;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var at = Center(window, list, id);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.True(shell.IsEditingApp);
        window.Close();
    }
}
