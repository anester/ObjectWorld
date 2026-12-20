using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class BindingTests
{
    private readonly WorldRuntime _world = TestWorld.Create();

    private ObjectId Create(string type, string name) => _world.Execute(new CreateObjectCommand(type, name)).ObjectId!.Value;

    private CommandResult Bind(ObjectId id, string key, string? text) => _world.Execute(new SetBindingCommand(id, key, text));

    private string Text(ObjectId id, string key) => _world.GetSnapshot(id).Bindings[key].Text;

    [Theory]
    [InlineData("{A.text}", true, false)]
    [InlineData("Pods of {Namespace.selected}", false, false)]
    [InlineData("{Grid.row != null && !Cluster.readOnly}", true, true)]
    [InlineData("{Money.Format(Orders.sum(\"total\"))}", true, true)]
    [InlineData("{{not a hole}} {A.text}", false, false)]
    public void Template_Parses(string text, bool single, bool expressions)
    {
        var template = BindingTemplate.Parse(text, out var error);

        Assert.Null(error);
        Assert.Equal(single, template!.IsSingleHole);
        Assert.Equal(expressions, template.HasExpressions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no hole")]
    [InlineData("{A.text")]
    [InlineData("A.text}")]
    [InlineData("{ }")]
    public void Template_Mistakes(string text)
    {
        Assert.Null(BindingTemplate.Parse(text, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Template_FindsNames_NotMembersOrStrings()
    {
        var template = BindingTemplate.Parse("{Grid?.row.name == \"Grid }\" ? $\"{Other.text}\" : new[] { Third.value }[0]} Grid {Grid . row}", out var error)!;

        Assert.Null(error);
        Assert.Equal(["Grid", "Other", "Third", "Grid"], template.References.Where(r => r.Name != "new").Select(r => r.Name));
        Assert.Equal(["row", "name"], template.References[0].Path);
    }

    [Fact]
    public void Bind_IsStored_AndRemoved()
    {
        var label = Create(TypeKeys.Label, "Title");

        Assert.True(Bind(label, "text", "{Source.text}").Succeeded);
        Assert.Equal("{Source.text}", Text(label, "text"));

        Assert.True(Bind(label, "text", null).Succeeded);
        Assert.Empty(_world.GetSnapshot(label).Bindings);
    }

    [Theory]
    [InlineData("nothing", "{A.text}")]
    [InlineData("text.entry", "{A.text}")]
    [InlineData("text", "plain")]
    public void Bind_Refused(string key, string text)
    {
        var label = Create(TypeKeys.Label, "Title");

        Assert.False(Bind(label, key, text).Succeeded);
    }

    [Fact]
    public void Cycle_IsRefused_DirectlyAndThroughOthers()
    {
        var a = Create(TypeKeys.Label, "A");
        var b = Create(TypeKeys.Label, "B");
        var c = Create(TypeKeys.Label, "C");

        Assert.False(Bind(a, "text", "{A.text}!").Succeeded);
        Assert.False(Bind(a, "text", "{A}").Succeeded);
        Assert.True(Bind(a, "text", "{B.text}").Succeeded);
        Assert.True(Bind(b, "text", "{C.text}").Succeeded);
        var result = Bind(c, "text", "x {A.text}");

        Assert.False(result.Succeeded);
        Assert.Contains("cycle", result.Error);
        // Another property of the same object is no cycle.
        Assert.True(Bind(a, "width", "{A.height}").Succeeded);
    }

    [Fact]
    public void Rename_RewritesBindings()
    {
        var source = Create(TypeKeys.Label, "Source");
        var label = Create(TypeKeys.Label, "Title");
        Bind(label, "text", "Source: {Source.text + \"Source\"}");

        _world.Execute(new RenameCommand(source, "Namespace"));

        Assert.Equal("Source: {Namespace.text + \"Source\"}", Text(label, "text"));
    }

    [Fact]
    public void Rename_LeavesAmbiguousNamesAlone()
    {
        var one = Create(TypeKeys.Label, "Source");
        Create(TypeKeys.Label, "Source");
        var label = Create(TypeKeys.Label, "Title");
        Bind(label, "text", "{Source.text}");

        _world.Execute(new RenameCommand(one, "Other"));

        Assert.Equal("{Source.text}", Text(label, "text"));
    }

    [Fact]
    public void BoundValues_DoNotMakeTheWorldDirty()
    {
        var label = Create(TypeKeys.Label, "Title");
        var saved = _world.PersistentRevision;

        var result = _world.Execute(new SetBoundValuesCommand(label,
            new Dictionary<string, WorldValue> { [PropertyKeys.Text] = WorldValue.Of("live") }));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("live", _world.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString());
        Assert.Equal(saved, _world.PersistentRevision);
    }

    [Fact]
    public void ExpressionBindings_AreAuthoredCode_PathsAreNot()
    {
        var label = Create(TypeKeys.Label, "Title");
        Bind(label, "text", "{A.text}");
        Bind(label, "width", "{A.width * 2}");

        var off = _world.GetSnapshot(label).WithCodeEnabled(false);

        Assert.Equal(1, off.CodeCount);
        Assert.True(off.Bindings["text"].Enabled);
        Assert.False(off.Bindings["width"].Enabled);
    }

    [Theory]
    [InlineData("{state:Counter.n}", "Counter", "n")]
    [InlineData("Hits: { state:shared.last-seen.x }", "shared", "last-seen.x")]
    public void StateHole_IsAPath_NotCode(string text, string obj, string key)
    {
        var template = BindingTemplate.Parse(text, out var error)!;

        Assert.Null(error);
        Assert.True(template.ReadsState);
        Assert.False(template.HasExpressions);
        Assert.Empty(template.References);
        Assert.Equal((obj, key), BindingTemplate.StatePathOf(template.Parts.First(p => p.IsHole).Text));
    }

    [Fact]
    public void StateHole_OfItself_IsNoCycle_AndFollowsRename()
    {
        var label = Create(TypeKeys.Label, "Counter");

        Assert.True(Bind(label, "text", "n = {state:Counter.n}").Succeeded);
        Assert.True(_world.Execute(new RenameCommand(label, "Hits")).Succeeded);

        Assert.Equal("n = {state:Hits.n}", Text(label, "text"));
    }

    [Theory]
    [InlineData("sheet:Budget!Sheet1!B2", "sheet", "Budget", "Sheet1!B2")]
    [InlineData(" sheet:Budget!Total ", "sheet", "Budget", "Total")]
    [InlineData("map2:Sales!'My Sheet'!A1", "map2", "Sales", "'My Sheet'!A1")]
    public void SourceHole_IsRecognised_AndIsNotCode(string code, string prefix, string name, string tail)
    {
        var template = BindingTemplate.Parse("x {" + code + "} y", out var error)!;

        Assert.Null(error);
        Assert.False(template.HasExpressions);
        var source = BindingTemplate.SourcePathOf(template.Parts.First(p => p.IsHole).Text)!.Value;
        Assert.Equal((prefix, name, tail), (source.Prefix, source.Object, source.Tail));
        Assert.Equal([name], template.References.Select(r => r.Name));
    }

    [Theory]
    [InlineData("sheet:Budget")]
    [InlineData("sheet:Budget!")]
    [InlineData("state:Counter.n")]
    [InlineData("doc:Notes.content")]
    [InlineData("x ? a:b!c")]
    public void NotASourceHole(string code) => Assert.Null(BindingTemplate.SourcePathOf(code));

    [Fact]
    public void SourceHole_FollowsRename()
    {
        var sheet = Create(TypeKeys.Label, "Budget");
        var label = Create(TypeKeys.Label, "Shown");

        Assert.True(Bind(label, "text", "{sheet:Budget!Sheet1!B2}").Succeeded);
        Assert.True(_world.Execute(new RenameCommand(sheet, "Plan")).Succeeded);

        Assert.Equal("{sheet:Plan!Sheet1!B2}", Text(label, "text"));
    }
}
