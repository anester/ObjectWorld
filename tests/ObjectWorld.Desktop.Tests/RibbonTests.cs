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
            builder.AddType(Type("demo.watcher", "File watcher", false, "Files"));
            builder.AddType(Type("demo.misc", "Misc", false, null));
            builder.AddPanel(new PanelDefinition("probe", "Probe panel", _ => new TextBlock()));
            builder.AddMenuCommand(new MenuCommandDefinition("hello", "Say hello", (c, _) => { c.ShowStatus("hello"); return Task.CompletedTask; }));
        }
    }

    private sealed record Setup(ShellViewModel Shell, ScriptingViewModel Scripting, MainWindow Window, UserSettingsStore Settings)
    {
        public RibbonViewModel Ribbon => Window.Ribbon;
    }

    private static Setup Create(UserSettingsStore? settings = null, double width = 1400)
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
            ["World", "Mode", "Edit", "Controls", "Time & logic", "Data views", "Connections", "Queries", "Apps", "Files", "Other", "Arrange", "Panels", "Tools"],
            s.Ribbon.Groups.Select(g => g.Name));
        Assert.Equal(["+ Autocomplete box", "+ Button", "+ Check box", "+ Date picker", "+ Dropdown", "+ Group box", "+ Hyperlink", "+ Image", "+ Label", "+ Note", "+ Number box", "+ Panel", "+ Progress bar", "+ Radio group", "+ Slider", "+ Source editor", "+ Status light", "+ Tabs", "+ Text box", "+ Window"], Labels(s.Ribbon, "Controls"));
        Assert.Equal(["+ Clock", "+ Counter", "+ Queue", "+ Variable"], Labels(s.Ribbon, "Time & logic"));
        Assert.Equal(["+ Alerts list", "+ Demo chart", "+ List", "+ Log viewer", "+ Script runner", "+ Stat tile"], Labels(s.Ribbon, "Data views"));
        Assert.Equal(["+ Demo connection", "+ Demo endpoint"], Labels(s.Ribbon, "Connections")); // across categories
        Assert.Equal(["+ Demo query", "+ Text table"], Labels(s.Ribbon, "Queries"));
        Assert.Equal(["+ App", "+ App launcher"], Labels(s.Ribbon, "Apps"));
        Assert.Equal(["+ File watcher"], Labels(s.Ribbon, "Files"));
        Assert.Equal(["+ Misc"], Labels(s.Ribbon, "Other"));
        Assert.Equal(["Probe panel"], Labels(s.Ribbon, "Panels"));
        Assert.Equal(["Secrets…", "Say hello"], Labels(s.Ribbon, "Tools"));
        Assert.Equal("New", Labels(s.Ribbon, "World")[0]); // host groups keep their authored order

        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Assert.Equal(s.Ribbon.Groups.Select(g => g.Name), view.GroupButtons.Select(b => (string)b.Tag!));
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
    public void DefaultFavorites_AreTheBasicSet_InOrder()
    {
        var s = Create();
        Assert.Equal(
            ["New", "Open…", "Save now", "Undo", "Redo", "Interact mode", "Safe mode", "+ Panel", "+ Label", "+ Button", "+ Text box", "+ Note", "+ Clock", "+ Counter", "Delete"],
            s.Ribbon.Favorites.Select(f => f.Label));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Favorites_CanBeUnpinnedPinnedAndMoved_UnavailableOnesAreKept()
    {
        var settings = new UserSettingsStore(null, ["world.new", "create:gone.type", "world.save"]);
        var s = Create(settings);
        Assert.Equal(["New", "Save now"], s.Ribbon.Favorites.Select(f => f.Label)); // the missing type is hidden...

        s.Ribbon.MoveFavorite("world.save", -1); // ...and skipped over when moving
        Assert.Equal(["world.save", "create:gone.type", "world.new"], settings.Favorites);

        s.Ribbon.RemoveFavorite("world.new");
        s.Ribbon.ToggleFavorite("create:demo.query");
        Assert.Equal(["world.save", "create:gone.type", "create:demo.query"], settings.Favorites);
        Assert.Equal(["Save now", "+ Demo query"], s.Ribbon.Favorites.Select(f => f.Label));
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
    public void View_StarPinsAnItem_AndAFavoriteButtonRunsItsCommand()
    {
        var s = Create();
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();

        var items = view.MenuItems(s.Ribbon.Groups.Single(g => g.Name == "Queries").Commands);
        var star = ((Grid)items.First().Header!).Children.OfType<Button>().Single();
        Assert.Equal("☆", star.Content);
        star.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("★", star.Content);
        Assert.True(s.Ribbon.IsFavorite("create:demo.query"));
        Assert.Contains(view.FavoriteButtons, b => b is Button { Tag: "create:demo.query" });

        var label = view.FavoriteButtons.OfType<Button>().Single(b => (string?)b.Tag == "create:label");
        label.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(TypeKeys.Label, s.Shell.SelectedSnapshot?.TypeKey);

        var interact = view.FavoriteButtons.OfType<ToggleButton>().Single(b => (string?)b.Tag == "mode.interact");
        Assert.False(interact.IsChecked);
        s.Shell.Mode = CanvasMode.Interact;
        Assert.True(interact.IsChecked);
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
        Assert.All(view.FavoriteButtons, b => Assert.False(string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(b))));
        s.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void NarrowWindow_MovesFavoritesThatDoNotFitIntoOverflow()
    {
        var wide = Create(width: 4000); // headless text is wider than real fonts; the real layout is checked in the app
        var wideView = wide.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Empty(wideView.Overflowed);
        wide.Window.CloseAndFlush();

        var narrow = Create(width: 500);
        var view = narrow.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.NotEmpty(view.Overflowed);
        Assert.Equal("Delete", view.Overflowed[^1].Label); // overflow keeps the order
        var visible = view.FavoriteButtons.Count(b => b.IsVisible);
        Assert.Equal(narrow.Ribbon.Favorites.Count, visible + view.Overflowed.Count);
        narrow.Window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RemovingEveryFavorite_ShowsTheHint()
    {
        var s = Create(new UserSettingsStore(null, []));
        var view = s.Window.GetLogicalDescendants().OfType<RibbonView>().Single();
        Assert.Empty(view.FavoriteButtons);
        Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.IsVisible && t.Text!.StartsWith("Star a tool"));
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
