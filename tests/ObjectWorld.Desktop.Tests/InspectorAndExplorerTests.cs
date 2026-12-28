using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

public class InspectorTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    private PropertyRow Row(string key) => _shell.Inspector.Properties.Single(r => r.Key == key);

    [Fact]
    public void Selection_LoadsSchemaDrivenRows()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.SelectedId = label.Id;

        var inspector = _shell.Inspector;
        Assert.True(inspector.HasSelection);
        Assert.Equal(TypeKeys.Label, inspector.TypeKey);
        Assert.Equal(label.Id.ToString(), inspector.Id);
        Assert.Equal("L", inspector.NameRow!.Text);
        Assert.Equal(["background", "color", "dock", "enabled", "fontSize", "height", "margin", "text", "tooltip", "width", "x", "y"], inspector.Properties.Select(r => r.Key));
        Assert.Equal("Label", Row(PropertyKeys.Text).Text);
        Assert.Equal("parent", inspector.Parent!.Label);
    }

    [Fact]
    public void Rows_HaveReadableLabels_AndSections()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.SelectedId = label.Id;

        Assert.Equal("Label", _shell.Inspector.TypeName);
        Assert.Equal("Font size", Row(PropertyKeys.FontSize).Label);
        Assert.Equal(InspectorSections.Content, Row(PropertyKeys.Text).Section);
        Assert.Equal(InspectorSections.Layout, Row(PropertyKeys.X).Section);
        Assert.Equal("X", Row(PropertyKeys.X).Label);
    }

    [Theory]
    [InlineData("connectionString", true, null, "Content")]
    [InlineData("autoRun", true, null, "Data")]
    [InlineData("refreshSec", true, null, "Data")]
    [InlineData("rowCount", false, null, "Status")]
    [InlineData("width", true, null, "Layout")]
    [InlineData("retries", true, "Tuning", "Tuning")]
    public void SectionRules(string key, bool persisted, string? explicitSection, string expected) =>
        Assert.Equal(expected, InspectorSections.For(new PropertyDefinition(key, ValueKind.String, WorldValue.Of(""), persisted: persisted) { Section = explicitSection }));

    [Fact]
    public void NothingSelected_ShowsTheWorldsSettings()
    {
        Assert.True(_shell.Inspector.IsWorld);
        Assert.False(_shell.Inspector.HasSelection);
        Assert.Equal("World", _shell.Inspector.TypeName);
        Assert.Equal(["desktopSize", "mounts", "runScale", "taskbar", "title"], _shell.Inspector.Properties.Select(p => p.Key)); // Spec 3 §5: runScale is edited here
        var title = _shell.Inspector.Properties.Single(p => p.Key == PropertyKeys.Title);
        title.Text = "Orders dashboard";
        Assert.True(title.Commit());
        Assert.Equal("Orders dashboard", _shell.World.GetSnapshot(_shell.World.RootId).GetProperty(PropertyKeys.Title).AsString());

        _shell.NewWorld();
        Assert.True(_shell.Inspector.IsWorld);
        Assert.Equal("Untitled world", _shell.Inspector.Properties.Single(p => p.Key == PropertyKeys.Title).Text); // follows the new world
    }

    [Fact]
    public void InspectorAndScriptEdits_ShareRuntimeState() // A02
    {
        var label = _shell.World.Create<LabelObject>();
        _shell.SelectedId = label.Id;

        var text = Row(PropertyKeys.Text);
        text.Text = "from inspector";
        Assert.True(text.Commit());
        Assert.Equal("from inspector", label.Text);

        label.Text = "from script";
        Assert.Equal("from script", Row(PropertyKeys.Text).Text);
    }

    [Fact]
    public void InvalidEdit_ShowsInlineError_AndKeepsOldValue()
    {
        var label = _shell.World.Create<LabelObject>();
        _shell.SelectedId = label.Id;
        var width = Row(PropertyKeys.Width);

        width.Text = "-10";
        Assert.False(width.Commit());
        Assert.Contains("between", width.Error);
        Assert.Equal(120, label.Width);
        Assert.Equal("-10", width.Text);

        width.Text = "wide";
        Assert.False(width.Commit());
        Assert.Contains("number", width.Error);

        width.Revert();
        Assert.Null(width.Error);
        Assert.Equal("120", width.Text);
    }

    [Fact]
    public void PendingEdit_IsNotClobberedByOtherChanges()
    {
        var label = _shell.World.Create<LabelObject>();
        _shell.SelectedId = label.Id;
        Row(PropertyKeys.Text).Text = "typing...";

        label.X = 99;

        Assert.Equal("typing...", Row(PropertyKeys.Text).Text);
        Assert.Equal("99", Row(PropertyKeys.X).Text);
    }

    [Fact]
    public void Rename_ThroughNameRow()
    {
        var note = _shell.World.Create<NoteObject>("Before");
        _shell.SelectedId = note.Id;

        _shell.Inspector.NameRow!.Text = "After";
        Assert.True(_shell.Inspector.NameRow.Commit());
        Assert.Equal("After", note.Name);

        _shell.Inspector.NameRow.Text = "";
        Assert.True(_shell.Inspector.NameRow.Commit());
        Assert.Null(note.Name);
    }

    [Fact]
    public void References_AreNavigableLinks()
    {
        var counter = _shell.World.Create<CounterObject>("Count");
        var button = _shell.World.Create<ButtonObject>();
        button.SetReference("counter", counter);
        button.SetBehavior(SlotNames.Click, "counter.Value++;\nmore();");
        _shell.SelectedId = button.Id;

        var link = Assert.Single(_shell.Inspector.References);
        Assert.Equal("Count (counter)", link.Display);
        var click = Assert.Single(_shell.Inspector.Behaviors);
        Assert.Equal("enabled: counter.Value++;", click.Summary);
        Assert.Equal("counter.Value++;\nmore();", click.Draft);

        link.Navigate();
        Assert.Equal(counter.Id, _shell.SelectedId);
        Assert.Equal(TypeKeys.Counter, _shell.Inspector.TypeKey);
    }

    [Fact]
    public void DeletingInspectedObject_ClearsInspector()
    {
        var note = _shell.World.Create<NoteObject>();
        _shell.SelectedId = note.Id;
        _shell.World.Delete(note.Id);

        Assert.False(_shell.Inspector.HasSelection);
        Assert.True(_shell.Inspector.IsWorld); // the world's own settings instead of an empty pane
        Assert.Equal(["desktopSize", "mounts", "runScale", "taskbar", "title"], _shell.Inspector.Properties.Select(p => p.Key));
    }

    [Theory]
    [InlineData("12.5", ValueKind.Double, true)]
    [InlineData("12,5", ValueKind.Double, false)]
    [InlineData("NaN", ValueKind.Double, false)]
    [InlineData("7", ValueKind.Int, true)]
    [InlineData("7.1", ValueKind.Int, false)]
    [InlineData("True", ValueKind.Bool, true)]
    [InlineData("yes", ValueKind.Bool, false)]
    [InlineData("2026-01-31T09:00:00Z", ValueKind.DateTime, true)]
    [InlineData("anything", ValueKind.String, true)]
    public void ValueText_ParsesInvariantText(string text, ValueKind kind, bool ok) =>
        Assert.Equal(ok, ValueText.TryParse(text, kind, out _) is null);
}

