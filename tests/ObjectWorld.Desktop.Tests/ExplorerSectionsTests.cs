using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 39: tabs that say what they hold, type groups, and the vertical strip.</summary>
public class ExplorerSectionsTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    private static ObjectTypeDefinition Type(string? tab) =>
        new("x.thing", "Thing", isVisual: false, isUserCreatable: true, ContainmentKind.None, []) { ExplorerTab = tab };

    [Theory]
    [InlineData("data", ExplorerTab.Data)]
    [InlineData("documents", ExplorerTab.Documents)]
    [InlineData("logic", ExplorerTab.Logic)]
    [InlineData("apps", ExplorerTab.Apps)]
    [InlineData(null, ExplorerTab.Other)]
    [InlineData("nonsense", ExplorerTab.Other)]
    public void A_type_says_its_own_tab_and_an_unset_or_unknown_one_is_Other(string? value, ExplorerTab expected) =>
        Assert.Equal(expected, ExplorerTabs.For(Type(value)));

    [Fact]
    public void Built_in_types_land_in_their_tab()
    {
        _shell.World.Create<DocumentObject>("Notes");
        _shell.World.Create<CounterObject>("Count");
        _shell.World.Create<AppObject>("Tool");
        Assert.Equal([0, 0, 1, 1, 1, 0], Enum.GetValues<ExplorerTab>().Select(_shell.Explorer.TabCount));
    }

    [Fact]
    public void Old_and_unknown_remembered_tabs_are_read_sensibly()
    {
        Assert.Equal(ExplorerTab.Data, ExplorerTabs.Parse("Queries"));
        Assert.Equal(ExplorerTab.Other, ExplorerTabs.Parse("Other"));
        Assert.Equal(ExplorerTab.Objects, ExplorerTabs.Parse("Bananas"));
        Assert.Equal(ExplorerTab.Objects, ExplorerTabs.Parse(null));
        Assert.Equal(ExplorerTab.Objects, ExplorerTabs.Parse("42"));
    }

    [Fact]
    public void Other_is_hidden_while_empty()
    {
        Assert.False(_shell.Explorer.IsTabVisible(ExplorerTab.Other));
        Assert.All(new[] { ExplorerTab.Objects, ExplorerTab.Data, ExplorerTab.Documents, ExplorerTab.Logic, ExplorerTab.Apps }, t => Assert.True(_shell.Explorer.IsTabVisible(t)));
    }

    [Fact]
    public void Two_types_are_grouped_by_type_with_counts_and_one_type_is_not()
    {
        _shell.World.Create<TextTableObject>("T1");
        _shell.World.Create<DocumentObject>("B");
        _shell.World.Create<DocumentObject>("A");
        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        var rows = _shell.Explorer.Nodes.Select(n => (n.Depth, n.Group is null ? n.Name : n.Display)).ToList();
        Assert.Equal(5, rows.Count);
        Assert.StartsWith("Documents (2)", rows[0].Item2);
        Assert.Equal((1, "A"), rows[1]);
        Assert.Equal((1, "B"), rows[2]);
        Assert.StartsWith("Text tables (1)", rows[3].Item2);
        Assert.All(_shell.Explorer.Nodes.Where(n => n.Group is not null), n => Assert.False(n.IsObject));

        // collapsing a group hides its objects and keeps its count
        _shell.Explorer.Toggle(_shell.Explorer.Nodes[0]);
        Assert.Equal(3, _shell.Explorer.Nodes.Count);

        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        _shell.World.Create<CounterObject>("C");
        Assert.Equal(["C"], _shell.Explorer.Nodes.Select(n => n.Name)); // one type: no group node
    }

    [Fact]
    public void Groups_in_a_crowded_tab_start_collapsed_and_open_on_request()
    {
        for (var i = 0; i < ExplorerViewModel.CrowdedTab; i++) _shell.World.Create<DocumentObject>("D" + i);
        _shell.World.Create<TextTableObject>("T");
        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        Assert.Equal(2, _shell.Explorer.Nodes.Count);
        Assert.All(_shell.Explorer.Nodes, n => Assert.False(n.IsExpanded));
        _shell.Explorer.Toggle(_shell.Explorer.Nodes[0]);
        Assert.Equal(2 + ExplorerViewModel.CrowdedTab, _shell.Explorer.Nodes.Count);
    }

    [Fact]
    public void Search_counts_matches_per_tab_and_groups_do_not_show()
    {
        _shell.World.Create<DocumentObject>("Budget notes");
        _shell.World.Create<TextTableObject>("Budget table");
        _shell.World.Create<CounterObject>("Other thing");
        _shell.Explorer.SearchText = "budget";
        Assert.Equal(2, _shell.Explorer.TabCount(ExplorerTab.Documents));
        Assert.Equal(0, _shell.Explorer.TabCount(ExplorerTab.Logic));
        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        Assert.Equal(2, _shell.Explorer.Nodes.Count);
        Assert.All(_shell.Explorer.Nodes, n => Assert.True(n.IsObject));
    }

    [Fact]
    public void Selecting_an_object_switches_to_its_tab()
    {
        _shell.SelectedId = _shell.World.Create<DocumentObject>("Notes").Id;
        Assert.Equal(ExplorerTab.Documents, _shell.Explorer.SelectedTab);
    }

    [AvaloniaFact]
    public void The_strip_has_a_named_button_per_visible_tab_that_changes_the_tab()
    {
        var view = new ExplorerView(_shell);
        var window = new Window { Content = view, Width = 300, Height = 400 };
        window.Show();
        var buttons = view.GetVisualDescendants().OfType<ToggleButton>()
            .Where(b => (Avalonia.Automation.AutomationProperties.GetAutomationId(b) ?? "").StartsWith("ExplorerTab", StringComparison.Ordinal))
            .ToDictionary(b => Avalonia.Automation.AutomationProperties.GetAutomationId(b)!);
        Assert.Equal(6, buttons.Count);
        Assert.Equal("Documents", Avalonia.Automation.AutomationProperties.GetName(buttons["ExplorerTabDocuments"]));
        Assert.False(buttons["ExplorerTabOther"].IsVisible);
        buttons["ExplorerTabDocuments"].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(ExplorerTab.Documents, _shell.Explorer.SelectedTab);
        Assert.True(buttons["ExplorerTabDocuments"].IsChecked);
        window.Close();
    }

    // ---- Spec 40.13: collapse and expand per tab, remembered groups, a short strip ----

    [Fact]
    public void Collapse_all_and_expand_all_act_on_the_current_tab_only()
    {
        _shell.World.Create<DocumentObject>("D");
        _shell.World.Create<TextTableObject>("T");
        _shell.World.Create<CounterObject>("C");
        _shell.World.Create<VariableObject>("V");
        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        _shell.Explorer.CollapseAll();
        Assert.Equal(2, _shell.Explorer.Nodes.Count); // two group rows, no objects
        Assert.All(_shell.Explorer.Nodes, n => Assert.False(n.IsExpanded));

        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        Assert.Equal(4, _shell.Explorer.Nodes.Count); // untouched: group rows are still open
        _shell.Explorer.CollapseAll();
        Assert.Equal(2, _shell.Explorer.Nodes.Count);

        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        _shell.Explorer.ExpandAll();
        Assert.Equal(4, _shell.Explorer.Nodes.Count);
        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        Assert.Equal(2, _shell.Explorer.Nodes.Count); // Logic stays collapsed
    }

    [Fact]
    public void Groups_opened_in_a_crowded_tab_are_remembered()
    {
        for (var i = 0; i < ExplorerViewModel.CrowdedTab; i++) _shell.World.Create<DocumentObject>("D" + i);
        _shell.World.Create<TextTableObject>("T");
        _shell.Explorer.SelectedTab = ExplorerTab.Documents;
        _shell.Explorer.Toggle(_shell.Explorer.Nodes[0]);
        var saved = _shell.Explorer.CollapsedKeysToSave();
        Assert.Contains("open:group:" + TypeKeys.Document, saved);

        _shell.Explorer.RestoreCollapsed([]);
        Assert.Equal(2, _shell.Explorer.Nodes.Count); // crowded again: closed
        _shell.Explorer.RestoreCollapsed(saved);
        Assert.Equal(2 + ExplorerViewModel.CrowdedTab, _shell.Explorer.Nodes.Count);
    }

    [Fact]
    public void Five_thousand_objects_list_and_collapse_without_trouble()
    {
        var setup = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 5000; i++) _shell.World.Create<CounterObject>("C" + i);
        _shell.World.Create<VariableObject>("V");
        System.Console.Error.WriteLine("setup " + setup.Elapsed);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        Assert.Equal(2, _shell.Explorer.Nodes.Count); // crowded: two closed groups
        _shell.Explorer.ExpandAll();
        Assert.Equal(5003, _shell.Explorer.Nodes.Count);
        _shell.Explorer.CollapseAll();
        Assert.Equal(2, _shell.Explorer.Nodes.Count);
        Assert.Equal(5001, _shell.Explorer.TabCount(ExplorerTab.Logic));
        if (System.Environment.GetEnvironmentVariable("CI") is null)
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [AvaloniaFact]
    public void A_short_explorer_shows_icons_only_and_the_tabs_keep_their_names()
    {
        var shell = TestApp.CreateShell();
        var view = new ExplorerView(shell);
        var window = new Window { Width = 400, Height = 800, Content = view };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.FitTabLabels();
        Assert.False(view.IconsOnly);

        window.Height = 120;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.FitTabLabels();
        Assert.True(view.IconsOnly);
        var names = view.GetVisualDescendants().OfType<ToggleButton>().Select(b => Avalonia.Automation.AutomationProperties.GetName(b)).ToList();
        Assert.Contains("Objects", names);
        Assert.Contains("Data", names);
        window.Close();
    }

    // ---- Spec 40.12: the manifest names a type's tab ----

    private static ExtensionManifest ManifestWith(string tabs)
    {
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ExtensionManifest.FileName),
            $$"""{ "id": "demo.things", "version": "1", "sdk": "1.0", "assembly": "demo.dll", "types": ["demo.a", "demo.b"], "explorerTabs": {{tabs}} }""");
        return ExtensionManifest.Load(folder);
    }

    [Fact]
    public void A_manifest_gives_its_types_tabs()
    {
        var manifest = ManifestWith("""{ "demo.a": "data", "demo.b": "logic" }""");
        Assert.Equal("data", manifest.ExplorerTabs!["demo.a"]);
        Assert.Equal("logic", manifest.ExplorerTabs["demo.b"]);
        Assert.Empty(ManifestWith("{}").ExplorerTabs!);
    }

    [Theory]
    [InlineData("""{ "demo.a": "elsewhere" }""")]
    [InlineData("""{ "other.type": "data" }""")]
    [InlineData("""{ "demo.a": 3 }""")]
    [InlineData("""["data"]""")]
    public void A_manifest_with_a_bad_tab_is_refused(string tabs) =>
        Assert.Throws<ExtensionManifestException>(() => ManifestWith(tabs));

    [Fact]
    public void The_catalog_applies_the_manifest_tab_unless_the_type_sets_its_own()
    {
        var sources = new[]
        {
            new ExtensionSource("demo.things", new TabbedExtension(), DeclaredTypes: ["demo.a", "demo.b"],
                ExplorerTabs: new Dictionary<string, string> { ["demo.a"] = "data", ["demo.b"] = "logic" }),
        };
        var registry = ExtensionCatalog.Build(sources).CreateTypeRegistry();
        Assert.Equal(ExplorerTab.Data, ExplorerTabs.For(registry.Get("demo.a")));
        Assert.Equal(ExplorerTab.Apps, ExplorerTabs.For(registry.Get("demo.b")));
    }

    private sealed class TabbedExtension : ObjectWorld.Extensibility.IObjectWorldExtension
    {
        public void Register(ObjectWorld.Extensibility.IExtensionBuilder builder)
        {
            builder.AddType(new ObjectTypeDefinition("demo.a", "A", isVisual: false, isUserCreatable: true, ContainmentKind.None, []));
            builder.AddType(new ObjectTypeDefinition("demo.b", "B", isVisual: false, isUserCreatable: true, ContainmentKind.None, []) { ExplorerTab = "apps" });
        }
    }

    /// <summary>Every nonvisual type any shipped extension or the host registers lands in a real tab, unless it is on this short list of types that belong in Other.</summary>
    [Fact]
    public void No_registered_type_lands_in_Other_by_accident()
    {
        var deliberately = new HashSet<string>(StringComparer.Ordinal) { "world", "files.file", "files.folder" };
        var registry = ExtensionHelpTests.Environment.Value.Catalog.CreateTypeRegistry();
        var stray = registry.All
            .Where(t => !t.IsVisual && ExplorerTabs.For(t) == ExplorerTab.Other && !deliberately.Contains(t.Key))
            .Select(t => t.Key).Order(StringComparer.Ordinal).ToList();
        Assert.True(stray.Count == 0, "These types have no explorer tab (set ExplorerTab or name one in the manifest): " + string.Join(", ", stray));
    }
}
