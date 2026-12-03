using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class HandleTests
{
    private readonly WorldRuntime _world = TestWorld.Create();

    [Fact]
    public void CounterExampleWiring_WorksThroughTypedHandles()
    {
        // The spec's §5.3 setup, minus the scripted Click behavior (that arrives with Roslyn in M2).
        var count = _world.Create<CounterObject>("Count");
        var label = _world.Create<LabelObject>("CountLabel");
        label.Text = "0";
        label.X = 40;
        label.Y = 40;

        var button = _world.Create<ButtonObject>("Increment");
        button.Text = "Click me";
        button.X = 40;
        button.Y = 90;
        button.SetReference("counter", count.Id);
        button.SetReference("label", label.Id);
        button.SetBehavior(SlotNames.Click, "/* script */");

        // What the Click behavior will do, executed directly against the API.
        var counter = _world.Get<CounterObject>(button.GetReference("counter"));
        var target = _world.Get<LabelObject>(button.GetReference("label"));
        counter.Value++;
        target.Text = counter.Value.ToString();

        Assert.Equal(1, count.Value);
        Assert.Equal("1", label.Text);
        Assert.Equal(_world.DesktopId, button.ParentId);
        Assert.Equal(_world.RootId, count.ParentId);
        Assert.True(button.GetBehavior(SlotNames.Click)!.Enabled);
    }

    [Fact]
    public void RenamingTarget_DoesNotBreakIdWiring()
    {
        var count = _world.Create<CounterObject>("Count");
        var button = _world.Create<ButtonObject>("Increment");
        button.SetReference("counter", count);

        count.Name = "Renamed";

        Assert.Equal(count, _world.Get<CounterObject>(button.GetReference("counter")));
        Assert.Throws<ObjectNotFoundException>(() => _world.Find("Count"));
        Assert.Equal(count, _world.Find<CounterObject>("Renamed"));
    }

    [Fact]
    public void Find_ReportsAmbiguity()
    {
        var a = _world.Create<NoteObject>("Dup");
        var b = _world.Create<NoteObject>("Dup");

        var ex = Assert.Throws<AmbiguousNameException>(() => _world.Find("Dup"));
        Assert.Equivalent(new[] { a.Id, b.Id }, ex.Matches);
        Assert.Equal(2, _world.FindAll("Dup").Count);
    }

    [Fact]
    public void Get_WithWrongHandleType_Throws()
    {
        var label = _world.Create<LabelObject>();
        Assert.Throws<WorldException>(() => _world.Get<CounterObject>(label.Id));
        Assert.Throws<ObjectNotFoundException>(() => _world.Get(ObjectId.New()));
    }

    [Fact]
    public void Handles_AreStatelessViewsComparedById()
    {
        var label = _world.Create<LabelObject>();
        var again = _world.Get<LabelObject>(label.Id);

        again.Text = "via second handle";

        Assert.NotSame(label, again);
        Assert.Equal(label, again);
        Assert.Equal("via second handle", label.Text);
    }

    [Fact]
    public void InvalidHandleWrites_ThrowAndKeepOldValue()
    {
        var label = _world.Create<LabelObject>();

        Assert.Throws<WorldCommandException>(() => label.Width = -1);
        Assert.Throws<WorldCommandException>(() => label.SetProperty(PropertyKeys.Width, "wide"));
        Assert.Throws<WorldValueException>(() => label.SetProperty(PropertyKeys.Text, new object()));
        Assert.Equal(120, label.Width);
    }

    [Fact]
    public void GenericPropertyApi_AcceptsHandlesAsReferences()
    {
        var label = _world.Create<LabelObject>();
        label.SetProperty(PropertyKeys.X, 12);

        Assert.Equal(WorldValue.Of(12.0), label.GetProperty(PropertyKeys.X));
        Assert.Equal(WorldValue.Of(label.Id), _world.ToValue(label));
    }

    [Fact]
    public void DeletedObjectHandle_Throws()
    {
        var note = _world.Create<NoteObject>();
        _world.Delete(note.Id);

        Assert.False(note.Exists);
        Assert.Throws<ObjectNotFoundException>(() => note.Text);
    }

    [Fact]
    public void CreateGeneric_ForUnregisteredHandle_Throws() =>
        Assert.Throws<WorldException>(() => _world.Create<ObjectHandle>());

    [Fact]
    public void ListObjects_ReturnsTypedHandles()
    {
        _world.Create<ClockObject>();
        var objects = _world.ListObjects();

        Assert.Contains(objects, o => o is WorldObject);
        Assert.Contains(objects, o => o is DesktopObject);
        Assert.Contains(objects, o => o is ClockObject { IntervalMs: 1000, Running: true });
    }
}
