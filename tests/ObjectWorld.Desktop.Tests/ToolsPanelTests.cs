using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 28 §1: the Tools panel's tree of creatable types.</summary>
public class ToolsPanelTests
{
    private static (ShellViewModel Shell, MainWindow Window) Open()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
        var environment = new WorldEnvironment(new ManualDispatcher(), catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var document = TestApp.CreateDocument(shell, scripting, environment);
        var settings = new UserSettingsStore(null, RibbonViewModel.DefaultFavorites);
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), document, environment, settings: settings) { Width = 1400 };
        window.Show();
        return (shell, window);
    }

    private static ToolsView Panel(MainWindow window)
    {
        var tabs = window.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => i.Content is ContentControl));
        tabs.SelectedIndex = 1; // the Tools tab, next to Explorer
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return window.GetVisualDescendants().OfType<ToolsView>().Single();
    }

    [AvaloniaFact]
    public void TheTree_ListsCreatableTypesByCategory_InTheRibbonsOrder()
    {
        var (_, window) = Open();
        var tree = Panel(window).Tree;
        var names = tree.Items.OfType<TreeViewItem>().Select(i => i.Tag as string).ToList();

        Assert.Contains("Controls", names);
        Assert.True(names.IndexOf("Controls") < names.IndexOf("Time & logic"));
        Assert.DoesNotContain("World", names); // host commands are not tools
        Assert.DoesNotContain("Tools", names);
        var controls = tree.Items.OfType<TreeViewItem>().Single(i => (string?)i.Tag == "Controls");
        Assert.Contains(controls.Items.OfType<TreeViewItem>(), t => Avalonia.Automation.AutomationProperties.GetName(t) == "Label");
        Assert.All(controls.Items.OfType<TreeViewItem>(), t => Assert.IsType<ShellCommand>(t.Tag));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Search_FiltersTools_AndCreateMakesTheObject()
    {
        var (shell, window) = Open();
        var model = new ToolsTreeViewModel(window.Ribbon);
        model.SearchText = "label";
        var tools = model.Categories.SelectMany(c => model.ToolsOf(c.Label)).ToList();
        Assert.NotEmpty(tools);
        Assert.All(tools, t => Assert.True(
            t.Label.Contains("label", StringComparison.OrdinalIgnoreCase) || (t.Description?.Contains("label", StringComparison.OrdinalIgnoreCase) ?? false)
            || t.Category!.Contains("label", StringComparison.OrdinalIgnoreCase)));

        var label = tools.First(t => t.Label == "Label");
        Assert.True(await model.Create(label.Command!));
        Assert.Equal(TypeKeys.Label, shell.SelectedSnapshot!.TypeKey);
        window.Close();
    }

    [AvaloniaFact]
    public void EnterInTheTree_CreatesTheSelectedTool()
    {
        var (shell, window) = Open();
        var panel = Panel(window);
        var controls = panel.Tree.Items.OfType<TreeViewItem>().Single(i => (string?)i.Tag == "Controls");
        var tool = controls.Items.OfType<TreeViewItem>().First(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Label");
        var before = shell.World.CaptureSnapshot().Objects.Count;
        panel.Tree.SelectedItem = tool;
        panel.Tree.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 1, shell.World.CaptureSnapshot().Objects.Count);
        window.Close();
    }

    [Fact]
    public void CreatingAtAPoint_PutsTheObjectThere_OnTheDesktop()
    {
        var shell = TestApp.CreateShell();
        var panel = shell.World.Create<PanelObject>("P");
        shell.SelectedId = panel.Id; // a selected container would otherwise take the new object

        var result = shell.CreateFromPalette(TypeKeys.Label, (123.4, 56.6));

        Assert.True(result.Succeeded);
        var created = shell.World.GetSnapshot(result.ObjectId!.Value);
        Assert.Equal(shell.World.DesktopId, created.ParentId);
        Assert.Equal(123.0, created.GetProperty(PropertyKeys.X).AsDouble());
        Assert.Equal(57.0, created.GetProperty(PropertyKeys.Y).AsDouble());
    }

    [Fact]
    public void TheLeftTab_IsRemembered_AndCtrlD1D2SwitchOrCollapse()
    {
        var path = Path.Combine(Path.GetTempPath(), "objectworld-tests", "tools-tab", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var shell = TestApp.CreateShell();
            using (var panes = new PaneLayoutViewModel(shell, new UserSettingsStore(path, [])))
            {
                Assert.False(panes.LeftTools);
                panes.ToggleLeftTab(true);
                Assert.True(panes.LeftTools);
                Assert.False(panes.LeftCollapsed);
                panes.ToggleLeftTab(true); // already shown: collapses
                Assert.True(panes.LeftCollapsed);
                panes.ToggleLeftTab(false); // opens on the other tab
                Assert.False(panes.LeftCollapsed);
                Assert.False(panes.LeftTools);
                panes.ToggleLeftTab(true);
            }
            using var reopened = new PaneLayoutViewModel(shell, new UserSettingsStore(path, []));
            Assert.True(reopened.LeftTools);
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); } catch (DirectoryNotFoundException) { }
        }
    }
}
