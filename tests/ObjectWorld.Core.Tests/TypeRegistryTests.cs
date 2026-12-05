using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class TypeRegistryTests
{
    private readonly TypeRegistry _registry = BuiltInTypes.CreateRegistry();

    [Theory]
    [InlineData(TypeKeys.World)]
    [InlineData(TypeKeys.Desktop)]
    [InlineData(TypeKeys.Panel)]
    [InlineData(TypeKeys.Label)]
    [InlineData(TypeKeys.Button)]
    [InlineData(TypeKeys.TextBox)]
    [InlineData(TypeKeys.Counter)]
    [InlineData(TypeKeys.Note)]
    [InlineData(TypeKeys.Clock)]
    [InlineData(TypeKeys.CheckBox)]
    [InlineData(TypeKeys.Dropdown)]
    [InlineData(TypeKeys.RadioGroup)]
    [InlineData(TypeKeys.NumberBox)]
    [InlineData(TypeKeys.Slider)]
    [InlineData(TypeKeys.ProgressBar)]
    [InlineData(TypeKeys.Tabs)]
    [InlineData(TypeKeys.GroupBox)]
    [InlineData(TypeKeys.StatTile)]
    [InlineData(TypeKeys.List)]
    [InlineData(TypeKeys.DatePicker)]
    [InlineData(TypeKeys.Image)]
    [InlineData(TypeKeys.Hyperlink)]
    public void BuiltInTypes_AreRegistered(string key) => Assert.True(_registry.TryGet(key, out _));

    [Fact]
    public void BuiltInTypes_DeclareExpectedSlots()
    {
        Assert.Equal([SlotNames.Click], _registry.Get(TypeKeys.Button).BehaviorSlots);
        Assert.Equal([SlotNames.Changed], _registry.Get(TypeKeys.TextBox).BehaviorSlots);
        Assert.Equal([SlotNames.Tick], _registry.Get(TypeKeys.Clock).BehaviorSlots);
        Assert.Empty(_registry.Get(TypeKeys.Label).BehaviorSlots);
    }

    [Fact]
    public void CounterIsNonvisual_ClockIsVisual()
    {
        Assert.False(_registry.Get(TypeKeys.Counter).IsVisual);
        Assert.True(_registry.Get(TypeKeys.Clock).IsVisual);
        Assert.Null(_registry.Get(TypeKeys.Counter).RenderKey);
        Assert.Equal(TypeKeys.Clock, _registry.Get(TypeKeys.Clock).RenderKey);
    }

    [Fact]
    public void Containment_SeparatesVisualAndNonvisual()
    {
        var world = _registry.Get(TypeKeys.World);
        var desktop = _registry.Get(TypeKeys.Desktop);
        var panel = _registry.Get(TypeKeys.Panel);
        var counter = _registry.Get(TypeKeys.Counter);
        var label = _registry.Get(TypeKeys.Label);

        Assert.True(world.Accepts(counter));
        Assert.False(world.Accepts(label));
        Assert.True(desktop.Accepts(label));
        Assert.True(panel.Accepts(panel));
        Assert.False(panel.Accepts(counter));
        Assert.False(panel.Accepts(desktop));
        Assert.False(label.Accepts(label));
    }

    [Fact]
    public void DuplicateRegistration_Throws() =>
        Assert.Throws<InvalidOperationException>(() => _registry.Register(_registry.Get(TypeKeys.Label)));

    [Fact]
    public void PropertyDefinition_CoercesIntToDouble_AndValidates()
    {
        var width = _registry.Get(TypeKeys.Label).Properties[PropertyKeys.Width];

        Assert.Null(width.Validate(WorldValue.Of(10L), out var coerced));
        Assert.Equal(WorldValue.Of(10.0), coerced);
        Assert.NotNull(width.Validate(WorldValue.Of(-1.0), out _));
        Assert.NotNull(width.Validate(WorldValue.Of("10"), out _));
        Assert.NotNull(width.Validate(WorldValue.Null, out _));
    }
}
