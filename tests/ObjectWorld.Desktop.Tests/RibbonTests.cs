using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The favorites and groups ribbons (docs/ribbon-spec.md).</summary>
public class RibbonTests
{
    /// <summary>One type for each grouping rule, plus a panel and a command.</summary>
    private sealed class DemoExtension : IObjectWorldExtension
    {
        private static ObjectTypeDefinition Type(string key, string name, bool visual, string? category, params string[] capabilities) =>
            new(key, name, isVisual: visual, isUserCreatable: true, ContainmentKind.None, visual ? BuiltInTypes.GeometryProperties(50, 20) : [])
            {
                Category = category,
                Capabilities = [.. capabilities],
            };

        public void Register(IExtensionBuilder builder)
        {
            builder.AddType(Type("demo.db", "Demo connection", false, "Data", DataSources.ConnectionCapability));
            builder.AddType(Type("demo.api", "Demo endpoint", false, "Web", DataSources.ConnectionCapability));
            builder.AddType(Type("demo.query", "Demo query", false, "Data", DataSources.Capability));
            builder.AddType(Type("demo.chart", "Demo chart", true, "Data"));
            builder.AddType(Type("demo.watcher", "File watcher", false, "Computer files"));
            builder.AddType(Type("demo.misc", "Misc", false, null));
            builder.AddPanel(new PanelDefinition("probe", "Probe panel", _ => new TextBlock()));
            builder.AddMenuCommand(new MenuCommandDefinition("hello", "Say hello", (c, _) => { c.ShowStatus("hello"); return Task.CompletedTask; }));
        }
    }

    internal sealed record Setup(ShellViewModel Shell, ScriptingViewModel Scripting, MainWindow Window, UserSettingsStore Settings)
    {
        public RibbonViewModel Ribbon => Window.Ribbon;
    }