public class ExplorerTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    [Fact]
    public void Tree_GroupsScreenAndDataObjects_WithoutTheRoots()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        var label = _shell.World.Create<LabelObject>("L");
        _shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        var counter = _shell.World.Create<CounterObject>("C");
        var unnamed = _shell.World.Create<NoteObject>();

        Assert.Equal(["P  (Panel)", "L  (Label)", "Note"], _shell.Explorer.Nodes.Select(n => n.Display));
        Assert.Equal([0, 1, 0], _shell.Explorer.Nodes.Select(n => n.Depth));
        Assert.Equal([panel.Id, label.Id, unnamed.Id], _shell.Explorer.ObjectNodes.Select(n => n.Id));
        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        Assert.Equal(["C  (Counter)"], _shell.Explorer.Nodes.Select(n => n.Display));
        Assert.Equal(["Objects (3)", "Data (0)", "Documents (0)", "Logic (1)", "Apps (0)", "Other (0)"], Enum.GetValues<ExplorerTab>().Select(_shell.Explorer.TabLabel));
        Assert.DoesNotContain(_shell.Explorer.ObjectNodes, n => n.Id == _shell.World.RootId || n.Id == _shell.World.DesktopId);
    }

    [Fact]
    public void EmptyTabs_ShowNothing_AndNewObjectsLandInTheirOwnTab()
    {
        Assert.Empty(_shell.Explorer.Nodes);
        _shell.World.Create<CounterObject>("C");
        Assert.Empty(_shell.Explorer.Nodes); // the Objects tab is still the one shown
        _shell.SelectedId = _shell.World.Create<CounterObject>("D").Id; // selecting switches to the object's tab
        Assert.Equal(ExplorerTab.Logic, _shell.Explorer.SelectedTab);
        Assert.Equal(["C  (Counter)", "D  (Counter)"], _shell.Explorer.Nodes.Select(n => n.Display));
        _shell.SelectedId = _shell.World.Create<LabelObject>("L").Id;
        Assert.Equal(ExplorerTab.Objects, _shell.Explorer.SelectedTab);
    }

    [Fact]
    public void Search_FiltersTheCurrentTab_AndCountsTheOthers()
    {
        _shell.World.Create<LabelObject>("Alpha");
        _shell.World.Create<CounterObject>("Alpha counter");
        _shell.World.Create<CounterObject>("Beta");
        _shell.Explorer.SearchText = "alpha";
        Assert.Equal(["Alpha  (Label)"], _shell.Explorer.Nodes.Select(n => n.Display));
        Assert.Equal(["Objects (1)", "Data (0)", "Documents (0)", "Logic (1)", "Apps (0)", "Other (0)"], Enum.GetValues<ExplorerTab>().Select(_shell.Explorer.TabLabel));
        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        Assert.Equal(["Alpha counter  (Counter)"], _shell.Explorer.Nodes.Select(n => n.Display));
    }

    [Fact]
    public void Rename_FromTheExplorer_AsksTheInspectorForTheNameBox()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.SelectedId = label.Id;
        var asked = 0;
        _shell.Inspector.RenameRequested += (_, _) => asked++;
        _shell.Inspector.RequestRename();
        Assert.Equal(1, asked);
    }

    [Fact]
    public void Search_MatchesNameTypeOrId()
    {
        var label = _shell.World.Create<LabelObject>("Greeting");
        var counter = _shell.World.Create<CounterObject>("Tally");

        _shell.Explorer.SearchText = "greet";
        Assert.Equal([label.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        _shell.Explorer.SearchText = "COUNTER";
        Assert.Equal([counter.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SearchText = counter.Id.ToString()[..8];
        Assert.Equal([counter.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SearchText = "world";
        Assert.Empty(_shell.Explorer.Nodes); // the roots are never listed

        _shell.Explorer.SearchText = "";
        Assert.Single(_shell.Explorer.ObjectNodes);
    }

    [Fact]
    public void Rename_UpdatesExplorer()
    {
        var note = _shell.World.Create<NoteObject>("Old");
        note.Name = "New";
        Assert.Contains(_shell.Explorer.Nodes, n => n.Id == note.Id && n.Name == "New");
    }

    private ExplorerNode Row(ObjectId id) => _shell.Explorer.Nodes.Single(n => n.Id == id);

    [Fact]
    public void Containers_WithChildren_AreExpandable_AndStartExpanded()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        var empty = _shell.World.Create<PanelObject>("E");
        var label = _shell.World.Create<LabelObject>("L");
        _shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));

        Assert.True(Row(panel.Id).IsExpandable);
        Assert.True(Row(panel.Id).IsExpanded);
        Assert.False(Row(empty.Id).IsExpandable);
        Assert.False(Row(label.Id).IsExpandable);
        Assert.Equal("", Row(panel.Id).CountSuffix);
    }

    [Fact]
    public void Collapsing_HidesDescendants_AndShowsTheCount()
    {
        var outer = _shell.World.Create<PanelObject>("Outer");
        var inner = _shell.World.Create<PanelObject>("Inner");
        var a = _shell.World.Create<LabelObject>("A");
        var b = _shell.World.Create<LabelObject>("B");
        _shell.World.Execute(new Core.Commands.ReparentCommand(inner.Id, outer.Id));
        _shell.World.Execute(new Core.Commands.ReparentCommand(a.Id, inner.Id));
        _shell.World.Execute(new Core.Commands.ReparentCommand(b.Id, outer.Id));
        var revision = _shell.World.Revision;

        _shell.Explorer.Toggle(Row(outer.Id));
        Assert.Equal(["Outer  (Panel) (3)"], _shell.Explorer.Nodes.Select(n => n.Display));
        Assert.False(Row(outer.Id).IsExpanded);

        _shell.Explorer.Toggle(Row(outer.Id));
        _shell.Explorer.Toggle(Row(inner.Id));
        Assert.Equal([outer.Id, inner.Id, b.Id], _shell.Explorer.ObjectNodes.Select(n => n.Id));
        Assert.Equal(" (1)", Row(inner.Id).CountSuffix);

        // View state only: the world is not changed.
        Assert.Equal(revision, _shell.World.Revision);
    }

    private (PanelObject Outer, PanelObject Inner, LabelObject A, LabelObject B) Nested()
    {
        var outer = _shell.World.Create<PanelObject>("Outer");
        var inner = _shell.World.Create<PanelObject>("Inner");
        var a = _shell.World.Create<LabelObject>("A");
        var b = _shell.World.Create<LabelObject>("B");
        _shell.World.Execute(new Core.Commands.ReparentCommand(inner.Id, outer.Id));
        _shell.World.Execute(new Core.Commands.ReparentCommand(a.Id, inner.Id));
        _shell.World.Execute(new Core.Commands.ReparentCommand(b.Id, outer.Id));
        return (outer, inner, a, b);
    }

    [Fact]
    public void CollapseAll_AndExpandAll()
    {
        var (outer, inner, _, _) = Nested();

        _shell.Explorer.CollapseAll();
        Assert.Equal(["Outer  (Panel) (3)"], _shell.Explorer.Nodes.Select(n => n.Display));
        Assert.Contains(outer.Id.ToString(), _shell.Explorer.CollapsedKeys);
        Assert.Contains(inner.Id.ToString(), _shell.Explorer.CollapsedKeys); // hidden rows too

        _shell.Explorer.ExpandAll();
        Assert.Equal(4, _shell.Explorer.Nodes.Count);
        Assert.Empty(_shell.Explorer.CollapsedKeys);
    }

    [Fact]
    public void RightKey_ExpandsThenMovesToTheFirstChild()
    {
        var (outer, inner, _, _) = Nested();
        _shell.Explorer.Toggle(Row(outer.Id));

        Assert.Null(_shell.Explorer.ExpandOrFirstChild(Row(outer.Id)));
        Assert.True(Row(outer.Id).IsExpanded);
        Assert.Equal(inner.Id, _shell.Explorer.ExpandOrFirstChild(Row(outer.Id))?.Id);
    }

    [Fact]
    public void LeftKey_CollapsesThenMovesToTheParent()
    {
        var (outer, inner, a, _) = Nested();

        Assert.Equal(inner.Id, _shell.Explorer.CollapseOrParent(Row(a.Id))?.Id); // no children
        Assert.Null(_shell.Explorer.CollapseOrParent(Row(inner.Id)));
        Assert.False(Row(inner.Id).IsExpanded);
        Assert.Equal(outer.Id, _shell.Explorer.CollapseOrParent(Row(inner.Id))?.Id); // already collapsed
        _shell.Explorer.Toggle(Row(outer.Id));
        Assert.Null(_shell.Explorer.CollapseOrParent(Row(outer.Id))); // the parent is a heading
    }

    [Fact]
    public void Star_ExpandsEverythingUnderTheRow()
    {
        var (outer, _, a, _) = Nested();
        _shell.Explorer.CollapseAll();
        _shell.Explorer.ExpandSubtree(Row(outer.Id));
        Assert.Contains(a.Id, _shell.Explorer.ObjectNodes.Select(n => n.Id));
        Assert.True(Row(outer.Id).IsExpanded);
    }

    [Fact]
    public void SelectingAHiddenObject_RevealsIt()
    {
        var (outer, inner, a, b) = Nested();
        _shell.Explorer.CollapseAll();
        _shell.SelectedId = a.Id;
        Assert.Equal([outer.Id, inner.Id, a.Id, b.Id], _shell.Explorer.ObjectNodes.Select(n => n.Id));
        Assert.True(Row(inner.Id).IsExpanded);
    }

    [Fact]
    public void Search_IgnoresAndThenRestoresTheCollapsedState()
    {
        var (outer, _, a, _) = Nested();
        _shell.Explorer.Toggle(Row(outer.Id));

        _shell.Explorer.SearchText = "A";
        Assert.Contains(a.Id, _shell.Explorer.Nodes.Select(n => n.Id));
        Assert.True(_shell.Explorer.IsSearching);

        _shell.Explorer.SearchText = "";
        Assert.Equal([outer.Id], _shell.Explorer.ObjectNodes.Select(n => n.Id));
    }
}

/// <summary>Spec 6 §5: dragging rows to reparent and reorder.</summary>
public sealed class ExplorerDragTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private ExplorerNode Row(ObjectId id) => _shell.Explorer.Nodes.Single(n => n.Id == id);




    private IEnumerable<ObjectId> ChildrenOf(ObjectId id) => _shell.World.GetSnapshot(id).Children;

    [Fact]
    public void DroppingOntoAContainer_Reparents_AsOneUndoStep()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        var label = _shell.World.Create<LabelObject>("L");

        Assert.True(_shell.Explorer.Drop(Row(label.Id), Row(panel.Id), ExplorerDropPosition.Into));
        Assert.Equal([label.Id], ChildrenOf(panel.Id));
        Assert.Equal(label.Id, _shell.SelectedId);

        _shell.History.Undo();
        Assert.Empty(ChildrenOf(panel.Id));

        // Onto the empty part of the tab: back onto the desktop.
        _shell.History.Redo();
        Assert.True(_shell.Explorer.DropOnScreen(Row(label.Id)));
        Assert.Equal(_shell.World.DesktopId, _shell.World.GetSnapshot(label.Id).ParentId);
    }

    [Fact]
    public void DroppingBetweenRows_Reorders()
    {
        var a = _shell.World.Create<LabelObject>("A");
        var b = _shell.World.Create<LabelObject>("B");
        var c = _shell.World.Create<LabelObject>("C");

        Assert.True(_shell.Explorer.Drop(Row(c.Id), Row(a.Id), ExplorerDropPosition.Before));
        Assert.Equal([c.Id, a.Id, b.Id], ChildrenOf(_shell.World.DesktopId));
        Assert.True(_shell.Explorer.Drop(Row(c.Id), Row(b.Id), ExplorerDropPosition.After));
        Assert.Equal([a.Id, b.Id, c.Id], ChildrenOf(_shell.World.DesktopId));
        Assert.Null(_shell.Explorer.PlanDrop(Row(c.Id), Row(b.Id), ExplorerDropPosition.After)); // already there
    }

    [Fact]
    public void RefusedDrops_DoNothing()
    {
        var outer = _shell.World.Create<PanelObject>("Outer");
        var inner = _shell.World.Create<PanelObject>("Inner");
        _shell.World.Execute(new Core.Commands.ReparentCommand(inner.Id, outer.Id));
        var counter = _shell.World.Create<CounterObject>("C");
        var label = _shell.World.Create<LabelObject>("L");
        var revision = _shell.World.Revision;

        _shell.Explorer.SelectedTab = ExplorerTab.Logic;
        var counterRow = Row(counter.Id);
        _shell.Explorer.SelectedTab = ExplorerTab.Objects;
        Assert.False(_shell.Explorer.CanDrag(counterRow)); // nonvisual
        Assert.False(_shell.Explorer.DropOnScreen(counterRow));
        Assert.Null(_shell.Explorer.PlanDrop(Row(outer.Id), Row(inner.Id), ExplorerDropPosition.Into)); // into its descendant
        Assert.Null(_shell.Explorer.PlanDrop(Row(outer.Id), Row(outer.Id), ExplorerDropPosition.Into)); // into itself
        Assert.Null(_shell.Explorer.PlanDrop(Row(inner.Id), Row(label.Id), ExplorerDropPosition.Into)); // a label accepts nothing
        Assert.False(_shell.Explorer.Drop(Row(outer.Id), Row(inner.Id), ExplorerDropPosition.Into));
        Assert.Equal(revision, _shell.World.Revision);
    }
}

