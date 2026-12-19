using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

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
}
