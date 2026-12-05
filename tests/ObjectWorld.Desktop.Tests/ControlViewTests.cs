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

    [AvaloniaFact]
    public void NumberBox_ShowsValue_UserEntryRoundsAndRaisesChanged_InvalidTextReverts()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var box = shell.World.Create<NumberBoxObject>("Qty");
        box.Decimals = 1;
        box.SetRange(0, 10);
        box.Value = 2.5;
        var view = Assert.IsType<NumberBoxView>(host.Views[box.Id]);
        Assert.Equal(2.5, view.DisplayedValue);

        view.EnterText("7"); // design mode: ignored
        Assert.Equal(2.5, box.Value);

        shell.Mode = CanvasMode.Interact;
        view.EnterText(7.26.ToString(System.Globalization.CultureInfo.CurrentCulture));
        Assert.Equal(7.3, box.Value);
        Assert.Equal([new ObjectEvent(box.Id, SlotNames.Changed, WorldValue.Of(7.3))], events);

        view.EnterText("lots");
        Assert.Equal(7.3, box.Value);
        Assert.Equal(7.3, view.DisplayedValue);

        view.EnterText("99"); // clamped to max
        Assert.Equal(10, box.Value);

        view.Spin(-1);
        Assert.Equal(9, box.Value);
        Assert.Equal(3, events.Count);
        Assert.Equal(WorldValue.Of(9.0), events[^1].Data);
    }

    [AvaloniaFact]
    public void Slider_ChangedFiresOnRelease_NotDuringDrag()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var slider = shell.World.Create<SliderObject>("Volume");
        slider.Step = 5;
        var view = Assert.IsType<SliderView>(host.Views[slider.Id]);
        Assert.Equal("0", view.DisplayedValueText);
        shell.Mode = CanvasMode.Interact;

        view.BeginDrag();
        view.MoveTo(12);
        view.MoveTo(33);
        Assert.Equal(35, view.DisplayedValue);
        Assert.Equal("35", view.DisplayedValueText);
        Assert.Equal(0, slider.Value);
        Assert.Empty(events);

        view.EndDrag();
        Assert.Equal(35, slider.Value);
        Assert.Equal([new ObjectEvent(slider.Id, SlotNames.Changed, WorldValue.Of(35.0))], events);

        view.MoveTo(50); // a click or key: right away
        Assert.Equal(50, slider.Value);
        Assert.Equal(2, events.Count);

        slider.Value = 80; // script: shown, no event
        slider.ShowValue = false;
        Assert.Equal(80, view.DisplayedValue);
        Assert.Equal("", view.DisplayedValueText);
        Assert.Equal(2, events.Count);
    }

    [AvaloniaFact]
    public void ProgressBar_ShowsValueStateAndIndeterminate()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var bar = shell.World.Create<ProgressBarObject>();
        var view = Assert.IsType<ProgressBarView>(host.Views[bar.Id]);
        Assert.Same(ControlViews.NormalBrush, view.Fill);

        bar.Value = 60;
        bar.State = ProgressStates.Error;
        bar.Indeterminate = true;

        Assert.Equal(60, view.DisplayedValue);
        Assert.Same(ControlViews.ErrorBrush, view.Fill);
        Assert.True(view.IsIndeterminate);
    }

    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    [AvaloniaFact]
    public void Image_LoadsAbsoluteAndRelativeFiles_ShowsPlaceholderOtherwise()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ObjectWorld.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "dot.png"), Convert.FromBase64String(OnePixelPng));
            var (shell, host, events) = Setup();
            using var _ = host;
            var image = shell.World.Create<ImageObject>("Logo");
            var view = Assert.IsType<ImageView>(host.Views[image.Id]);
            Assert.False(view.HasImage);
            Assert.Equal("No image file set", view.PlaceholderText);

            image.Path = Path.Combine(folder, "dot.png");
            Assert.True(view.HasImage);
            Assert.Equal("", view.PlaceholderText);

            image.Path = "dot.png"; // relative, but the world has no folder yet
            Assert.False(view.HasImage);
            Assert.Contains("relative", view.PlaceholderText);

            shell.WorldFolderProvider = () => folder;
            image.Stretch = ImageStretches.Fill;
            Assert.True(view.HasImage);
            Assert.Equal(Avalonia.Media.Stretch.Fill, view.DisplayedStretch);

            image.Path = "missing.png";
            Assert.Contains("not found", view.PlaceholderText);
            image.Path = "https://example.com/a.png";
            Assert.Equal("Only local image files can be shown", view.PlaceholderText);

            view.Click();
            Assert.Empty(events);
            shell.Mode = CanvasMode.Interact;
            view.Click();
            Assert.Equal([new ObjectEvent(image.Id, SlotNames.Click)], events);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Hyperlink_RaisesClick_AndOpensOnlyWebLinks()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var opened = new List<Uri>();
        shell.UrlLauncher = opened.Add; // never the real browser in tests
        var link = shell.World.Create<HyperlinkObject>("Docs");
        var view = Assert.IsType<HyperlinkView>(host.Views[link.Id]);
        Assert.Equal("Link", view.DisplayedText);

        view.Click(); // design mode
        Assert.Empty(opened);

        shell.Mode = CanvasMode.Interact;
        link.Url = "https://example.com/docs";
        view.Click();
        Assert.Equal([new Uri("https://example.com/docs")], opened);
        Assert.Equal([new ObjectEvent(link.Id, SlotNames.Click)], events);

        link.Url = "file:///C:/Windows/notepad.exe";
        view.Click();
        Assert.Single(opened);
        Assert.Equal(2, events.Count); // Click still fires; the link is refused
        Assert.Contains("Only http and https", shell.StatusMessage);

        link.Text = "";
        Assert.Equal("file:///C:/Windows/notepad.exe", view.DisplayedText);
    }

    [AvaloniaFact]
    public void DatePicker_DateOnly_ShowsAndPicksUtcDates()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var picker = shell.World.Create<DatePickerObject>("Due");
        var view = Assert.IsType<DatePickerView>(host.Views[picker.Id]);
        Assert.Null(view.DisplayedDate);
        Assert.False(view.ShowsTime);

        picker.Value = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTime(2026, 3, 1), view.DisplayedDate); // the UTC date, whatever the local zone
        Assert.Empty(events); // a script setting the value doesn't raise Changed

        view.PickDate(new DateTime(2026, 4, 2)); // design mode: ignored
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), picker.Value);

        shell.Mode = CanvasMode.Interact;
        view.PickDate(new DateTime(2026, 4, 2));
        var expected = new DateTimeOffset(2026, 4, 2, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, picker.Value);
        Assert.Equal([new ObjectEvent(picker.Id, SlotNames.Changed, WorldValue.Of(expected))], events);

        view.PickDate(null);
        Assert.Null(picker.Value);
        Assert.Equal(WorldValue.Null, events[^1].Data);
        Assert.Equal("Due", Avalonia.Automation.AutomationProperties.GetName(view.GetLogicalDescendants().OfType<Avalonia.Controls.CalendarDatePicker>().Single()));
    }

    [AvaloniaFact]
    public void DatePicker_WithTime_UsesLocalTime()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var picker = shell.World.Create<DatePickerObject>();
        picker.IncludeTime = true;
        var view = Assert.IsType<DatePickerView>(host.Views[picker.Id]);
        Assert.True(view.ShowsTime);

        var utc = new DateTimeOffset(2026, 7, 15, 18, 45, 0, TimeSpan.Zero);
        picker.Value = utc;
        var local = utc.ToLocalTime();
        Assert.Equal(local.Date, view.DisplayedDate);
        Assert.Equal(local.TimeOfDay, view.DisplayedTime);

        shell.Mode = CanvasMode.Interact;
        view.PickTime(new TimeSpan(8, 15, 0));
        var expected = DatePickerView.Compose(local.Date, new TimeSpan(8, 15, 0), includeTime: true)!.Value;
        Assert.Equal(expected, picker.Value);
        Assert.Equal(TimeSpan.Zero, picker.Value!.Value.Offset);
        Assert.Equal(new TimeSpan(8, 15, 0), expected.ToLocalTime().TimeOfDay);
        Assert.Equal([new ObjectEvent(picker.Id, SlotNames.Changed, WorldValue.Of(expected))], events);

        picker.IncludeTime = false;
        Assert.False(view.ShowsTime);
        Assert.Equal(expected.UtcDateTime.Date, view.DisplayedDate);
    }

    [AvaloniaFact]
    public void GroupBox_ShowsTitle_AndHoldsNewControlsWhenSelected()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var group = shell.World.Create<GroupBoxObject>("Address");
        var view = Assert.IsType<GroupBoxView>(host.Views[group.Id]);
        Assert.Equal("Group", view.DisplayedTitle);
        group.Title = "Shipping address";
        Assert.Equal("Shipping address", view.DisplayedTitle);

        shell.SelectedId = group.Id;
        var created = shell.CreateFromPalette(TypeKeys.TextBox);
        Assert.True(created.Succeeded);
        Assert.Equal(group.Id, shell.World.TryGetSnapshot(created.ObjectId!.Value)!.ParentId);
        Assert.Contains(host.Views[created.ObjectId!.Value], view.ChildHost.Children);
    }

    [AvaloniaFact]
    public void TextBox_CommitMode_StoresAndRaisesChangedOnlyOnCommit()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var box = shell.World.Create<TextBoxObject>("Name");
        var view = Assert.IsType<TextBoxView>(host.Views[box.Id]);
        Assert.True(view.CommitsOnly);

        view.Type("ignored"); // design mode
        view.Commit();
        Assert.Equal("", box.Text);

        shell.Mode = CanvasMode.Interact;
        view.Type("Ad");
        view.Type("Ada");
        Assert.Equal("", box.Text); // not stored per keystroke
        Assert.Empty(events);
        box.Placeholder = "Name"; // another property changing keeps the draft
        Assert.Equal("Ada", view.DisplayedText);

        view.Commit();
        Assert.Equal("Ada", box.Text);
        Assert.Equal([new ObjectEvent(box.Id, SlotNames.Changed, WorldValue.Of("Ada"))], events);
        view.Commit(); // nothing new to commit
        Assert.Single(events);

        box.Text = "from a script";
        Assert.Equal("from a script", view.DisplayedText);
        Assert.Single(events);
    }

    [AvaloniaFact]
    public void TextBox_KeystrokeMode_StoresEveryKeystroke_AndViewRaisesNothing()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var box = shell.World.Create<TextBoxObject>();
        box.ChangeOn = TextChangeModes.Keystroke;
        var view = Assert.IsType<TextBoxView>(host.Views[box.Id]);
        Assert.False(view.CommitsOnly);

        shell.Mode = CanvasMode.Interact;
        view.Type("a");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); // TextChanged is posted
        Assert.Equal("a", box.Text);
        view.Commit();
        Assert.Empty(events); // the behavior engine raises Changed from the text change instead
    }

    [AvaloniaFact]
    public void TextBox_PlaceholderMultilineReadOnly()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var box = shell.World.Create<TextBoxObject>();
        var view = Assert.IsType<TextBoxView>(host.Views[box.Id]);
        Assert.Equal(("", false, false), (view.DisplayedPlaceholder, view.IsMultiline, view.IsReadOnly));

        box.Placeholder = "Your name";
        box.Multiline = true;
        box.ReadOnly = true;
        Assert.Equal(("Your name", true, true), (view.DisplayedPlaceholder, view.IsMultiline, view.IsReadOnly));

        shell.Mode = CanvasMode.Interact;
        view.Type("typed");
        view.Commit();
        Assert.Equal("", box.Text); // read-only
    }

    [AvaloniaFact]
    public void ScrollingPanel_ExtentFollowsChildren_AndScrollPositionIsSharedWithScripts() // Spec 2 §2
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var window = new Avalonia.Controls.Window { Content = host.DesktopCanvas, Width = 1200, Height = 900 };
        window.Show();
        var panel = shell.World.Create<PanelObject>("Long form");
        var label = shell.World.Create<LabelObject>();
        shell.World.ExecuteOrThrow(new Core.Commands.ReparentCommand(label.Id, panel.Id));
        shell.World.ExecuteOrThrow(new Core.Commands.SetPropertiesCommand(label.Id, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.X] = WorldValue.Of(500.0),
            [PropertyKeys.Y] = WorldValue.Of(400.0),
        }));
        var view = Assert.IsType<PanelView>(host.Views[panel.Id]);
        Assert.Equal(new Avalonia.Size(500 + 120 + 8, 400 + 24 + 8), view.ScrollExtent);

        Assert.Equal(ScrollModes.None, panel.Scroll);
        Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, view.Scroller.VerticalScrollBarVisibility);
        panel.Scroll = ScrollModes.Both;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, view.Scroller.VerticalScrollBarVisibility);
        Assert.Equal(view.ScrollExtent, view.Scroller.Extent);

        panel.ScrollTo(100, 50); // a script
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Avalonia.Vector(100, 50), view.Scroller.Offset);

        view.Scroller.Offset = new Avalonia.Vector(20, 30); // the user
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal((20.0, 30.0), (panel.ScrollX, panel.ScrollY));

        label.X = 900; // moving a child grows the extent
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(900 + 120 + 8, view.Scroller.Extent.Width);
        window.Close();
    }

    [AvaloniaFact]
    public void Tabs_ShowOnlyTheSelectedPage_AndUserSwitchingRaisesSelectionChanged()
    {
        var (shell, host, events) = Setup();
        using var _ = host;
        var tabs = shell.World.Create<TabsObject>("Order");
        var view = Assert.IsType<TabsView>(host.Views[tabs.Id]);
        Assert.Equal(["Page 1", "Page 2"], view.Titles);

        shell.SelectedId = tabs.Id;
        var first = shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value; // lands on page 0
        tabs.SelectedIndex = 1; // a script (or the inspector in design mode): no event
        shell.SelectedId = tabs.Id;
        var second = shell.CreateFromPalette(TypeKeys.CheckBox).ObjectId!.Value; // lands on page 1
        Assert.Equal(1, shell.World.Get<CheckBoxObject>(second).Tab);
        Assert.Equal([second], view.VisibleChildren);
        Assert.Empty(events);

        shell.Mode = CanvasMode.Interact;
        view.SelectPage(0);
        Assert.Equal(0, tabs.SelectedIndex);
        Assert.Equal([first], view.VisibleChildren);
        Assert.Equal([new ObjectEvent(tabs.Id, SlotNames.SelectionChanged, WorldValue.Of(0L))], events);

        shell.World.Get<CheckBoxObject>(second).Tab = 0; // moving a child to another page
        Assert.Equal([first, second], view.VisibleChildren);

        shell.World.Get<LabelObject>(first).Tab = 5; // past the last page: shown on the last page
        tabs.SelectedIndex = 1;
        Assert.Equal([first], view.VisibleChildren);
    }

    [AvaloniaFact]
    public void Inspector_ShowsTheTabProperty_OnlyInsideTabs()
    {
        var (shell, host, _) = Setup();
        using var _ = host;
        var tabs = shell.World.Create<TabsObject>();
        var outside = shell.World.Create<LabelObject>();
        shell.SelectedId = tabs.Id;
        var inside = shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;

        shell.SelectedId = outside.Id;
        Assert.DoesNotContain(shell.Inspector.Properties, r => r.Key == PropertyKeys.Tab);
        shell.SelectedId = inside;
        Assert.Contains(shell.Inspector.Properties, r => r.Key == PropertyKeys.Tab);
    }
}