/// <summary>Spec 6 §4: the collapsed rows are remembered per world in the settings file.</summary>
public sealed class ExplorerMemoryTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), "objectworld-tests", "explorer", Guid.NewGuid().ToString("N"), "settings.json");
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_settingsPath)!, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private PaneLayoutViewModel Panes() => new(_shell, new Hosting.UserSettingsStore(_settingsPath, []));

    private string StateFolder => Path.Combine(Path.GetDirectoryName(_settingsPath)!, "state");

    private PaneLayoutViewModel PanesWithState(string? folder = null) => new(_shell, new Hosting.UserSettingsStore(_settingsPath, []), folder ?? StateFolder);

    private ExplorerNode Row(ObjectId id) => _shell.Explorer.Nodes.Single(n => n.Id == id);

    [Fact]
    public void WithState_TabScrollAndCollapsedRows_LiveInTheWorldsState()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        _shell.World.Execute(new Core.Commands.ReparentCommand(_shell.World.Create<LabelObject>("L").Id, panel.Id));
        var world = _shell.World.WorldId;
        using (var panes = PanesWithState())
        {
            _shell.Explorer.Toggle(Row(panel.Id));
            _shell.Explorer.SelectedTab = ExplorerTab.Logic;
            _shell.Explorer.ScrollOffset = 80;
            panes.SaveExplorerView();
        }

        using var reopened = PanesWithState();
        Assert.Equal([panel.Id.ToString()], reopened.ExplorerCollapsed(world));
        Assert.Equal(new Hosting.ExplorerViewState("Logic", 80), reopened.ExplorerView(world));
        Assert.True(File.Exists(Hosting.SqliteWorldState.FileFor(StateFolder, world)));
        Assert.Null(reopened.Layout.ExplorerCollapsed); // nothing went to settings
        Assert.Null(reopened.Layout.ExplorerViews);
        using var state = new Hosting.SqliteWorldState(Hosting.SqliteWorldState.FileFor(StateFolder, world));
        Assert.NotNull(state.GetValue(ExplorerMemory.Scope, "view"));
    }

    [Fact]
    public void OldSettings_AreMovedIntoTheStateOnce_AndRemoved()
    {
        var world = _shell.World.WorldId;
        using (var old = Panes()) // no state folder: the old way, in settings
        {
            old.SaveExplorerCollapsed(world, ["#Other"]);
            old.SaveExplorerView(world, ExplorerTab.Logic, 40);
            Assert.NotNull(old.Layout.ExplorerCollapsed);
        }

        using (var moved = PanesWithState())
        {
            Assert.Equal(["#Other"], moved.ExplorerCollapsed(world));
            Assert.Equal("Logic", moved.ExplorerView(world)!.Tab);
            Assert.Null(moved.Layout.ExplorerCollapsed);
            Assert.Null(moved.Layout.ExplorerViews);
        }

        using var again = PanesWithState(); // the settings file no longer has them; the state does
        Assert.Equal(["#Other"], again.ExplorerCollapsed(world));
        Assert.Equal(40, again.ExplorerView(world)!.Scroll);
    }

    [Fact]
    public void AStateThatCantBeOpened_IsForgotten_AndTheExplorerStillWorks()
    {
        var folder = Path.Combine(Path.GetDirectoryName(_settingsPath)!, "not-a-folder");
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        File.WriteAllText(folder, "a file where the folder should be");
        var panel = _shell.World.Create<PanelObject>("P");
        _shell.World.Execute(new Core.Commands.ReparentCommand(_shell.World.Create<LabelObject>("L").Id, panel.Id));

        using var panes = PanesWithState(folder);
        _shell.Explorer.Toggle(Row(panel.Id));
        panes.SaveExplorerView();

        Assert.Empty(panes.ExplorerCollapsed(_shell.World.WorldId));
        Assert.Contains(panel.Id.ToString(), _shell.Explorer.CollapsedKeys);
    }

    [Fact]
    public void CollapsedState_RoundTripsThroughTheSettingsFile()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        var label = _shell.World.Create<LabelObject>("L");
        _shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        _shell.World.Create<CounterObject>("C");
        var world = _shell.World.WorldId;

        using (var panes = Panes())
        {
            _shell.Explorer.Toggle(Row(panel.Id));
            Assert.Equal([panel.Id.ToString()], panes.ExplorerCollapsed(world));
        }

        _shell.Explorer.RestoreCollapsed([]);
        Assert.Contains(label.Id, _shell.Explorer.Nodes.Select(n => n.Id));

        using var reopened = Panes(); // reads the file again
        Assert.Equal([panel.Id.ToString()], reopened.ExplorerCollapsed(world));
        Assert.Equal(["P  (Panel) (1)"], _shell.Explorer.Nodes.Select(n => n.Display));
    }

    [Fact]
    public void TabAndScroll_AreRememberedPerWorld()
    {
        var world = _shell.World.WorldId;
        _shell.World.Create<CounterObject>("C");
        using (var panes = Panes())
        {
            _shell.Explorer.SelectedTab = ExplorerTab.Logic;
            _shell.Explorer.ScrollOffset = 120.4;
            panes.SaveExplorerView();
            Assert.Equal(new Hosting.ExplorerViewState("Logic", 120), panes.ExplorerView(world));
        }

        using var reopened = Panes(); // reads the file again, and restores into the explorer
        Assert.Equal(ExplorerTab.Logic, _shell.Explorer.SelectedTab);
        Assert.Equal(120, _shell.Explorer.ScrollOffset);

        _shell.NewWorld(); // a new world starts at the Objects tab, and the old one keeps its state
        Assert.Equal(ExplorerTab.Objects, _shell.Explorer.SelectedTab);
        Assert.Equal("Logic", reopened.ExplorerView(world)!.Tab);
    }

    [Fact]
    public void State_IsPerWorld()
    {
        using var panes = Panes();
        var panel = _shell.World.Create<PanelObject>("P");
        _shell.World.Execute(new Core.Commands.ReparentCommand(_shell.World.Create<LabelObject>("L").Id, panel.Id));
        var first = _shell.World.WorldId;
        _shell.Explorer.Toggle(Row(panel.Id));

        _shell.NewWorld();
        Assert.NotEqual(first, _shell.World.WorldId);
        Assert.Empty(_shell.Explorer.CollapsedKeys);
        Assert.Empty(panes.ExplorerCollapsed(_shell.World.WorldId));
        Assert.Equal([panel.Id.ToString()], panes.ExplorerCollapsed(first));
    }

    [Fact]
    public void DeletedObjects_AreDroppedWhenSaved()
    {
        using var panes = Panes();
        var gone = _shell.World.Create<PanelObject>("Gone");
        var kept = _shell.World.Create<PanelObject>("Kept");
        _shell.World.Execute(new Core.Commands.ReparentCommand(_shell.World.Create<LabelObject>("A").Id, gone.Id));
        _shell.World.Execute(new Core.Commands.ReparentCommand(_shell.World.Create<LabelObject>("B").Id, kept.Id));
        _shell.Explorer.Toggle(Row(gone.Id));
        _shell.SelectedId = gone.Id;
        _shell.DeleteSelected();

        _shell.Explorer.Toggle(Row(kept.Id));
        Assert.Equal([kept.Id.ToString()], panes.ExplorerCollapsed(_shell.World.WorldId));
    }

    [Fact]
    public void AtMost200Worlds_OldestDroppedFirst()
    {
        using var panes = Panes();
        var worlds = Enumerable.Range(0, PaneLayoutViewModel.MaxExplorerStates + 1).Select(_ => Guid.NewGuid()).ToList();
        foreach (var world in worlds)
            panes.SaveExplorerCollapsed(world, ["#Other"]);

        Assert.Equal(PaneLayoutViewModel.MaxExplorerStates, panes.Layout.ExplorerCollapsed!.Count);
        Assert.Empty(panes.ExplorerCollapsed(worlds[0]));
        Assert.Equal(["#Other"], panes.ExplorerCollapsed(worlds[^1]));

        panes.SaveExplorerCollapsed(worlds[^1], []); // nothing collapsed: forgotten
        Assert.Equal(PaneLayoutViewModel.MaxExplorerStates - 1, panes.Layout.ExplorerCollapsed!.Count);
    }
}
