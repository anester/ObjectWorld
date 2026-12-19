using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 9 §3: the docking rules, as a pure function.</summary>
public class DockLayoutTests
{
    private static DockChild C(string dock, double width = 100, double height = 50, double margin = 0, double x = 7, double y = 9) =>
        new(dock, x, y, width, height, margin);

    private static DockRect[] Bounds(double width, double height, double padding, params DockChild[] children) =>
        [.. DockLayout.Arrange(width, height, padding, children).Select(p => p.Bounds)];

    [Fact]
    public void EachSide_TakesItsSizeFromThatSide_AndTheFullRemainingOtherWay()
    {
        Assert.Equal([new DockRect(0, 0, 100, 400)], Bounds(800, 400, 0, C(DockModes.Left)));
        Assert.Equal([new DockRect(700, 0, 100, 400)], Bounds(800, 400, 0, C(DockModes.Right)));
        Assert.Equal([new DockRect(0, 0, 800, 50)], Bounds(800, 400, 0, C(DockModes.Top)));
        Assert.Equal([new DockRect(0, 350, 800, 50)], Bounds(800, 400, 0, C(DockModes.Bottom)));
        Assert.Equal([new DockRect(0, 0, 800, 400)], Bounds(800, 400, 0, C(DockModes.Fill)));
    }

    [Fact]
    public void Center_KeepsItsSize_AndTakesNoSpace()
    {
        Assert.Equal(
            [new DockRect(350, 175, 100, 50), new DockRect(300, 150, 200, 100), new DockRect(0, 0, 800, 400)],
            Bounds(800, 400, 0, C(DockModes.Center), C(DockModes.Center, 200, 100), C(DockModes.Fill)));
    }

    [Fact]
    public void Order_Matters_LikeADockPanel()
    {
        // Top first: it spans the full width, the left one is below it.
        Assert.Equal([new DockRect(0, 0, 800, 50), new DockRect(0, 50, 100, 350), new DockRect(100, 50, 700, 350)],
            Bounds(800, 400, 0, C(DockModes.Top), C(DockModes.Left), C(DockModes.Fill)));
        // Left first: it spans the full height, the top one is beside it.
        Assert.Equal([new DockRect(0, 0, 100, 400), new DockRect(100, 0, 700, 50), new DockRect(100, 50, 700, 350)],
            Bounds(800, 400, 0, C(DockModes.Left), C(DockModes.Top), C(DockModes.Fill)));
    }

    [Fact]
    public void MarginsAndPadding_KeepSpace()
    {
        Assert.Equal(
            [new DockRect(15, 15, 100, 370), new DockRect(120, 10, 670, 380)],
            Bounds(800, 400, 10, C(DockModes.Left, margin: 5), C(DockModes.Fill)));
        // Undocked children ignore padding.
        Assert.Equal([new DockRect(7, 9, 100, 50)], Bounds(800, 400, 10, C(DockModes.None)));
    }

    [Fact]
    public void ATooSmallContainer_ShrinksTheLastChildrenToZero()
    {
        var placements = DockLayout.Arrange(150, 100, 0, [C(DockModes.Left), C(DockModes.Left), C(DockModes.Left)]);
        Assert.Equal(new DockRect(0, 0, 100, 100), placements[0].Bounds);
        Assert.Equal(new DockRect(100, 0, 50, 100), placements[1].Bounds);
        Assert.Equal(0, placements[2].Bounds.Width);
        Assert.True(placements[2].IsHidden);
        Assert.False(placements[2].NoRoom);
        Assert.All(DockLayout.Arrange(-5, -5, 20, [C(DockModes.Fill)]), p => Assert.True(p.IsHidden)); // never below 0
    }

    [Fact]
    public void ChildrenAfterAFill_GetNoRoom_ButCenteredOnesStillShow()
    {
        var placements = DockLayout.Arrange(800, 400, 0, [C(DockModes.Fill), C(DockModes.Left), C(DockModes.Fill), C(DockModes.Center), C(DockModes.None)]);
        Assert.False(placements[0].NoRoom);
        Assert.True(placements[1].NoRoom && placements[1].IsHidden);
        Assert.True(placements[2].NoRoom && placements[2].IsHidden);
        Assert.Equal(new DockRect(350, 175, 100, 50), placements[3].Bounds);
        Assert.Equal(new DockRect(7, 9, 100, 50), placements[4].Bounds);
        Assert.False(placements[4].NoRoom);
    }

