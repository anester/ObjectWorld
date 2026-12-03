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
        Assert.Equal(["fontSize", "height", "text", "width", "x", "y"], inspector.Properties.Select(r => r.Key));
        Assert.Equal("Label", Row(PropertyKeys.Text).Text);
        Assert.Equal("parent", inspector.Parent!.Label);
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
        Assert.Empty(_shell.Inspector.Properties);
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
    public void Tree_ShowsContainmentIncludingNonvisualObjects()
    {
        var panel = _shell.World.Create<PanelObject>("P");
        var label = _shell.World.Create<LabelObject>("L");
        _shell.World.Execute(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        var counter = _shell.World.Create<CounterObject>("C");

        Assert.Equal(
            [(_shell.World.RootId, 0), (_shell.World.DesktopId, 1), (panel.Id, 2), (label.Id, 3), (counter.Id, 1)],
            _shell.Explorer.Nodes.Select(n => (n.Id, n.Depth)));
    }

    [Fact]
    public void Search_MatchesNameTypeOrId()
    {
        var label = _shell.World.Create<LabelObject>("Greeting");
        var counter = _shell.World.Create<CounterObject>("Tally");

        _shell.Explorer.SearchText = "greet";
        Assert.Equal([label.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SearchText = "COUNTER";
        Assert.Equal([counter.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SearchText = counter.Id.ToString()[..8];
        Assert.Equal([counter.Id], _shell.Explorer.Nodes.Select(n => n.Id));

        _shell.Explorer.SearchText = "";
        Assert.Equal(4, _shell.Explorer.Nodes.Count);
    }

    [Fact]
    public void Rename_UpdatesExplorer()
    {
        var note = _shell.World.Create<NoteObject>("Old");
        note.Name = "New";
        Assert.Contains(_shell.Explorer.Nodes, n => n.Id == note.Id && n.Name == "New");
    }
}
