using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

public class ShellViewModelTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    [Fact]
    public void Palette_ListsUserCreatableTypes_VisualFirst()
    {
        var keys = _shell.PaletteTypes.Select(t => t.Key).ToList();

        Assert.DoesNotContain(TypeKeys.World, keys);
        Assert.DoesNotContain(TypeKeys.Desktop, keys);
        Assert.Equal(TypeKeys.Variable, keys[^1]);
        Assert.Equal(BuiltInTypes.Definitions().Count(t => t.IsUserCreatable), keys.Count);
    }

    [Fact]
    public void CreateFromPalette_PlacesAndSelects()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        var counter = _shell.CreateFromPalette(TypeKeys.Counter).ObjectId!.Value;

        Assert.Equal(_shell.World.DesktopId, _shell.World.GetSnapshot(label).ParentId);
        Assert.Equal(_shell.World.RootId, _shell.World.GetSnapshot(counter).ParentId);
        Assert.Equal(counter, _shell.SelectedId);
    }

    [Fact]
    public void CreateFromPalette_CascadesPositions_AndUsesSelectedPanel()
    {
        var panel = _shell.CreateFromPalette(TypeKeys.Panel).ObjectId!.Value;
        var inside = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;

        var button = _shell.World.Get<ButtonObject>(inside);
        Assert.Equal(panel, button.ParentId);
        Assert.Equal(64, button.X);
    }

    [Fact]
    public void DeleteSelected_ReferencedObject_ReportsErrorAndKeepsObject()
    {
        var counter = _shell.World.Create<CounterObject>("Count");
        var button = _shell.World.Create<ButtonObject>();
        button.SetReference("counter", counter);
        _shell.SelectedId = counter.Id;

        var result = _shell.DeleteSelected();

        Assert.False(result!.Succeeded);
        Assert.True(counter.Exists);
        Assert.Contains("references it", _shell.StatusMessage);
        Assert.Contains(_shell.World.Diagnostics.Entries, e => e.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void DeletingSelectedObject_ClearsSelection()
    {
        var panel = _shell.CreateFromPalette(TypeKeys.Panel).ObjectId!.Value;
        _shell.CreateFromPalette(TypeKeys.Label);
        _shell.SelectedId = panel;

        Assert.True(_shell.DeleteSelected()!.Succeeded);
        Assert.Null(_shell.SelectedId);
        Assert.Null(_shell.StatusMessage);
    }

    [Fact]
    public void ZOrder_BringToFrontAndSendToBack()
    {
        var a = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        var b = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;

        _shell.SelectedId = a;
        _shell.BringToFront();
        Assert.Equal([b, a], _shell.World.CaptureSnapshot().Desktop.Children);

        _shell.SendToBack();
        Assert.Equal([a, b], _shell.World.CaptureSnapshot().Desktop.Children);
    }

    [Fact]
    public void SelectingMissingObject_ClearsSelection()
    {
        _shell.SelectedId = ObjectId.New();
        Assert.Null(_shell.SelectedId);
    }

    [Fact]
    public void ObjectEvents_AreLoggedUntilScriptingSubscribes()
    {
        var button = _shell.World.Create<ButtonObject>();
        _shell.RaiseObjectEvent(button.Id, SlotNames.Click);
        Assert.Contains(_shell.World.Diagnostics.Entries, e => e.Slot == SlotNames.Click && e.ObjectId == button.Id);

        ObjectEvent? received = null;
        _shell.ObjectEventRaised += (_, e) => received = e;
        _shell.RaiseObjectEvent(button.Id, SlotNames.Click);
        Assert.Equal(new ObjectEvent(button.Id, SlotNames.Click), received);
    }

    [Fact]
    public void NewWorld_ClosesOldWorld_AndResetsState()
    {
        var old = _shell.World;
        var label = old.Create<LabelObject>();
        _shell.SelectedId = label.Id;
        var replaced = 0;
        _shell.WorldReplaced += (_, _) => replaced++;

        _shell.NewWorld();

        Assert.True(old.IsClosed);
        Assert.NotSame(old, _shell.World);
        Assert.Null(_shell.SelectedId);
        Assert.Equal(1, replaced);
        Assert.Throws<WorldClosedException>(() => label.Text = "stale write");
    }

    [Fact]
    public void OldWorldChanges_AreNotForwardedAfterReplacement()
    {
        var old = _shell.World;
        _shell.NewWorld();
        var forwarded = 0;
        _shell.WorldChanged += (_, _) => forwarded++;

        Assert.False(old.Execute(new CreateObjectCommand(TypeKeys.Counter)).Succeeded);
        _shell.World.Create<CounterObject>();

        Assert.Equal(2, forwarded);
    }
}
