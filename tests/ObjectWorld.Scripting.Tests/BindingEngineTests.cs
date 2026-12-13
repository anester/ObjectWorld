using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 17 §1: bound properties follow what they name.</summary>
public sealed class BindingEngineTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    private ObjectId Create(string type, string name) =>
        _f.World.Execute(new CreateObjectCommand(type, name)).ObjectId!.Value;

    private void Set(ObjectId id, string key, object? value) =>
        _f.World.ExecuteOrThrow(new SetPropertyCommand(id, key, WorldValue.FromObject(value)));

    private void Bind(ObjectId id, string key, string text) => _f.World.ExecuteOrThrow(new SetBindingCommand(id, key, text));

    private WorldValue Get(ObjectId id, string key) => _f.World.GetSnapshot(id).GetProperty(key);

    private string Text(ObjectId id) => Get(id, PropertyKeys.Text).AsString();

    private void Settle()
    {
        _f.Dispatcher.RunPending();
        _f.PumpUntil(() => !_f.Session.Bindings.Busy);
    }

    [Fact]
    public void PlainPath_AndTemplate_FollowTheSource()
    {
        var source = Create(TypeKeys.TextBox, "Namespace");
        var title = Create(TypeKeys.Label, "Title");
        var copy = Create(TypeKeys.Label, "Copy");
        Set(source, PropertyKeys.Text, "shop");
        Bind(title, PropertyKeys.Text, "Pods of {Namespace.text}");
        Bind(copy, PropertyKeys.Text, "{Title.text}");
        var saved = _f.World.PersistentRevision;
        Settle();

        Assert.Equal("Pods of shop", Text(title));
        Assert.Equal("Pods of shop", Text(copy));
        Assert.Equal(saved, _f.World.PersistentRevision);

        Set(source, PropertyKeys.Text, "billing");
        Settle();

        Assert.Equal("Pods of billing", Text(copy));
    }

    [Fact]
    public void LoneHole_KeepsTheType()
    {
        var source = Create(TypeKeys.Label, "Source");
        var target = Create(TypeKeys.Label, "Target");
        Set(source, PropertyKeys.Width, 321.0);
        Bind(target, PropertyKeys.Width, "{Source.width}");
        Settle();

        Assert.Equal(321.0, Get(target, PropertyKeys.Width).AsDouble());
    }

    [Fact]
    public void Expressions_ReadSeveralObjects_AndSharedCode()
    {
        _f.World.ExecuteOrThrow(new SetCodeFilesCommand([new Core.Runtime.CodeFile("Money",
            "public static class Money { public static string Format(object amount) => \"$\" + amount; }")]));
        var box = Create(TypeKeys.TextBox, "Total");
        var label = Create(TypeKeys.Label, "Out");
        var color = Create(TypeKeys.Label, "Color");
        Set(box, PropertyKeys.Text, "7");
        Bind(label, PropertyKeys.Text, "{Money.Format(Total.text)}");
        Bind(color, PropertyKeys.Text, "{int.Parse(Total.text) > 3 ? \"red\" : \"green\"}");
        Settle();

        Assert.Equal("$7", Text(label));
        Assert.Equal("red", Text(color));

        Set(box, PropertyKeys.Text, "1");
        Settle();

        Assert.Equal("green", Text(color));
    }

    [Fact]
    public void Mistake_KeepsTheLastValue_AndIsReported()
    {
        var box = Create(TypeKeys.TextBox, "Box");
        var label = Create(TypeKeys.Label, "Out");
        Set(box, PropertyKeys.Text, "5");
        Bind(label, PropertyKeys.Text, "{int.Parse(Box.text) * 2}");
        Settle();
        Assert.Equal("10", Text(label));

        Set(box, PropertyKeys.Text, "five");
        Settle();

        Assert.Equal("10", Text(label));
        Assert.NotNull(_f.Session.Bindings.ErrorFor(label, PropertyKeys.Text));
        Assert.Contains(_f.World.Diagnostics.Entries, d => d.ObjectId == label && d.Severity == DiagnosticSeverity.Warning);

        Set(box, PropertyKeys.Text, "6");
        Settle();

        Assert.Equal("12", Text(label));
        Assert.Null(_f.Session.Bindings.ErrorFor(label, PropertyKeys.Text));
    }

    [Theory]
    [InlineData("{Missing.text}")]
    [InlineData("{Box.nothing}")]
    [InlineData("{Box.text = \"x\"}")]
    [InlineData("{await System.Threading.Tasks.Task.FromResult(Box.text)}")]
    [InlineData("{Box.text; 1}")]
    public void BadBindings_ChangeNothing(string text)
    {
        var box = Create(TypeKeys.TextBox, "Box");
        var label = Create(TypeKeys.Label, "Out");
        Bind(label, PropertyKeys.Text, text);
        Settle();

        Assert.Equal("Label", Text(label));
        Assert.Equal("", Text(box));
        Assert.NotNull(_f.Session.Bindings.ErrorFor(label, PropertyKeys.Text));
    }

    [Fact]
    public void Rename_KeepsWorking()
    {
        var source = Create(TypeKeys.TextBox, "Old");
        var label = Create(TypeKeys.Label, "Out");
        Bind(label, PropertyKeys.Text, "{Old.text}");
        Settle();

        _f.World.ExecuteOrThrow(new RenameCommand(source, "Fresh"));
        Set(source, PropertyKeys.Text, "still here");
        Settle();

        Assert.Equal("still here", Text(label));
    }

    [Fact]
    public void UntrustedWorld_AppliesNothing()
    {
        _f.Session.Trusted = false;
        var box = Create(TypeKeys.TextBox, "Box");
        var label = Create(TypeKeys.Label, "Out");
        Set(box, PropertyKeys.Text, "secret");
        Bind(label, PropertyKeys.Text, "{Box.text}");
        Settle();
        Assert.Equal("Label", Text(label));

        _f.Session.Trusted = true;
        Settle();

        Assert.Equal("secret", Text(label));
    }
}
