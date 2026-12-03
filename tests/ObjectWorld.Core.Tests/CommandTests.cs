using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class CommandTests
{
    private readonly WorldRuntime _world = TestWorld.Create();

    private ObjectId Create(string type, string? name = null, ObjectId? parent = null)
    {
        var result = _world.Execute(new CreateObjectCommand(type, name, parent));
        Assert.True(result.Succeeded, result.Error);
        return result.ObjectId!.Value;
    }

    private void AssertRejectedAndUnchanged(WorldCommand command)
    {
        var before = _world.CaptureSnapshot();
        var result = _world.Execute(command);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        var after = _world.CaptureSnapshot();
        Assert.Same(before.Objects, after.Objects);
        Assert.Equal(before.Revision, after.Revision);
    }

    // ---- Root and desktop ----

    [Fact]
    public void NewWorld_HasFixedRootAndDesktop()
    {
        var snapshot = _world.CaptureSnapshot();

        Assert.Equal(2, snapshot.Objects.Count);
        Assert.Equal(TypeKeys.World, snapshot.Root.TypeKey);
        Assert.Null(snapshot.Root.ParentId);
        Assert.Equal(_world.RootId, snapshot.Desktop.ParentId);
        Assert.Equal([_world.DesktopId], snapshot.Root.Children);
    }

    [Fact]
    public void RootAndDesktop_CannotBeDeletedOrMoved()
    {
        var panel = Create(TypeKeys.Panel);
        AssertRejectedAndUnchanged(new DeleteCommand(_world.RootId));
        AssertRejectedAndUnchanged(new DeleteCommand(_world.DesktopId, Subtree: true));
        AssertRejectedAndUnchanged(new ReparentCommand(_world.DesktopId, panel));
    }

    // ---- Create ----

    [Fact]
    public void Create_PlacesVisualUnderDesktop_NonvisualUnderRoot()
    {
        var label = Create(TypeKeys.Label);
        var counter = Create(TypeKeys.Counter);
        var snapshot = _world.CaptureSnapshot();

        Assert.Equal(_world.DesktopId, snapshot.Objects[label].ParentId);
        Assert.Equal(_world.RootId, snapshot.Objects[counter].ParentId);
        Assert.Contains(label, snapshot.Desktop.Children);
        Assert.Contains(counter, snapshot.Root.Children);
    }

    [Fact]
    public void Create_MaterializesDefaults_AndAppliesInitialProperties()
    {
        var result = _world.Execute(new CreateObjectCommand(TypeKeys.Label, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Text] = WorldValue.Of("hello"),
            [PropertyKeys.X] = WorldValue.Of(40L),
        }));
        var label = _world.GetSnapshot(result.ObjectId!.Value);

        Assert.Equal("hello", label.GetProperty(PropertyKeys.Text).AsString());
        Assert.Equal(WorldValue.Of(40.0), label.GetProperty(PropertyKeys.X));
        Assert.Equal(14.0, label.GetProperty(PropertyKeys.FontSize).AsDouble());
        Assert.Equal(1, label.Revision);
    }

    [Fact]
    public void Create_RejectsInvalidRequests()
    {
        var label = Create(TypeKeys.Label);
        var counter = Create(TypeKeys.Counter);

        AssertRejectedAndUnchanged(new CreateObjectCommand("spaceship"));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.World));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Desktop));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, Id: label));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, Id: new ObjectId(Guid.Empty)));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, ParentId: counter));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Counter, ParentId: _world.DesktopId));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, ParentId: ObjectId.New()));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, InitialProperties: new Dictionary<string, WorldValue> { ["bogus"] = WorldValue.Null }));
        AssertRejectedAndUnchanged(new CreateObjectCommand(TypeKeys.Label, new string('n', CommandApplier.MaxNameLength + 1)));
    }

    [Fact]
    public void Create_WithExplicitId_PreservesIt()
    {
        var id = ObjectId.New();
        Assert.Equal(id, _world.Execute(new CreateObjectCommand(TypeKeys.Note, Id: id)).ObjectId);
        Assert.True(_world.Contains(id));
    }

    // ---- Properties ----

    [Fact]
    public void SetProperty_UpdatesValue_AndRevisions()
    {
        var label = Create(TypeKeys.Label);
        var worldRevision = _world.Revision;
        var changes = _world.RecordChanges();

        _world.ExecuteOrThrow(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("x")));

        var snapshot = _world.GetSnapshot(label);
        Assert.Equal("x", snapshot.GetProperty(PropertyKeys.Text).AsString());
        Assert.Equal(2, snapshot.Revision);
        Assert.Equal(worldRevision + 1, _world.Revision);
        var change = Assert.Single(changes);
        Assert.Equal(new WorldChange(WorldChangeKind.PropertiesChanged, label, change.ChangedKeys, 2, worldRevision + 1), change);
        Assert.Equal([PropertyKeys.Text], change.ChangedKeys);
    }

    [Fact]
    public void SetProperty_SameValue_IsNoOp()
    {
        var label = Create(TypeKeys.Label);
        var revision = _world.Revision;
        var changes = _world.RecordChanges();

        Assert.True(_world.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("Label"))).Succeeded);

        Assert.Equal(revision, _world.Revision);
        Assert.Empty(changes);
    }

    [Fact]
    public void SetProperty_RejectsInvalidValues_LeavingOldValue()
    {
        var label = Create(TypeKeys.Label);

        AssertRejectedAndUnchanged(new SetPropertyCommand(label, PropertyKeys.Width, WorldValue.Of(-5.0)));
        AssertRejectedAndUnchanged(new SetPropertyCommand(label, PropertyKeys.Width, WorldValue.Of("wide")));
        AssertRejectedAndUnchanged(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Null));
        AssertRejectedAndUnchanged(new SetPropertyCommand(label, "nope", WorldValue.Of(1L)));
        AssertRejectedAndUnchanged(new SetPropertyCommand(ObjectId.New(), PropertyKeys.Text, WorldValue.Of("x")));
        Assert.Equal(120.0, _world.GetSnapshot(label).GetProperty(PropertyKeys.Width).AsDouble());
    }

    [Fact]
    public void SetProperties_IsAtomic()
    {
        var label = Create(TypeKeys.Label);

        AssertRejectedAndUnchanged(new SetPropertiesCommand(label, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.X] = WorldValue.Of(10.0),
            [PropertyKeys.Y] = WorldValue.Of(double.MaxValue),
        }));

        var changes = _world.RecordChanges();
        _world.ExecuteOrThrow(new SetPropertiesCommand(label, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.X] = WorldValue.Of(10.0),
            [PropertyKeys.Y] = WorldValue.Of(20.0),
        }));
        var change = Assert.Single(changes);
        Assert.Equal([PropertyKeys.X, PropertyKeys.Y], change.ChangedKeys.Order());
        Assert.Equal(2, _world.GetSnapshot(label).Revision);
    }

    // ---- Rename ----

    [Fact]
    public void Rename_KeepsIdentity_AndNormalizesBlankToNull()
    {
        var label = Create(TypeKeys.Label, "Old");

        _world.ExecuteOrThrow(new RenameCommand(label, "  New  "));
        Assert.Equal("New", _world.GetSnapshot(label).Name);

        _world.ExecuteOrThrow(new RenameCommand(label, "   "));
        Assert.Null(_world.GetSnapshot(label).Name);
    }

    // ---- Reparent / containment (A10) ----

    [Fact]
    public void Reparent_IntoOwnDescendant_IsRejected()
    {
        var outer = Create(TypeKeys.Panel);
        var inner = Create(TypeKeys.Panel, parent: outer);

        AssertRejectedAndUnchanged(new ReparentCommand(outer, inner));
        AssertRejectedAndUnchanged(new ReparentCommand(outer, outer));
    }

    [Fact]
    public void Reparent_RespectsContainmentRules()
    {
        var panel = Create(TypeKeys.Panel);
        var label = Create(TypeKeys.Label);
        var counter = Create(TypeKeys.Counter);

        AssertRejectedAndUnchanged(new ReparentCommand(counter, panel));
        AssertRejectedAndUnchanged(new ReparentCommand(label, _world.RootId));
        AssertRejectedAndUnchanged(new ReparentCommand(label, counter));
        AssertRejectedAndUnchanged(new ReparentCommand(label, panel, Index: 5));
    }

    [Fact]
    public void Reparent_MovesBetweenContainers_AndEmitsChanges()
    {
        var panel = Create(TypeKeys.Panel);
        var label = Create(TypeKeys.Label);
        var changes = _world.RecordChanges();

        _world.ExecuteOrThrow(new ReparentCommand(label, panel));

        var snapshot = _world.CaptureSnapshot();
        Assert.Equal(panel, snapshot.Objects[label].ParentId);
        Assert.Equal([label], snapshot.Objects[panel].Children);
        Assert.DoesNotContain(label, snapshot.Desktop.Children);
        Assert.Equal(
            [(WorldChangeKind.Reparented, label), (WorldChangeKind.ChildrenChanged, _world.DesktopId), (WorldChangeKind.ChildrenChanged, panel)],
            changes.Select(c => (c.Kind, c.ObjectId)));
        Assert.All(changes, c => Assert.Equal(_world.Revision, c.WorldRevision));
    }

    [Fact]
    public void Reparent_WithinSameParent_ChangesZOrder()
    {
        var a = Create(TypeKeys.Label);
        var b = Create(TypeKeys.Label);
        var c = Create(TypeKeys.Label);

        _world.ExecuteOrThrow(new ReparentCommand(c, _world.DesktopId, Index: 0));
        Assert.Equal([c, a, b], _world.CaptureSnapshot().Desktop.Children);

        _world.ExecuteOrThrow(new ReparentCommand(c, _world.DesktopId));
        Assert.Equal([a, b, c], _world.CaptureSnapshot().Desktop.Children);
    }

    // ---- References ----

    [Fact]
    public void CyclicOrdinaryReferences_AreAllowed()
    {
        var a = Create(TypeKeys.Counter);
        var b = Create(TypeKeys.Counter);

        _world.ExecuteOrThrow(new SetReferenceCommand(a, "other", b));
        _world.ExecuteOrThrow(new SetReferenceCommand(b, "other", a));
        _world.ExecuteOrThrow(new SetReferenceCommand(a, "self", a));

        Assert.Equal(b, _world.GetSnapshot(a).References["other"]);
        Assert.Equal(a, _world.GetSnapshot(b).References["other"]);
    }

    [Fact]
    public void SetReference_RejectsMissingTargetAndBadNames()
    {
        var a = Create(TypeKeys.Counter);

        AssertRejectedAndUnchanged(new SetReferenceCommand(a, "x", ObjectId.New()));
        AssertRejectedAndUnchanged(new SetReferenceCommand(a, "has space", a));
        AssertRejectedAndUnchanged(new SetReferenceCommand(a, "", a));
    }

    // ---- Delete (A12) ----

    [Fact]
    public void Delete_ReferencedObject_IsRejectedUntilReferenceCleared()
    {
        var counter = Create(TypeKeys.Counter);
        var button = Create(TypeKeys.Button);
        _world.ExecuteOrThrow(new SetReferenceCommand(button, "counter", counter));

        AssertRejectedAndUnchanged(new DeleteCommand(counter));

        _world.ExecuteOrThrow(new SetReferenceCommand(button, "counter", null));
        _world.ExecuteOrThrow(new DeleteCommand(counter));
        Assert.False(_world.Contains(counter));
    }

    [Fact]
    public void Delete_SelfReferenceDoesNotBlock()
    {
        var counter = Create(TypeKeys.Counter);
        _world.ExecuteOrThrow(new SetReferenceCommand(counter, "me", counter));

        _world.ExecuteOrThrow(new DeleteCommand(counter));
        Assert.False(_world.Contains(counter));
    }

    [Fact]
    public void Delete_NonemptyContainer_RequiresSubtreeDelete()
    {
        var panel = Create(TypeKeys.Panel);
        var inner = Create(TypeKeys.Panel, parent: panel);
        var label = Create(TypeKeys.Label, parent: inner);
        _world.ExecuteOrThrow(new SetReferenceCommand(label, "container", panel));

        AssertRejectedAndUnchanged(new DeleteCommand(panel));

        var changes = _world.RecordChanges();
        _world.ExecuteOrThrow(new DeleteCommand(panel, Subtree: true));

        Assert.False(_world.Contains(panel) || _world.Contains(inner) || _world.Contains(label));
        Assert.DoesNotContain(panel, _world.CaptureSnapshot().Desktop.Children);
        Assert.Equal(
            [(WorldChangeKind.Deleted, label), (WorldChangeKind.Deleted, inner), (WorldChangeKind.Deleted, panel), (WorldChangeKind.ChildrenChanged, _world.DesktopId)],
            changes.Select(c => (c.Kind, c.ObjectId)));
    }

    [Fact]
    public void Delete_Subtree_RejectedWhenOutsideObjectReferencesInside()
    {
        var panel = Create(TypeKeys.Panel);
        var label = Create(TypeKeys.Label, parent: panel);
        var button = Create(TypeKeys.Button);
        _world.ExecuteOrThrow(new SetReferenceCommand(button, "label", label));

        AssertRejectedAndUnchanged(new DeleteCommand(panel, Subtree: true));
    }

    // ---- Behaviors ----

    [Fact]
    public void Behaviors_BindToDeclaredSlotsOnly()
    {
        var button = Create(TypeKeys.Button);
        var label = Create(TypeKeys.Label);

        _world.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, "Print(1);"));
        Assert.Equal(new BehaviorRecord("Print(1);", true), _world.GetSnapshot(button).Behaviors[SlotNames.Click]);

        AssertRejectedAndUnchanged(new BindBehaviorCommand(button, SlotNames.Tick, "x"));
        AssertRejectedAndUnchanged(new BindBehaviorCommand(label, SlotNames.Click, "x"));
    }

    [Fact]
    public void Behaviors_CanBeDisabledAndUnbound()
    {
        var button = Create(TypeKeys.Button);
        AssertRejectedAndUnchanged(new SetBehaviorEnabledCommand(button, SlotNames.Click, false));

        _world.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, "x"));
        _world.ExecuteOrThrow(new SetBehaviorEnabledCommand(button, SlotNames.Click, false));
        Assert.False(_world.GetSnapshot(button).Behaviors[SlotNames.Click].Enabled);

        _world.ExecuteOrThrow(new UnbindBehaviorCommand(button, SlotNames.Click));
        Assert.Empty(_world.GetSnapshot(button).Behaviors);
    }

    // ---- Snapshots ----

    [Fact]
    public void CapturedSnapshots_AreUnaffectedByLaterMutations()
    {
        var label = Create(TypeKeys.Label);
        var before = _world.CaptureSnapshot();

        _world.ExecuteOrThrow(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("changed")));
        _world.ExecuteOrThrow(new DeleteCommand(label));

        Assert.Equal("Label", before.Objects[label].GetProperty(PropertyKeys.Text).AsString());
        Assert.False(_world.Contains(label));
    }
}
