using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 1 §7.3: copy, cut, paste, duplicate, nudge and snap.</summary>
public class ClipboardTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly MemoryClipboard _clipboard = new();
    private readonly EditOperations _edits;

    public ClipboardTests() => _edits = new EditOperations(_shell, () => _clipboard);

    private ObjectSnapshot Get(ObjectId id) => _shell.World.GetSnapshot(id);
    private double X(ObjectId id) => Get(id).GetProperty(PropertyKeys.X).AsDouble();

    /// <summary>A panel holding two buttons that reference each other and a counter outside the panel.</summary>
    private (PanelObject Panel, ButtonObject First, ButtonObject Second, CounterObject Counter) Scene()
    {
        var panel = _shell.World.Create<PanelObject>("Form");
        var first = _shell.World.Create<ButtonObject>("Save");
        var second = _shell.World.Create<ButtonObject>("Cancel");
        _shell.World.Execute(new ReparentCommand(first.Id, panel.Id));
        _shell.World.Execute(new ReparentCommand(second.Id, panel.Id));
        var counter = _shell.World.Create<CounterObject>("Clicks");
        first.SetReference("peer", second);
        first.SetReference("counter", counter);
        first.SetBehavior(SlotNames.Click, "counter.Value++;");
        return (panel, first, second, counter);
    }

    [Fact]
    public async Task CopyPaste_MakesNewObjects_RemapsInnerReferences_KeepsOuterOnes()
    {
        var (panel, first, second, counter) = Scene();
        _shell.SelectedId = panel.Id;
        Assert.True(await _edits.CopyAsync());
        Assert.StartsWith("{\"format\":\"objectworld-fragment\"", _clipboard.Text);

        Assert.True(await _edits.PasteAsync());
        var copy = _shell.SelectedId!.Value;
        Assert.NotEqual(panel.Id, copy);
        Assert.Equal(X(panel.Id) + EditOperations.PasteOffset, X(copy));
        var children = Get(copy).Children;
        Assert.Equal(2, children.Length);
        Assert.DoesNotContain(children, c => c == first.Id || c == second.Id);
        var copiedFirst = Get(children[0]);
        Assert.Equal("Save", copiedFirst.Name);
        Assert.Equal(children[1], copiedFirst.References["peer"]); // follows the copy
        Assert.Equal(counter.Id, copiedFirst.References["counter"]); // still the same counter
        Assert.True(copiedFirst.Behaviors[SlotNames.Click].Enabled); // same world: code stays enabled
    }

    [Fact]
    public async Task RepeatedPastes_Cascade_AndGoIntoTheSelectedPanel()
    {
        var label = _shell.World.Create<LabelObject>("Hint");
        var panel = _shell.World.Create<PanelObject>("Box");
        _shell.SelectedId = label.Id;
        await _edits.CopyAsync();

        await _edits.PasteAsync();
        var one = _shell.SelectedId!.Value;
        _shell.SelectedId = label.Id;
        await _edits.PasteAsync();
        var two = _shell.SelectedId!.Value;
        Assert.Equal(X(label.Id) + 2 * EditOperations.PasteOffset, X(two));
        Assert.Equal(_shell.World.DesktopId, Get(one).ParentId);

        _shell.SelectedId = panel.Id;
        await _edits.PasteAsync();
        Assert.Equal(panel.Id, Get(_shell.SelectedId!.Value).ParentId);
    }

    [Fact]
    public async Task PastingIntoAnotherWorld_DisablesBehaviors_AndDropsMissingReferences()
    {
        var (panel, _, _, _) = Scene();
        _shell.SelectedId = panel.Id;
        await _edits.CopyAsync();

        var other = TestApp.CreateShell();
        var otherEdits = new EditOperations(other, () => _clipboard);
        Assert.True(await otherEdits.PasteAsync());

        var copy = other.World.GetSnapshot(other.SelectedId!.Value);
        var button = other.World.GetSnapshot(copy.Children[0]);
        Assert.False(button.Behaviors[SlotNames.Click].Enabled); // pasted code never runs without a look
        Assert.False(button.References.ContainsKey("counter")); // that counter isn't in this world
        Assert.True(button.References.ContainsKey("peer"));
        Assert.Contains("disabled", other.StatusMessage);
    }

    [Fact]
    public async Task PastingAnApp_CopiesItsDocument_AndDisablesItsBehaviorsInAnotherWorld()
    {
        var app = _shell.World.Create<AppObject>("Notes app");
        var document = _shell.World.GetSnapshot(app.Id).App!;
        var inner = WorldRuntime.Restore(document.World, new Core.Threading.ManualDispatcher(), _shell.World.Types);
        var button = inner.Create<ButtonObject>("Go");
        button.SetBehavior(SlotNames.Click, "Print(1);");
        _shell.World.ExecuteOrThrow(new SetAppDocumentCommand(app.Id, document with { World = inner.CaptureSnapshot() }));
        _shell.SelectedId = app.Id;
        await _edits.CopyAsync();
        bool Enabled(ShellViewModel shell) => shell.World.GetSnapshot(shell.SelectedId!.Value)
            .App!.World.Objects[button.Id].Behaviors[SlotNames.Click].Enabled;

        Assert.True(await _edits.PasteAsync());
        Assert.NotEqual(app.Id, _shell.SelectedId);
        Assert.True(Enabled(_shell));

        var other = TestApp.CreateShell();
        Assert.True(await new EditOperations(other, () => _clipboard).PasteAsync());
        Assert.False(Enabled(other));
        Assert.Contains("disabled", other.StatusMessage);
    }

    [Fact]
    public async Task PasteDuplicateAndCut_AreOneUndoStepEach()
    {
        var label = _shell.World.Create<LabelObject>("Hint");
        _shell.SelectedId = label.Id;
        await _edits.CopyAsync();
        await _edits.PasteAsync();
        Assert.Equal("Paste Hint", _shell.History.UndoDescription);
        var pasted = _shell.SelectedId!.Value;
        _shell.History.Undo();
        Assert.False(_shell.World.Contains(pasted));

        _shell.SelectedId = label.Id;
        var duplicate = _edits.Duplicate()!.Value;
        Assert.Equal("Duplicate Hint", _shell.History.UndoDescription);
        Assert.Equal(X(label.Id) + EditOperations.PasteOffset, X(duplicate));
        _shell.History.Undo();
        Assert.False(_shell.World.Contains(duplicate));

        _shell.SelectedId = label.Id;
        Assert.True(await _edits.CutAsync());
        Assert.False(_shell.World.Contains(label.Id));
        Assert.Equal("Cut Hint", _shell.History.UndoDescription);
        _shell.History.Undo();
        Assert.True(_shell.World.Contains(label.Id)); // same object, same ID
        Assert.True(await _edits.PasteAsync()); // and the cut copy is still on the clipboard
    }

    [Fact]
    public async Task CuttingSomethingReferenced_CopiesButDoesNotDelete()
    {
        var (_, first, _, counter) = Scene();
        _shell.SelectedId = counter.Id;
        Assert.False(await _edits.CutAsync());
        Assert.True(_shell.World.Contains(counter.Id));
        Assert.NotNull(_clipboard.Text);
        Assert.Contains("references it", _shell.StatusMessage);
        Assert.True(_shell.World.Contains(first.Id));
    }

    [Fact]
    public async Task OtherClipboardText_IsNotPasted()
    {
        _clipboard.Text = "just some text";
        Assert.False(await _edits.PasteAsync());
        Assert.Contains("no ObjectWorld objects", _shell.StatusMessage);
        Assert.False(_shell.History.CanUndo);
    }

    [Fact]
    public void Nudge_MovesVisualObjects_AndMergesIntoOneStep()
    {
        var label = _shell.World.Create<LabelObject>("L");
        var start = X(label.Id);
        _shell.SelectedId = label.Id;

        Assert.True(_edits.Nudge(1, 0));
        Assert.True(_edits.Nudge(10, 0));
        Assert.Equal(start + 11, X(label.Id));
        Assert.Equal(1, _shell.History.Count); // quick nudges are one step, like a drag

        _shell.SelectedId = _shell.World.Create<CounterObject>("C").Id;
        Assert.False(_edits.Nudge(1, 0)); // nonvisual objects have no position
    }

    [Fact]
    public void SnapToGrid_RoundsCanvasMovesAndResizes()
    {
        var label = _shell.World.Create<LabelObject>("L");
        IRenderContext canvas = _shell;
        WorldCommand Geometry(double x, double width) => new SetPropertiesCommand(label.Id, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.X] = WorldValue.Of(x),
            [PropertyKeys.Width] = WorldValue.Of(width),
        });

        canvas.Run(Geometry(13.4, 3));
        Assert.Equal(13.4, X(label.Id)); // off by default

        _shell.SnapToGrid = true;
        canvas.Run(Geometry(13.4, 3));
        Assert.Equal(16, X(label.Id));
        Assert.Equal(ShellViewModel.GridSize, Get(label.Id).GetProperty(PropertyKeys.Width).AsDouble()); // never below one cell

        _shell.Run(new SetPropertyCommand(label.Id, PropertyKeys.X, WorldValue.Of(13.4)));
        Assert.Equal(13.4, X(label.Id)); // typed values in the inspector are taken as they are
    }

    [AvaloniaFact]
    public void Shortcuts_DuplicateAndNudge_FromTheCanvas()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        var start = X(label);

        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift });
        Assert.Equal(start + 10, X(label));

        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.D, KeyModifiers = KeyModifiers.Control });
        Assert.NotEqual(label, _shell.SelectedId);
        Assert.Equal(TypeKeys.Label, _shell.SelectedSnapshot!.TypeKey);
        window.CloseAndFlush();
    }
}
