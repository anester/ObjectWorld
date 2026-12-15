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

    public ObjectMenuTests()
    {
        _shell.ObjectEventRaised += (_, e) => _events.Add(e);
        _menu = new ObjectMenu(_shell, new EditOperations(_shell, () => _clipboard), _dialogs, () => _clipboard,
            id => { _closed.Add(id); return Task.FromResult(true); });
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
        Assert.Equal(["Select", "Rename", "Duplicate", "Delete", "-", "Bring to front", "Send to back", "-", "Copy name"], entries.Select(e => e.Header));
        await Run(entries, "Select");
        Assert.Equal(label.Id, _shell.SelectedId);
        await Run(entries, "Copy name");
        Assert.Equal("Title", _clipboard.Text);
        await Run(entries, "Delete");
        Assert.False(_shell.World.Contains(label.Id));
    }
}
