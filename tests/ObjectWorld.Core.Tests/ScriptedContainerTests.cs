using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Handles;

namespace ObjectWorld.Core.Tests;

/// <summary>Spec 36: creating and moving objects inside containers from scripts.</summary>
public class ScriptedContainerTests
{
    [Fact]
    public void Create_InsideAWindow_MakesTheChild()
    {
        var world = TestWorld.Create();
        var window = world.Create<WindowObject>("Main");
        var label = world.Create<LabelObject>(null, window);

        Assert.Equal(window.Id, label.ParentId);
        Assert.Equal([label.Id], window.Children.Select(c => c.Id));
        Assert.Null(label.Name);
        var byType = world.Create(TypeKeys.Panel, "Inner", window);
        Assert.Equal(window.Id, byType.ParentId);
        Assert.Equal(2, window.Children.Count);
    }

    [Fact]
    public void Create_RefusedByParent_ThrowsAndChangesNothing()
    {
        var world = TestWorld.Create();
        var label = world.Create<LabelObject>("L");
        var button = world.Create<ButtonObject>("B");
        var before = world.ListObjects().Count;

        var ex = Assert.ThrowsAny<WorldException>(() => world.Create<WindowObject>("W", label));
        Assert.Contains("cannot contain", ex.Message);
        Assert.ThrowsAny<WorldException>(() => world.Create<ButtonObject>("B2", world.Root));
        Assert.Equal(before, world.ListObjects().Count);
        Assert.Empty(button.Children);
    }

    [Fact]
    public void MoveTo_MovesBetweenPanels_AndKeepsProperties()
    {
        var world = TestWorld.Create();
        var a = world.Create<PanelObject>("A");
        var b = world.Create<PanelObject>("B");
        var label = world.Create<LabelObject>("L", a);
        label.X = 12;
        label.Text = "hi";

        label.MoveTo(b);

        Assert.Equal(b.Id, label.ParentId);
        Assert.Empty(a.Children);
        Assert.Equal(12, label.X);
        Assert.Equal("hi", label.Text);
    }

    [Fact]
    public void MoveTo_IntoItselfOrChild_IsRefused()
    {
        var world = TestWorld.Create();
        var outer = world.Create<PanelObject>("Outer");
        var inner = world.Create<PanelObject>("Inner", outer);

        Assert.ThrowsAny<WorldException>(() => outer.MoveTo(outer));
        Assert.ThrowsAny<WorldException>(() => outer.MoveTo(inner));
        Assert.ThrowsAny<WorldException>(() => world.Desktop.MoveTo(inner));
        Assert.Equal(inner.Id, outer.Children[0].Id);
    }
}
