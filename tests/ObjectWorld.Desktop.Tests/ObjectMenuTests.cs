using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using Xunit;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 30: the shared right-click menu, driven in design mode.</summary>
public sealed class ObjectMenuTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly MemoryClipboard _clipboard = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly List<ObjectId> _closed = [];
    private readonly List<ObjectEvent> _events = [];
    private readonly ObjectMenu _menu;
    private int _propertiesShown;

    public ObjectMenuTests()
    {
        _shell.ObjectEventRaised += (_, e) => _events.Add(e);
        _menu = new ObjectMenu(_shell, new EditOperations(_shell, () => _clipboard), _dialogs, () => _clipboard,
            id => { _closed.Add(id); return Task.FromResult(true); }, () => _propertiesShown++);
    }

    private static async Task Run(IReadOnlyList<MenuEntry> entries, string header)
    {
        var entry = entries.Single(e => e.Header == header);
        Assert.True(entry.Enabled, $"{header} is disabled");
        await entry.Run!();
    }

    [Fact]
    public async Task Button_Click_RaisesClickOnce_InDesignMode()
    {
        var button = _shell.World.Create<ButtonObject>("Go");
        Assert.Equal(CanvasMode.Design, _shell.Mode);
        await Run(_menu.For(button.Id), "Click");
        Assert.Equal(SlotNames.Click, Assert.Single(_events).Slot);
    }

    [Fact]
    public async Task CheckBox_Toggle_FlipsAndRaisesChanged()
    {
        var box = _shell.World.Create<CheckBoxObject>("Agree");
        await Run(_menu.For(box.Id), "Toggle");
        Assert.True(_shell.World.GetSnapshot(box.Id).GetProperty(PropertyKeys.Checked).AsBool());
        Assert.Equal(SlotNames.Changed, Assert.Single(_events).Slot);
        // Check is now pointless, Uncheck is available.
        var entries = _menu.For(box.Id);
        Assert.False(entries.Single(e => e.Header == "Check").Enabled);
        await Run(entries, "Uncheck");
        Assert.False(_shell.World.GetSnapshot(box.Id).GetProperty(PropertyKeys.Checked).AsBool());
    }

    [Fact]
    public async Task TextBox_SetText_AsksAndStores()
    {
        var box = _shell.World.Create<TextBoxObject>("Name");
        _dialogs.Prompts.Enqueue("Ada");
        await Run(_menu.For(box.Id), "Set text…");
        Assert.Equal("Ada", _shell.World.GetSnapshot(box.Id).GetProperty(PropertyKeys.Text).AsString());
        await Run(_menu.For(box.Id), "Copy text");
        Assert.Equal("Ada", _clipboard.Text);
        await Run(_menu.For(box.Id), "Clear");
        Assert.Equal("", _shell.World.GetSnapshot(box.Id).GetProperty(PropertyKeys.Text).AsString());
    }

    [Fact]
    public async Task Window_MinimizeMaximizeRestore_WorkInDesignMode()
    {
        var window = _shell.World.Create<WindowObject>("Report");
        await Run(_menu.For(window.Id), "Maximize");
        Assert.Equal(WindowStates.Maximized, _shell.World.GetSnapshot(window.Id).GetProperty(PropertyKeys.WindowState).AsString());
        Assert.Equal(SlotNames.StateChanged, Assert.Single(_events).Slot);
        Assert.DoesNotContain(_menu.For(window.Id), e => e.Header == "Maximize");
        await Run(_menu.For(window.Id), "Minimize");
        await Run(_menu.For(window.Id), "Restore");
        Assert.Equal(WindowStates.Normal, _shell.World.GetSnapshot(window.Id).GetProperty(PropertyKeys.WindowState).AsString());
        await Run(_menu.For(window.Id), "Close");
        Assert.Equal(window.Id, Assert.Single(_closed));
    }

    [Fact]
    public async Task EveryObjectGetsTheObjectPart_AndSelectSelects()
    {
        var label = _shell.World.Create<LabelObject>("Title");
        var entries = _menu.For(label.Id);
        Assert.Equal(["Select", "Rename", "Duplicate", "Delete", "-", "Bring to front", "Send to back", "-", "Properties", "Copy name"], entries.Select(e => e.Header));
        await Run(entries, "Select");
        Assert.Equal(label.Id, _shell.SelectedId);
        await Run(entries, "Copy name");
        Assert.Equal("Title", _clipboard.Text);
        await Run(entries, "Delete");
        Assert.False(_shell.World.Contains(label.Id));
    }

    private static MenuEntry Find(IReadOnlyList<MenuEntry> entries, params string[] path)
    {
        var current = entries;
        MenuEntry? found = null;
        foreach (var header in path)
        {
            found = current.Single(e => e.Header == header);
            current = found.Children ?? [];
        }
        return found!;
    }

    [Fact]
    public async Task EmptyDesktop_OffersPaste_AndAddHereAtThePoint()
    {
        var entries = _menu.ForCanvas((120.4, 60.6));

        Assert.Equal(["Paste", "Add here"], entries.Select(e => e.Header));
        var addHere = entries.Single(e => e.Header == "Add here");
        Assert.Contains(addHere.Children!, c => c.Header == "Controls");

        await Find(entries, "Add here", "Controls", "Button").Run!();

        var button = _shell.World.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == TypeKeys.Button);
        Assert.Equal(120, button.GetProperty(PropertyKeys.X).AsDouble());
        Assert.Equal(61, button.GetProperty(PropertyKeys.Y).AsDouble());
        Assert.Equal(_shell.World.DesktopId, button.ParentId);
    }

    [Fact]
    public async Task APanelsMenu_AddsInsideIt()
    {
        var panel = _shell.World.Create<PanelObject>("Box");

        var entries = _menu.For(panel.Id, (10, 20));
        await Find(entries, "Add here", "Controls", "Label").Run!();

        var label = _shell.World.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == TypeKeys.Label);
        Assert.Equal(panel.Id, label.ParentId);
        Assert.Equal(10, label.GetProperty(PropertyKeys.X).AsDouble());
        Assert.DoesNotContain(_menu.For(_shell.World.Create<ButtonObject>("B").Id, (1, 1)), e => e.Header == "Add here");
    }

    [Fact]
    public async Task Paste_OnEmptyDesktop_PutsTheCopyOnTheDesktop_EvenWithAPanelSelected()
    {
        var label = _shell.World.Create<LabelObject>("Copy me");
        _shell.SelectedId = label.Id;
        await new EditOperations(_shell, () => _clipboard).CopyAsync();
        var panel = _shell.World.Create<PanelObject>("Box");
        _shell.SelectedId = panel.Id;

        await Run(_menu.ForCanvas(null), "Paste");

        var copies = _shell.World.CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == TypeKeys.Label).ToList();
        Assert.Equal(2, copies.Count);
        Assert.All(copies, c => Assert.Equal(_shell.World.DesktopId, c.ParentId));
    }

    [Fact]
    public async Task Dropdown_ChooseAndClear_RaiseChanged()
    {
        var box = _shell.World.Create<DropdownObject>("Env");
        box.Items = ["dev", "prod"];

        await Find(_menu.For(box.Id), "Choose", "prod").Run!();

        Assert.Equal("prod", box.Selected);
        Assert.Equal(SlotNames.Changed, Assert.Single(_events).Slot);
        Assert.False(Find(_menu.For(box.Id), "Choose", "prod").Enabled); // already chosen
        await Run(_menu.For(box.Id), "Clear selection");
        Assert.Equal("", box.Selected);
        Assert.False(_menu.For(box.Id).Single(e => e.Header == "Clear selection").Enabled);
    }

    [Fact]
    public async Task Document_OpenInEditor_MakesAnEditorShowingIt()
    {
        var doc = _shell.World.Create<DocumentObject>("Notes");
        await Run(_menu.For(doc.Id), "Open in editor");
        var editor = _shell.World.GetSnapshot(Assert.Single(_shell.World.CaptureSnapshot().Objects.Values, o => o.TypeKey == TypeKeys.DocumentEditor).Id);
        Assert.Equal(doc.Id, editor.References["document"]);
    }

    [Fact]
    public async Task Clock_RunNowPauseResume()
    {
        var clock = _shell.World.Create<ClockObject>("Tick");
        clock.Running = true;

        await Run(_menu.For(clock.Id), "Run now");
        Assert.Equal(SlotNames.Tick, Assert.Single(_events).Slot);
        await Run(_menu.For(clock.Id), "Pause");
        Assert.False(clock.Running);
        Assert.False(_menu.For(clock.Id).Single(e => e.Header == "Pause").Enabled);
        await Run(_menu.For(clock.Id), "Resume");
        Assert.True(clock.Running);
    }

    [Fact]
    public async Task PropertiesItem_ShowsTheInspectorOnTheObject()
    {
        var button = _shell.World.Create<ButtonObject>("Go");

        await Run(_menu.For(button.Id), "Properties");

        Assert.Equal(1, _propertiesShown);
        Assert.Equal(button.Id, _shell.SelectedId);
    }

    [Fact]
    public void Csv_QuotesWhereNeeded()
    {
        var builder = new Extensibility.Data.DataResultBuilder([new("name", ValueKind.String), new("n", ValueKind.Int)]);
        builder.AddRow(WorldValue.Of("a, \"b\""), WorldValue.Of(1L));
        builder.AddRow(WorldValue.Null, WorldValue.Of(2L));
        var table = builder.Build(DateTimeOffset.UnixEpoch);

        Assert.Equal("name,n\n\"a, \"\"b\"\"\",1\n,2", ObjectMenu.Csv(table).Replace("\r\n", "\n"));
        Assert.Equal("a,b\n1,x y", ObjectMenu.Csv((MapValue)WorldValue.Map(new Dictionary<string, WorldValue> { ["a"] = WorldValue.Of(1L), ["b"] = WorldValue.Of("x y") })));
    }
}
