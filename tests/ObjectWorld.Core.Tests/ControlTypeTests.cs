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

    [Theory]
    [InlineData(TypeKeys.Dropdown)]
    [InlineData(TypeKeys.RadioGroup)]
    public void Choice_Defaults(string key)
    {
        var type = _registry.Get(key);
        Assert.Equal(BuiltInTypes.ControlsCategory, type.Category);
        Assert.Equal([SlotNames.Changed], type.BehaviorSlots);
        Assert.Equal(["Option 1", "Option 2", "Option 3"], BuiltInTypes.ItemTexts(type.Properties[PropertyKeys.Items].DefaultValue));
        Assert.Equal("", type.Properties[PropertyKeys.Selected].DefaultValue.AsString());
    }

    [Fact]
    public void Dropdown_SelectedMustBeAnItem()
    {
        var world = TestWorld.Create();
        var dropdown = world.Create<DropdownObject>();
        dropdown.Items = ["open", "closed"];
        dropdown.Selected = "closed";
        Assert.Equal(1, dropdown.SelectedIndex);

        var error = Assert.ThrowsAny<WorldException>(() => dropdown.Selected = "pending");
        Assert.Contains("one of the items", error.Message);
        Assert.Equal("closed", dropdown.Selected);

        dropdown.Selected = "";
        Assert.Equal(-1, dropdown.SelectedIndex);
        dropdown.SelectedIndex = 0;
        Assert.Equal("open", dropdown.Selected);
    }

    [Fact]
    public void Choice_ItemsLeavingSelectionDangling_ClearIt_InOneChange()
    {
        var world = TestWorld.Create();
        var radio = world.Create<RadioGroupObject>();
        radio.Items = ["a", "b"];
        radio.Selected = "b";
        var changes = world.RecordChanges();

        radio.Items = ["a", "c"];

        Assert.Equal("", radio.Selected);
        var change = Assert.Single(changes);
        Assert.Contains(PropertyKeys.Selected, change.ChangedKeys);
        Assert.Contains(PropertyKeys.Items, change.ChangedKeys);

        radio.Selected = "c";
        radio.Items = ["c", "d"]; // still present: kept
        Assert.Equal("c", radio.Selected);
    }

    [Fact]
    public void Choice_ItemsMustBeText_AndOrientationIsValidated()
    {
        var world = TestWorld.Create();
        var radio = world.Create<RadioGroupObject>();
        Assert.ThrowsAny<WorldException>(() => radio.SetProperty(PropertyKeys.Items, new object[] { "a", 2 }));
        Assert.ThrowsAny<WorldException>(() => radio.Orientation = "diagonal");
        radio.Orientation = Orientations.Horizontal;
        Assert.Equal("horizontal", radio.Orientation);
    }

    [Fact]
    public void Numbers_Defaults()
    {
        Assert.Equal([SlotNames.Changed], _registry.Get(TypeKeys.NumberBox).BehaviorSlots);
        Assert.Equal([SlotNames.Changed], _registry.Get(TypeKeys.Slider).BehaviorSlots);
        Assert.Empty(_registry.Get(TypeKeys.ProgressBar).BehaviorSlots);
        var slider = _registry.Get(TypeKeys.Slider);
        Assert.Equal(0.0, slider.Properties[PropertyKeys.Min].DefaultValue.AsDouble());
        Assert.Equal(100.0, slider.Properties[PropertyKeys.Max].DefaultValue.AsDouble());
        Assert.True(slider.Properties[PropertyKeys.ShowValue].DefaultValue.AsBool());
        Assert.Equal(0L, _registry.Get(TypeKeys.NumberBox).Properties[PropertyKeys.Decimals].DefaultValue.AsInt());
        Assert.Equal(ProgressStates.Normal, _registry.Get(TypeKeys.ProgressBar).Properties[PropertyKeys.State].DefaultValue.AsString());
    }

    [Fact]
    public void Numbers_ValueOutsideRangeIsRejected_RangeChangesClamp()
    {
        var world = TestWorld.Create();
        var slider = world.Create<SliderObject>();
        slider.Value = 40;

        var error = Assert.ThrowsAny<WorldException>(() => slider.Value = 150);
        Assert.Contains("between 0 and 100", error.Message);
        Assert.Equal(40, slider.Value);

        slider.Max = 30;
        Assert.Equal(30, slider.Value);
        Assert.ThrowsAny<WorldException>(() => slider.Min = 50); // above max
        slider.SetRange(200, 300);
        Assert.Equal((200.0, 300.0, 200.0), (slider.Min, slider.Max, slider.Value));
    }

    [Fact]
    public void Numbers_StepDecimalsAndStateAreValidated()
    {
        var world = TestWorld.Create();
        var box = world.Create<NumberBoxObject>();
        Assert.ThrowsAny<WorldException>(() => box.Step = 0);
        Assert.ThrowsAny<WorldException>(() => box.Decimals = 11);
        box.Decimals = 2;
        box.Value = -12.5;
        Assert.Equal(-12.5, box.Value);

        var bar = world.Create<ProgressBarObject>();
        Assert.ThrowsAny<WorldException>(() => bar.State = "panic");
        bar.State = ProgressStates.Warning;
        bar.Indeterminate = true;
        Assert.Equal("warning", bar.State);
    }

    [Fact]
    public void ImageAndHyperlink_Defaults_AndValidation()
    {
        Assert.Equal([SlotNames.Click], _registry.Get(TypeKeys.Image).BehaviorSlots);
        Assert.Equal([SlotNames.Click], _registry.Get(TypeKeys.Hyperlink).BehaviorSlots);
        var world = TestWorld.Create();
        var image = world.Create<ImageObject>();
        Assert.Equal(("", ImageStretches.Uniform), (image.Path, image.Stretch));
        Assert.ThrowsAny<WorldException>(() => image.Stretch = "tile");
        image.Path = "images/logo.png"; // stored as given
        Assert.Equal("images/logo.png", image.Path);

        var link = world.Create<HyperlinkObject>();
        link.Url = "https://example.com";
        Assert.Equal("Link", link.Text);
    }

    [Fact]
    public void DatePicker_Defaults_AndStoresUtc()
    {
        var type = _registry.Get(TypeKeys.DatePicker);
        Assert.Equal(BuiltInTypes.ControlsCategory, type.Category);
        Assert.Equal([SlotNames.Changed], type.BehaviorSlots);
        var world = TestWorld.Create();
        var picker = world.Create<DatePickerObject>();
        Assert.Null(picker.Value);
        Assert.False(picker.IncludeTime);

        var moment = new DateTimeOffset(2026, 12, 4, 9, 30, 0, TimeSpan.FromHours(-5));
        picker.Value = moment;
        Assert.Equal(moment, picker.Value);
        Assert.Equal(TimeSpan.Zero, picker.Value!.Value.Offset);

        // Any route, not just the handle, stores UTC.
        world.ExecuteOrThrow(new Commands.SetPropertyCommand(picker.Id, PropertyKeys.Value, WorldValue.Of(moment.AddDays(1))));
        Assert.Equal(new DateTimeOffset(2026, 12, 5, 14, 30, 0, TimeSpan.Zero), picker.Value);
        Assert.Equal(TimeSpan.Zero, picker.Value!.Value.Offset);

        picker.Value = null;
        Assert.Null(picker.Value);
        Assert.ThrowsAny<WorldException>(() => world.ExecuteOrThrow(new Commands.SetPropertyCommand(picker.Id, PropertyKeys.Value, WorldValue.Of("tomorrow"))));
    }

    [Fact]
    public void GroupBox_IsAVisualContainer_WithTitle()
    {
        var type = _registry.Get(TypeKeys.GroupBox);
        Assert.Equal(BuiltInTypes.ControlsCategory, type.Category);
        Assert.True(type.Accepts(_registry.Get(TypeKeys.CheckBox)));
        Assert.False(type.Accepts(_registry.Get(TypeKeys.Counter)));
        var world = TestWorld.Create();
        var group = world.Create<GroupBoxObject>();
        Assert.Equal("Group", group.Title);
        group.Title = "Shipping";
        Assert.Equal("Shipping", group.Title);
    }

    [Fact]
    public void TextBox_NewOptions_Defaults_AndValidation()
    {
        var type = _registry.Get(TypeKeys.TextBox);
        Assert.Equal(2, type.SchemaVersion);
        var world = TestWorld.Create();
        var box = world.Create<TextBoxObject>();
        Assert.Equal(("", false, false, TextChangeModes.Commit), (box.Placeholder, box.Multiline, box.ReadOnly, box.ChangeOn));
        Assert.ThrowsAny<WorldException>(() => box.ChangeOn = "blur");

        var props = new Dictionary<string, WorldValue>();
        type.MigrateProperties!(1, props);
        Assert.Equal(WorldValue.Of(TextChangeModes.Keystroke), props[PropertyKeys.ChangeOn]);
    }

    [Fact]
    public void Panel_Scroll_IsValidated_AndPositionIsRuntimeOnly()
    {
        var type = _registry.Get(TypeKeys.Panel);
        Assert.True(type.Properties[PropertyKeys.Scroll].Persisted);
        Assert.False(type.Properties[PropertyKeys.ScrollX].Persisted);
        Assert.False(type.Properties[PropertyKeys.ScrollY].Persisted);
        var world = TestWorld.Create();
        var panel = world.Create<PanelObject>();
        Assert.Equal(ScrollModes.None, panel.Scroll);
        Assert.ThrowsAny<WorldException>(() => panel.Scroll = "sideways");
        panel.ScrollTo(-5, 40);
        Assert.Equal((0.0, 40.0), (panel.ScrollX, panel.ScrollY));
    }

    [Fact]
    public void Tabs_SelectedIndexStaysOnAnExistingPage_AndEveryVisualHasATab()
    {
        var type = _registry.Get(TypeKeys.Tabs);
        Assert.Equal(ContainmentKind.Visual, type.Containment);
        Assert.Equal([SlotNames.SelectionChanged], type.BehaviorSlots);
        Assert.All(_registry.All.Where(t => t.IsVisual && t.Key != TypeKeys.Desktop), t => Assert.True(t.Properties.ContainsKey(PropertyKeys.Tab), t.Key));

        var world = TestWorld.Create();
        var tabs = world.Create<TabsObject>();
        Assert.Equal(["Page 1", "Page 2"], tabs.Tabs);
        tabs.Tabs = ["General", "Shipping", "Billing"];
        tabs.SelectedIndex = 2;
        Assert.ThrowsAny<WorldException>(() => tabs.SelectedIndex = 3);
        tabs.Tabs = ["General", "Shipping"]; // the selected page went away: the last one is selected
        Assert.Equal(1, tabs.SelectedIndex);
        Assert.ThrowsAny<WorldException>(() => tabs.Tabs = []);

        var label = world.Create<LabelObject>();
        Assert.Equal(0, label.Tab);
        label.Tab = 1;
        Assert.Equal(1, label.Tab);
    }

    [Fact]
    public void World_RunScale_DefaultsToNone_AndIsValidated() // Spec 3 §5
    {
        var world = TestWorld.Create();
        var root = world.Get<WorldObject>(world.RootId);
        Assert.Equal(RunScales.None, root.RunScale);
        root.RunScale = RunScales.FillWidth;
        Assert.Equal(RunScales.FillWidth, root.RunScale);
        Assert.ThrowsAny<WorldException>(() => root.RunScale = "stretch");
    }

    [Fact]
    public void World_DesktopSize_DefaultsToFixed_AndTheDesktopHasAMinimumSize() // Spec 8 §3
    {
        var world = TestWorld.Create();
        var root = world.Get<WorldObject>(world.RootId);
        Assert.Equal(DesktopSizes.Fixed, root.DesktopSize);
        root.DesktopSize = DesktopSizes.Stretch;
        Assert.ThrowsAny<WorldException>(() => root.DesktopSize = "fit");

        var desktop = world.Desktop;
        Assert.Equal((800.0, 600.0), (desktop.MinWidth, desktop.MinHeight));
        Assert.Equal((1600.0, 1000.0), (desktop.ActualWidth, desktop.ActualHeight)); // not laid out: the designed size
        var revision = world.Revision;
        world.DesktopActualSize = new DesktopActualSize(1234, 567);
        Assert.Equal((1234.0, 567.0), (desktop.ActualWidth, desktop.ActualHeight));
        Assert.Equal(revision, world.Revision); // runtime-only, never a change
        Assert.Contains(SlotNames.Resized, world.Types.Get(TypeKeys.Desktop).BehaviorSlots);
    }

    [Fact]
    public void Handles_Dock_Margin_Padding_AndActualBounds() // Spec 9 §6
    {
        var world = TestWorld.Create();
        var panel = world.Create<PanelObject>();
        Assert.Equal(DockModes.None, panel.Dock);
        panel.Dock = DockModes.Left;
        panel.Margin = 4;
        panel.Padding = 6;
        world.Desktop.Padding = 2;
        Assert.Equal((DockModes.Left, 4.0, 6.0, 2.0), (panel.Dock, panel.Margin, panel.Padding, world.Desktop.Padding));
        Assert.ThrowsAny<WorldException>(() => panel.Dock = "sideways");

        Assert.Equal((panel.X, panel.Y, panel.Width, panel.Height), (panel.ActualX, panel.ActualY, panel.ActualWidth, panel.ActualHeight));
        world.SetActualBounds(panel.Id, new ActualBounds(6, 6, 300, 988));
        Assert.Equal((6.0, 6.0, 300.0, 988.0), (panel.ActualX, panel.ActualY, panel.ActualWidth, panel.ActualHeight));

        panel.Dock = DockModes.None; // keeps the place it was shown at
        Assert.Equal((6.0, 6.0, 300.0, 988.0), (panel.X, panel.Y, panel.Width, panel.Height));
    }

    [Fact]
    public void Window_Defaults_Validation_AndHandle() // Spec 10 §1
    {
        var world = TestWorld.Create();
        var type = world.Types.Get(TypeKeys.Window);
        Assert.True(type.IsContainer && type.IsUserCreatable);
        Assert.Equal(["StateChanged", "Closing", "Closed", "Moved", "Resized"], type.BehaviorSlots);

        var window = world.Create<WindowObject>("Orders");
        Assert.Equal((WindowStates.Normal, true, "Window"), (window.WindowState, window.Visible, window.GetProperty(PropertyKeys.Icon).AsString()));
        Assert.True(new[] { PropertyKeys.CanMove, PropertyKeys.CanResize, PropertyKeys.CanMinimize, PropertyKeys.CanMaximize, PropertyKeys.CanClose }
            .All(k => window.GetProperty(k).AsBool()));
        Assert.Equal(CloseActions.Hide, window.GetProperty(PropertyKeys.CloseAction).AsString());
        Assert.Equal((120.0, 80.0), (window.GetProperty(PropertyKeys.MinWidth).AsDouble(), window.GetProperty(PropertyKeys.MinHeight).AsDouble()));
        Assert.True(window.GetProperty(PropertyKeys.IconX).IsNull);
        Assert.ThrowsAny<WorldException>(() => window.WindowState = "tiny");
        Assert.ThrowsAny<WorldException>(() => window.SetProperty(PropertyKeys.CloseAction, "explode"));

        window.Maximize();
        window.Minimize();
        Assert.Equal(WindowStates.Minimized, window.WindowState);
        window.Restore(); // back to the state it had before minimizing
        Assert.Equal(WindowStates.Maximized, window.WindowState);
        window.Restore();
        Assert.Equal(WindowStates.Normal, window.WindowState);

        var other = world.Create<WindowObject>();
        Assert.True(other.IsActive);
        Assert.False(window.IsActive);
        window.BringToFront();
        Assert.True(window.IsActive);
        window.Minimize();
        Assert.True(other.IsActive); // a minimized window isn't active

        window.Close();
        Assert.False(window.Visible);
        window.Show();
        Assert.True(window.Visible);
        var child = world.Create<LabelObject>();
        world.Execute(new Commands.ReparentCommand(child.Id, other.Id));
        other.SetProperty(PropertyKeys.CloseAction, CloseActions.Delete);
        other.Close();
        Assert.False(world.Contains(other.Id) || world.Contains(child.Id));
    }
}
