using Avalonia.Automation;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 2 controls in the canvas: views show values, user input raises Changed, scripts don't.</summary>
public class ControlViewTests
{
    private static (ShellViewModel Shell, WorldViewHost Host, List<ObjectEvent> Events) Setup()
    {
        var shell = TestApp.CreateShell();
        var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var events = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => events.Add(e);
        return (shell, host, events);
    }

    [AvaloniaFact]
    public void CheckBox_ShowsValue_AndSwitchStyle()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var box = shell.World.Create<CheckBoxObject>("Agree");
        var view = Assert.IsType<CheckBoxView>(host.Views[box.Id]);
        Assert.False(view.DisplayedChecked);
        Assert.False(view.IsSwitch);
        Assert.Equal("Check box", view.DisplayedText);

        box.Checked = true;
        box.Text = "Ship it";
        box.Style = CheckBoxStyles.Switch;

        Assert.True(view.IsSwitch);
        Assert.True(view.DisplayedChecked);
        Assert.Equal("Ship it", view.DisplayedText);
    }

    [AvaloniaFact]
    public void CheckBox_UserToggleRaisesChanged_OnlyInInteractMode()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var box = shell.World.Create<CheckBoxObject>();
        var view = Assert.IsType<CheckBoxView>(host.Views[box.Id]);

        view.Toggle(); // design mode: ignored
        Assert.False(box.Checked);
        Assert.Empty(events);

        shell.Mode = CanvasMode.Interact;
        view.Toggle();
        Assert.True(box.Checked);
        Assert.Equal([new ObjectEvent(box.Id, SlotNames.Changed, WorldValue.Of(true))], events);

        box.Style = CheckBoxStyles.Switch;
        view.Toggle();
        Assert.False(box.Checked);
        Assert.Equal(WorldValue.Of(false), events[^1].Data);
    }

    [AvaloniaFact]
    public void CheckBox_ScriptChangeDoesNotRaiseChanged()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var box = shell.World.Create<CheckBoxObject>();
        shell.Mode = CanvasMode.Interact;

        box.Checked = true;
        box.Style = CheckBoxStyles.Switch;
        box.Checked = false;

        Assert.Empty(events);
        Assert.False(Assert.IsType<CheckBoxView>(host.Views[box.Id]).DisplayedChecked);
    }

    [AvaloniaFact]
    public void CheckBox_HasAutomationName()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var box = shell.World.Create<CheckBoxObject>("Agree");
        var view = host.Views[box.Id];
        var control = view.GetLogicalDescendants().OfType<Avalonia.Controls.CheckBox>().Single();
        Assert.Equal("Check box", AutomationProperties.GetName(control));

        box.Text = "";
        Assert.Equal("Agree", AutomationProperties.GetName(control));
    }

    [AvaloniaFact]
    public void CheckBox_ChangedBehavior_SeesNewValue_AndScriptedSetDoesNotLoop()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var __ = scripting;
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var box = shell.World.Create<CheckBoxObject>("Agree");
        var label = shell.World.Create<LabelObject>("Out");
        // The behavior writes back to the box itself; that must not raise Changed again.
        box.SetBehavior(SlotNames.Changed, """
            var label = World.Find<LabelObject>("Out");
            label.Text = label.Text + "|" + Event.Data!.AsBool();
            World.Get<CheckBoxObject>(Self.Id).Text = "seen";
            World.Find<CheckBoxObject>("Agree").Checked = Event.Data!.AsBool();
            """);
        var view = Assert.IsType<CheckBoxView>(host.Views[box.Id]);
        label.Text = "";

        shell.Mode = CanvasMode.Interact;
        view.Toggle();
        shell.PumpUntil(() => scripting.Session.Behaviors.CompletedInvocations == 1);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal("seen", box.Text);
        Assert.Equal("|True", label.Text);
        Assert.True(box.Checked);
        Assert.Equal(1, scripting.Session.Behaviors.CompletedInvocations);
    }

    [AvaloniaFact]
    public void Dropdown_ShowsItemsSelectionAndPlaceholder()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var dropdown = shell.World.Create<DropdownObject>("Status");
        var view = Assert.IsType<DropdownView>(host.Views[dropdown.Id]);
        Assert.Equal(["Option 1", "Option 2", "Option 3"], view.DisplayedItems);
        Assert.Equal("", view.DisplayedSelection);
        Assert.Equal("Choose…", view.DisplayedPlaceholder);

        dropdown.Items = ["open", "closed"];
        dropdown.Selected = "closed";
        Assert.Equal(["open", "closed"], view.DisplayedItems);
        Assert.Equal("closed", view.DisplayedSelection);

        var combo = view.GetLogicalDescendants().OfType<Avalonia.Controls.ComboBox>().Single();
        Assert.Equal("Status", AutomationProperties.GetName(combo));
    }

    [AvaloniaFact]
    public void Dropdown_UserChoiceRaisesChanged_ScriptsAndDanglingClearsDoNot()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var dropdown = shell.World.Create<DropdownObject>();
        var view = Assert.IsType<DropdownView>(host.Views[dropdown.Id]);

        view.Choose("Option 2"); // design mode: ignored
        Assert.Equal("", dropdown.Selected);

        shell.Mode = CanvasMode.Interact;
        view.Choose("Option 2");
        Assert.Equal("Option 2", dropdown.Selected);
        Assert.Equal([new ObjectEvent(dropdown.Id, SlotNames.Changed, WorldValue.Of("Option 2"))], events);

        dropdown.Selected = "Option 3";
        dropdown.Items = ["x", "y"];
        Assert.Equal("", dropdown.Selected);
        Assert.Equal("", view.DisplayedSelection);
        Assert.Single(events);
    }

    [AvaloniaFact]
    public void RadioGroup_ShowsItems_UserChoiceRaisesChanged()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var radio = shell.World.Create<RadioGroupObject>("Size");
        var view = Assert.IsType<RadioGroupView>(host.Views[radio.Id]);
        Assert.Equal(["Option 1", "Option 2", "Option 3"], view.Buttons.Select(b => (string?)b.Content));
        Assert.False(view.IsHorizontal);

        radio.Items = ["S", "M", "L"];
        radio.Orientation = Orientations.Horizontal;
        radio.Selected = "M";
        Assert.True(view.IsHorizontal);
        Assert.Equal("M", view.DisplayedSelection);
        Assert.Equal("L", AutomationProperties.GetName(view.Buttons[2]));
        Assert.Empty(events);

        shell.Mode = CanvasMode.Interact;
        view.Choose("L");
        Assert.Equal("L", radio.Selected);
        Assert.Equal("L", view.DisplayedSelection);
        Assert.Equal([new ObjectEvent(radio.Id, SlotNames.Changed, WorldValue.Of("L"))], events);
    }
}