    [Fact]
    public void Unknown_Or_NoneDock_IsPlacedByXAndY()
    {
        Assert.Equal([new DockRect(7, 9, 100, 50)], Bounds(800, 400, 0, C("sideways")));
        Assert.False(DockLayout.IsDocked(DockModes.None));
        Assert.True(DockLayout.IsDocked("Left"));
    }

    [Fact]
    public void AScrolledContainer_DocksAgainstTheVisibleArea()
    {
        // A panel showing 300 x 200 of content that extends further: callers pass the viewport, and
        // undocked children keep their place in the scroll extent.
        var world = TestWorld();
        var panel = world.Create<PanelObject>();
        panel.SetProperty(PropertyKeys.Scroll, ScrollModes.Both);
        var far = In<LabelObject>(world, panel);
        far.X = 900;
        var bar = In<LabelObject>(world, panel);
        bar.SetProperty(PropertyKeys.Dock, DockModes.Bottom);
        var children = panel.Snapshot.Children.Select(world.GetSnapshot).ToList();
        var placements = DockLayout.Arrange(world.GetSnapshot(panel.Id), children, 300, 200);
        Assert.Equal(new DockRect(0, 176, 300, 24), placements[bar.Id].Bounds);
        Assert.Equal(900, placements[far.Id].Bounds.X);
    }

    [Fact]
    public void TabsPages_AreDockedSeparately()
    {
        var world = TestWorld();
        var tabs = world.Create<TabsObject>();
        tabs.SetProperty(PropertyKeys.Padding, 4.0);
        var first = In<PanelObject>(world, tabs);
        first.SetProperty(PropertyKeys.Dock, DockModes.Fill);
        var second = In<PanelObject>(world, tabs);
        second.Tab = 1;
        second.SetProperty(PropertyKeys.Dock, DockModes.Left);
        second.Width = 80;
        var children = tabs.Snapshot.Children.Select(world.GetSnapshot).ToList();
        var placements = DockLayout.Arrange(world.GetSnapshot(tabs.Id), children, 400, 300);
        Assert.Equal(new DockRect(4, 4, 392, 292), placements[first.Id].Bounds);
        Assert.False(placements[second.Id].NoRoom); // the fill on page 0 doesn't crowd page 1
        Assert.Equal(new DockRect(4, 4, 80, 292), placements[second.Id].Bounds);
    }

    [Fact]
    public void NewObjects_AreNotDocked_AndContainersHavePadding()
    {
        var world = TestWorld();
        var label = world.Create<LabelObject>();
        Assert.Equal(DockModes.None, label.GetProperty(PropertyKeys.Dock).AsString());
        Assert.Equal(0, label.GetProperty(PropertyKeys.Margin).AsDouble());
        foreach (var key in new[] { TypeKeys.Desktop, TypeKeys.Panel, TypeKeys.GroupBox, TypeKeys.Tabs })
            Assert.True(world.Types.Get(key).Properties.ContainsKey(PropertyKeys.Padding), key);
        Assert.False(world.Execute(new Core.Commands.SetPropertyCommand(label.Id, PropertyKeys.Dock, WorldValue.Of("sideways"))).Succeeded);
        Assert.False(world.Execute(new Core.Commands.SetPropertyCommand(label.Id, PropertyKeys.Margin, WorldValue.Of(1001.0))).Succeeded);
    }

    private static Core.Runtime.WorldRuntime TestWorld() => TestApp.CreateShell().World;

    private static T In<T>(Core.Runtime.WorldRuntime world, ObjectHandle parent) where T : ObjectHandle
    {
        var child = world.Create<T>();
        Assert.True(world.Execute(new Core.Commands.ReparentCommand(child.Id, parent.Id)).Succeeded);
        return child;
    }
}
