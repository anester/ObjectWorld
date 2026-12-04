using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

/// <summary>RestoreObjectsCommand: re-creating a captured subtree exactly, as undo of a delete needs.</summary>
public class RestoreObjectsTests
{
    private readonly WorldRuntime _world = TestWorld.Create();

    private ObjectId Create(string type, string? name = null, ObjectId? parent = null) =>
        _world.Execute(new CreateObjectCommand(type, name, parent)).ObjectId!.Value;

    private static List<ObjectSnapshot> Subtree(WorldSnapshot snapshot, ObjectId root)
    {
        var list = new List<ObjectSnapshot>();
        void Walk(ObjectId id)
        {
            list.Add(snapshot.Objects[id]);
            foreach (var child in snapshot.Objects[id].Children)
                Walk(child);
        }
        Walk(root);
        return list;
    }

    [Fact]
    public void DeletedSubtree_ComesBackExactly_AtItsPlace()
    {
        var first = Create(TypeKeys.Label, "First");
        var panel = Create(TypeKeys.Panel, "Panel");
        var inner = Create(TypeKeys.Button, "Inner", panel);
        var counter = Create(TypeKeys.Counter, "Count");
        _world.ExecuteOrThrow(new SetPropertyCommand(inner, PropertyKeys.Text, WorldValue.Of("Go")));
        _world.ExecuteOrThrow(new SetReferenceCommand(inner, "counter", counter));
        _world.ExecuteOrThrow(new BindBehaviorCommand(inner, SlotNames.Click, "counter.Value++;", Enabled: false));
        var last = Create(TypeKeys.Label, "Last");
        var before = _world.CaptureSnapshot();
        var index = before.Desktop.Children.IndexOf(panel);

        _world.ExecuteOrThrow(new DeleteCommand(panel, Subtree: true));
        Assert.False(_world.Contains(inner));
        var result = _world.Execute(new RestoreObjectsCommand(Subtree(before, panel), index));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(panel, result.ObjectId);
        var after = _world.CaptureSnapshot();
        Assert.Equal([first, panel, last], after.Desktop.Children);
        foreach (var id in new[] { panel, inner })
        {
            var (was, now) = (before.Objects[id], after.Objects[id]);
            Assert.Equal((was.TypeKey, was.Name, was.ParentId), (now.TypeKey, now.Name, now.ParentId));
            Assert.Equal(was.Children, now.Children);
            Assert.Equal(was.Properties, now.Properties);
            Assert.Equal(was.References, now.References);
            Assert.Equal(was.Behaviors, now.Behaviors);
        }
    }

    [Fact]
    public void ExistingIds_AndDanglingReferences_AreRefused()
    {
        var label = Create(TypeKeys.Label, "L");
        var counter = Create(TypeKeys.Counter, "C");
        var button = Create(TypeKeys.Button, "B");
        _world.ExecuteOrThrow(new SetReferenceCommand(button, "counter", counter));
        var snapshot = _world.CaptureSnapshot();

        var duplicate = _world.Execute(new RestoreObjectsCommand(Subtree(snapshot, label), 0));
        Assert.Contains("already exists", duplicate.Error);

        _world.ExecuteOrThrow(new SetReferenceCommand(button, "counter", null));
        _world.ExecuteOrThrow(new DeleteCommand(button));
        _world.ExecuteOrThrow(new DeleteCommand(counter));
        var dangling = _world.Execute(new RestoreObjectsCommand(Subtree(snapshot, button), 0));
        Assert.Contains("no longer exists", dangling.Error);
        Assert.False(_world.Contains(button)); // rejected atomically
    }

    [Fact]
    public void APartialSubtree_IsRefused()
    {
        var panel = Create(TypeKeys.Panel, "P");
        Create(TypeKeys.Label, "Child", panel);
        var snapshot = _world.CaptureSnapshot();
        _world.ExecuteOrThrow(new DeleteCommand(panel, Subtree: true));

        var result = _world.Execute(new RestoreObjectsCommand([snapshot.Objects[panel]], 0)); // child missing
        Assert.Contains("children outside", result.Error);
    }
}
