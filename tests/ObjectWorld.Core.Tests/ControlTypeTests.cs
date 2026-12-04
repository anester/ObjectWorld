using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

/// <summary>Spec 2 controls: defaults, slots and validation of the built-in control types.</summary>
public class ControlTypeTests
{
    private readonly TypeRegistry _registry = BuiltInTypes.CreateRegistry();

    [Fact]
    public void CheckBox_Defaults()
    {
        var type = _registry.Get(TypeKeys.CheckBox);
        Assert.True(type.IsVisual);
        Assert.Equal(BuiltInTypes.ControlsCategory, type.Category);
        Assert.Equal([SlotNames.Changed], type.BehaviorSlots);
        Assert.Equal("Check box", type.Properties[PropertyKeys.Text].DefaultValue.AsString());
        Assert.False(type.Properties[PropertyKeys.Checked].DefaultValue.AsBool());
        Assert.Equal(CheckBoxStyles.CheckBox, type.Properties[PropertyKeys.Style].DefaultValue.AsString());
    }

    [Fact]
    public void CheckBox_HandleReadsAndWrites_AndStyleIsValidated()
    {
        var world = TestWorld.Create();
        var box = world.Create<CheckBoxObject>("Agree");
        box.Checked = true;
        box.Style = CheckBoxStyles.Switch;
        box.Text = "I agree";

        Assert.True(box.Checked);
        Assert.Equal("switch", box.Style);
        Assert.Equal("I agree", box.Text);
        Assert.ThrowsAny<WorldException>(() => box.Style = "radio");
        Assert.ThrowsAny<WorldException>(() => box.SetProperty(PropertyKeys.Checked, "yes"));
        Assert.Equal("switch", box.Style);
    }

    [Fact]
    public void OneOf_IsCaseInsensitive_AndNamesTheChoices()
    {
        var rule = PropertyDefinition.OneOf("a", "b");
        Assert.Null(rule(WorldValue.Of("B")));
        Assert.Contains("a, b", rule(WorldValue.Of("c")));
    }
}
