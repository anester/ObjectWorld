using ObjectWorld.Core.Runtime;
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

    private static (WorldRuntime World, WindowObject Template) Template()
    {
        var world = TestWorld.Create();
        var other = world.Create<LabelObject>("Outside");
        var window = world.Create<WindowObject>("Template");
        window.Visible = false;
        var editor = world.Create<PanelObject>("Editor", window);
        var title = world.Create<LabelObject>("Title", window);
        var button = world.Create<ButtonObject>("Go", window);
        button.SetReference("target", editor);
        button.SetReference("outside", other);
        button.SetBehavior(SlotNames.Click, "print(1);");
        button.SetBehaviorEnabled(SlotNames.Click, false);
        return (world, window);
    }

    [Fact]
    public void Clone_CopiesChildrenBehaviorsAndReferences()
    {
        var (world, template) = Template();
        var copy = (WindowObject)world.Clone(template);

        Assert.True(copy.Visible);
        Assert.False(template.Visible);
        Assert.Equal(3, copy.Children.Count);
        Assert.NotEqual(template.Children[0].Id, copy.Children[0].Id);
        Assert.Equal("Template 2", copy.Name);
        Assert.Equal("Editor 2", copy.Children[0].Name);

        var button = copy.Children[2];
        Assert.Equal(copy.Children[0].Id, button.GetReference("target"));
        Assert.Equal(world.Find("Outside").Id, button.GetReference("outside"));
        Assert.True(button.GetBehavior(SlotNames.Click)!.Enabled);
        Assert.Equal(template.Children[0].Id, template.Children[2].GetReference("target"));
    }

    [Fact]
    public void Clone_TwiceDoesNotDisturbTheTemplate()
    {
        var (world, template) = Template();
        var one = world.Clone(template, "One");
        var two = world.Clone(template);
        var inside = world.Clone(template.Children[0], null, one);

        Assert.Equal("One", one.Name);
        Assert.Equal("Template 2", two.Name);
        Assert.Equal(3, template.Children.Count);
        Assert.Equal(4, ((WindowObject)one).Children.Count);
        Assert.Equal(one.Id, inside.ParentId);
    }

    [Fact]
    public void Clone_PastTheLimit_ThrowsAndChangesNothing()
    {
        var world = TestWorld.Create();
        var window = world.Create<WindowObject>("Big");
        for (var i = 0; i < SubtreeCopy.MaxCloneObjects; i++)
            world.Create<LabelObject>(null, window);
        var before = world.ListObjects().Count;

        Assert.ThrowsAny<WorldException>(() => world.Clone(window));
        Assert.Equal(before, world.ListObjects().Count);
        Assert.ThrowsAny<WorldException>(() => world.Clone(world.Root));
        Assert.ThrowsAny<WorldException>(() => world.Clone(window, null, world.Create<LabelObject>("L")));
    }
}