    internal static Setup Create(UserSettingsStore? settings = null, double width = 1400)
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("demo", new DemoExtension())]);
        var environment = new WorldEnvironment(new ManualDispatcher(), catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var document = TestApp.CreateDocument(shell, scripting, environment);
        settings ??= new UserSettingsStore(null, RibbonViewModel.DefaultFavorites);
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), document, environment, settings: settings) { Width = width };
        window.Show();
        return new Setup(shell, scripting, window, settings);
    }

    private static string[] Labels(RibbonViewModel ribbon, string group) =>
        [.. ribbon.Groups.Single(g => g.Name == group).Commands.Select(c => c.Label)];

    [AvaloniaFact]
    public void Groups_FollowTheSpec_ConnectionsTogether_QueriesTogether()
    {
        var s = Create();

        Assert.Equal(
            ["World", "Mode", "Edit", "Controls", "Time & logic", "Data views", "Connections", "Queries", "Apps", "Computer files", "Other", "Arrange", "Panels", "Tools"],
            s.Ribbon.Groups.Select(g => g.Name));
        Assert.Equal(["+ Autocomplete box", "+ Button", "+ Check box", "+ Date picker", "+ Document editor", "+ Dropdown", "+ Form", "+ Group box", "+ Hyperlink", "+ Image", "+ Label", "+ Note", "+ Number box", "+ Panel", "+ Progress bar", "+ Radio group", "+ Slider", "+ Source editor", "+ Status light", "+ Tabs", "+ Text box", "+ Window"], Labels(s.Ribbon, "Controls"));
        Assert.Equal(["+ Clock", "+ Counter", "+ Queue", "+ Variable"], Labels(s.Ribbon, "Time & logic"));
        Assert.Equal(["+ Alerts list", "+ Demo chart", "+ File browser", "+ List", "+ Log viewer", "+ Script runner", "+ Stat tile"], Labels(s.Ribbon, "Data views"));
        Assert.Equal(["+ Demo connection", "+ Demo endpoint"], Labels(s.Ribbon, "Connections")); // across categories
        Assert.Equal(["+ Demo query", "+ Document", "+ State table", "+ Text table"], Labels(s.Ribbon, "Queries"));
        Assert.Equal(["+ App", "+ App launcher"], Labels(s.Ribbon, "Apps"));
        Assert.Equal(["+ File watcher"], Labels(s.Ribbon, "Computer files"));
        Assert.Equal(["+ Misc"], Labels(s.Ribbon, "Other"));
        Assert.Equal(["Probe panel"], Labels(s.Ribbon, "Panels"));
        Assert.Equal(["Secrets…", "Say hello"], Labels(s.Ribbon, "Tools"));
        Assert.Equal("New", Labels(s.Ribbon, "World")[0]); // host groups keep their authored order

        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Assert.Equal(s.Ribbon.Groups.Where(g => !RibbonViewModel.IsHostGroup(g.Name)).Select(g => g.Name), view.GroupButtons.Select(b => (string)b.Tag!));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void EveryIconInUse_IsInTheSet()
    {
        var s = Create();
        foreach (var command in s.Ribbon.Commands.Where(c => c.Icon is not null))
            Assert.True(Icons.Has(command.Icon!), $"{command.Id}: unknown icon {command.Icon}");
        foreach (var group in s.Ribbon.Groups)
            Assert.True(Icons.Has(RibbonGroups.Icon(group.Name)), group.Name);
        foreach (var type in s.Shell.World.Types.All.Where(t => t.Icon is not null))
            Assert.True(Icons.Has(type.Icon!), $"{type.Key}: unknown icon {type.Icon}");
        Assert.All(s.Ribbon.Commands.Where(c => !c.Id.StartsWith("create:demo.")), c => Assert.NotNull(c.Icon)); // every built-in command has one
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void DefaultRibbon_IsEveryTypeCategory_InOrder_AndNoHostGroups()
    {
        var s = Create();
        Assert.True(s.Ribbon.IsDefault);
        Assert.All(s.Ribbon.Items, i => Assert.Equal(RibbonItemKind.Category, i.Kind));
        Assert.Equal(
            ["Controls", "Time & logic", "Data views", "Connections", "Queries", "Apps", "Computer files", "Other"],
            s.Ribbon.Items.Select(i => i.Key));
        Assert.DoesNotContain(s.Ribbon.Items, i => RibbonViewModel.IsHostGroup(i.Key));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Edits_AddMoveRemoveAndReset_AreSaved_AndUnavailableToolsAreKept()
    {
        var path = Path.Combine(Path.GetTempPath(), "objectworld-tests", "ribbon", Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var settings = new UserSettingsStore(path, []);
            var s = Create(settings);
            var ribbon = s.Ribbon;

            Assert.True(ribbon.AddTool("create:label", 0)); // before the first item
            Assert.False(ribbon.AddTool("create:label")); // already there
            Assert.False(ribbon.AddTool("world.new")); // only creatable types are tools
            Assert.False(ribbon.AddTool("create:gone.type")); // doesn't exist
            Assert.False(ribbon.AddCategory("Tools")); // host groups live in the menus
            Assert.False(ribbon.AddCategory("Controls")); // already there
            ribbon.AddSeparator(1);
            Assert.False(ribbon.IsDefault);
            Assert.Equal(["create:label", "", "Controls"], ribbon.Items.Take(3).Select(i => i.Kind == RibbonItemKind.Separator ? "" : i.Key));

            ribbon.MoveItem(0, 3); // the label tool moves to before the 3rd item (Controls is index 2)
            Assert.Equal(["", "Controls", "create:label"], ribbon.Items.Take(3).Select(i => i.Kind == RibbonItemKind.Separator ? "" : i.Key));
            ribbon.RemoveItem(0); // the separator
            Assert.Equal(["Controls", "create:label"], ribbon.Items.Take(2).Select(i => i.Key));

            // A saved entry for a tool that is gone stays in the file, hidden.
            var saved = settings.Ribbon.Items!.ToList();
            saved.Insert(1, "tool:create:gone.type");
            settings.SetRibbon(settings.Ribbon with { Items = saved });
            ribbon.MoveItem(0, 2);
            Assert.Contains("tool:create:gone.type", settings.Ribbon.Items!);
            Assert.DoesNotContain(ribbon.Items, i => i.Key == "create:gone.type");

            ribbon.SetIconsOnly(true);
            s.Window.CloseAndFlush();

            var reopened = new UserSettingsStore(path, []).Ribbon; // a restart
            Assert.True(reopened.IconsOnly);
            Assert.Equal(settings.Ribbon.Items, reopened.Items);

            var again = Create(new UserSettingsStore(path, []));
            again.Ribbon.Reset();
            Assert.True(again.Ribbon.IsDefault);
            Assert.False(again.Ribbon.IconsOnly);
            Assert.Equal("Controls", again.Ribbon.Items[0].Key);
            again.Window.CloseAndFlush();
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); } catch (DirectoryNotFoundException) { }
        }
    }

    [AvaloniaFact]
    public void Dropping_ToolsAndCategories_OnTheRibbon_PlacesThemByPosition()
    {
        var s = Create(new UserSettingsStore(null, []));
        s.Window.UpdateLayout();
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var first = view.ItemControls[0];

        Assert.True(view.DropPayload(ToolDrag.TypePrefix + "label", 0)); // left of everything
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("create:label", s.Ribbon.Items[0].Key);
        Assert.True(view.DropPayload(ToolDrag.CategoryPrefix + "Tools", 0) == false); // host group refused
        Assert.True(view.DropPayload(ToolDrag.TypePrefix + "panel", 1e6)); // far right: the end
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("create:panel", s.Ribbon.Items[^1].Key);

        Assert.True(view.DropPayload(ToolDrag.RibbonPrefix + (s.Ribbon.Items.Count - 1), 0)); // drag the panel tool to the front
        Assert.Equal("create:panel", s.Ribbon.Items[0].Key);
        Assert.False(view.DropPayload("something else", 0));
        _ = first;
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task CommandState_FollowsSelectionModeAndTrust()
    {
        var s = Create();
        var delete = s.Ribbon.Find("arrange.delete")!;
        var interact = s.Ribbon.Find("mode.interact")!;
        var trust = s.Ribbon.Find("mode.trust")!;
        Assert.False(delete.IsEnabled);
        Assert.False(trust.IsEnabled); // a new world is trusted

        await s.Ribbon.ExecuteAsync(s.Ribbon.Find("create:label")!);
        Assert.True(delete.IsEnabled);
        await s.Ribbon.ExecuteAsync(delete);
        Assert.False(delete.IsEnabled);
        Assert.DoesNotContain(s.Shell.World.CaptureSnapshot().Objects.Values, o => o.TypeKey == TypeKeys.Label);

        await s.Ribbon.ExecuteAsync(interact);
        Assert.Equal(CanvasMode.Interact, s.Shell.Mode);
        Assert.True(interact.IsChecked);

        s.Scripting.SafeMode = true;
        Assert.True(s.Ribbon.Find("mode.safe")!.IsChecked);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TypeCommands_AreRebuiltForANewWorld()
    {
        var s = Create();
        var before = s.Ribbon.Find("create:demo.chart");
        s.Shell.NewWorld();
        var after = s.Ribbon.Find("create:demo.chart");
        Assert.NotNull(after);
        Assert.NotSame(before, after);
        Assert.Contains(after, s.Ribbon.Groups.Single(g => g.Name == "Data views").Commands);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void View_ToolButtonRunsItsCommand_AndIconsOnlyHidesTheLabel()
    {
        var s = Create();
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        s.Ribbon.AddTool("create:label");

        var label = view.ItemControls.OfType<Button>().Single(b => (string?)b.Tag == "create:label");
        Assert.Equal("+ Label", Avalonia.Automation.AutomationProperties.GetName(label));
        label.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(TypeKeys.Label, s.Shell.SelectedSnapshot?.TypeKey);

        var iconsOnly = () => view.ItemControls.OfType<Button>().Single(b => (string?)b.Tag == "create:label").GetLogicalDescendants().OfType<TextBlock>().Any();
        Assert.True(iconsOnly());
        s.Ribbon.SetIconsOnly(true);
        Assert.False(iconsOnly());
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void EveryGroupDropdown_OpensAMenuOfItsCommands()
    {
        var s = Create();
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();

        foreach (var button in view.GroupButtons)
        {
            var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
            // Click it the way a user (or screen reader) does, not by calling ShowAt.
            var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(button);
            Assert.IsAssignableFrom<Avalonia.Automation.Provider.IInvokeProvider>(peer).Invoke();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen, $"{button.Tag} did not open");
            var group = s.Ribbon.Groups.Single(g => g.Name == (string)button.Tag!);
            Assert.Equal(group.Commands.Select(c => c.Id), flyout.Items.OfType<MenuItem>().Select(i => (string)i.Tag!));
            Assert.All(flyout.Items.OfType<MenuItem>(), i => Assert.IsType<PathIcon>(i.Icon));
            // UI Automation finds them by their labels, although the contents are icon + text panels.
            Assert.Equal(group.Name, peer.GetName());
            Assert.Equal(group.Commands.Select(c => c.Label), flyout.Items.OfType<MenuItem>().Select(i => Avalonia.Automation.AutomationProperties.GetName(i)));
            flyout.Hide();
        }
        Assert.All(view.ItemControls, b => Assert.False(string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(b))));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void EveryHostCommand_IsReachableFromAMenu()
    {
        var s = Create();
        var headers = new List<string>();
        void Walk(IEnumerable<object?> items)
        {
            foreach (var item in items.OfType<MenuItem>())
            {
                headers.Add(item.Header?.ToString()?.Replace("_", "") ?? "");
                Walk(item.Items.Cast<object?>());
            }
        }
        var menu = s.Window.GetLogicalDescendants().OfType<Menu>().Single();
        Walk(menu.Items.Cast<object?>());

        // Each command that left the ribbon, and the menu item that now has it.
        var expected = new Dictionary<string, string>
        {
            ["world.new"] = "New world", ["world.open"] = "Open world…", ["world.save"] = "Save now", ["world.duplicate"] = "Duplicate world",
            ["world.rename"] = "Rename world…", ["world.import"] = "Import world…", ["world.export"] = "Export world…",
            ["world.state"] = "World state…", ["world.exportState"] = "Export state…", ["world.importState"] = "Import state…",
            ["world.sample"] = "Open sample world", ["apps.library"] = "App library…",
            ["mode.interact"] = "Interact mode", ["mode.safe"] = "Safe mode", ["mode.trust"] = "Trust this world",
            ["edit.undo"] = "Undo", ["edit.redo"] = "Redo", ["edit.cut"] = "Cut", ["edit.copy"] = "Copy", ["edit.paste"] = "Paste", ["edit.duplicate"] = "Duplicate",
            ["arrange.front"] = "Bring to front", ["arrange.back"] = "Send to back", ["arrange.delete"] = "Delete", ["arrange.snap"] = "Snap to grid",
            ["tools.secrets"] = "Secrets…",
        };
        var hostIds = s.Ribbon.Commands.Where(c => RibbonViewModel.IsHostGroup(c.Group) && !c.Id.StartsWith("panel:") && !c.Id.StartsWith("tool:")).Select(c => c.Id);
        foreach (var id in hostIds)
        {
            Assert.True(expected.ContainsKey(id), $"{id} has no menu entry in this test");
            Assert.Contains(headers, h => h.StartsWith(expected[id], StringComparison.Ordinal));
        }
        // Extension panels are in View, and extension menu commands in Tools.
        Assert.Contains("Probe panel", headers);
        Assert.Contains("Say hello", headers);
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void AnEmptyRibbon_ShowsTheHint()
    {
        var s = Create(new UserSettingsStore(null, []));
        s.Ribbon.Reset();
        for (var i = s.Ribbon.Items.Count - 1; i >= 0; i--)
            s.Ribbon.RemoveItem(i);
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Assert.Empty(view.ItemControls);
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Text!.StartsWith("Drag a tool"));
        s.Window.CloseAndFlush();
    }
}

public class RibbonGroupRuleTests
{
    [Fact]
    public void FilesCategory_GetsItsOwnGroup_EvenForDataSources() // spec 7 §1
    {
        var folder = new ObjectWorld.Core.Schema.ObjectTypeDefinition("t.folder", "Folder", isVisual: false, isUserCreatable: true, ObjectWorld.Core.Schema.ContainmentKind.None, [])
        {
            Category = RibbonGroups.Files,
            Capabilities = [ObjectWorld.Extensibility.Data.DataSources.Capability],
        };
        Assert.Equal(RibbonGroups.Files, RibbonGroups.For(folder));
        Assert.Equal("FolderOpen", RibbonGroups.Icon(RibbonGroups.Files));
    }
}
