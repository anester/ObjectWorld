using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 1 §7: undo and redo of the user's own edits, and only those.</summary>
public class UndoTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private UndoManager History => _shell.History;

    private string Text(ObjectId id) => _shell.World.GetSnapshot(id).GetProperty(PropertyKeys.Text).AsString();

    [Fact]
    public void PropertyEdits_UndoAndRedo()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("Hello")));
        Assert.Equal("Change text of label", History.UndoDescription);

        Assert.True(History.Undo());
        Assert.Equal("Label", Text(label));
        Assert.Equal("Change text of label", History.RedoDescription);
        Assert.True(History.Redo());
        Assert.Equal("Hello", Text(label));
    }

    [Fact]
    public void Binding_UndoAndRedo()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new SetBindingCommand(label, PropertyKeys.Text, "{Other.text}"));
        Assert.Equal("Bind text of label", History.UndoDescription);

        History.Undo();
        Assert.Empty(_shell.World.GetSnapshot(label).Bindings);
        History.Redo();
        Assert.Equal("{Other.text}", _shell.World.GetSnapshot(label).Bindings[PropertyKeys.Text].Text);
    }

    [Fact]
    public void Create_IsUndone_AndRedoneWithTheSameId()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        var x = _shell.World.GetSnapshot(label).GetProperty(PropertyKeys.X);

        History.Undo();
        Assert.False(_shell.World.Contains(label));
        Assert.Null(_shell.SelectedId);
        History.Redo();
        Assert.True(_shell.World.Contains(label));
        Assert.Equal(x, _shell.World.GetSnapshot(label).GetProperty(PropertyKeys.X));
    }

    [Fact]
    public void Delete_RestoresTheWholeSubtree_WithBehaviorsAndReferences()
    {
        var panel = _shell.World.Create<PanelObject>("Panel");
        var button = _shell.World.Create<ButtonObject>("Go");
        _shell.World.Execute(new ReparentCommand(button.Id, panel.Id));
        var counter = _shell.World.Create<CounterObject>("Count");
        button.SetReference("counter", counter);
        button.SetBehavior(SlotNames.Click, "counter.Value++;");
        var before = _shell.World.CaptureSnapshot();

        _shell.SelectedId = panel.Id;
        _shell.DeleteSelected();
        Assert.Equal("Delete Panel", History.UndoDescription);
        History.Undo();

        var after = _shell.World.CaptureSnapshot();
        Assert.Equal(before.Objects[panel.Id].Children, after.Objects[panel.Id].Children);
        Assert.Equal(before.Objects[button.Id].References, after.Objects[button.Id].References);
        Assert.Equal(before.Objects[button.Id].Behaviors, after.Objects[button.Id].Behaviors);
        Assert.Equal(before.Desktop.Children, after.Desktop.Children);
    }

    [Fact]
    public void RenameReparentReferenceAndBehavior_AreUndoable()
    {
        var panel = _shell.World.Create<PanelObject>("Panel");
        var button = _shell.World.Create<ButtonObject>("B");
        var counter = _shell.World.Create<CounterObject>("C");

        _shell.Run(new RenameCommand(button.Id, "Go"));
        _shell.Run(new ReparentCommand(button.Id, panel.Id));
        _shell.Run(new SetReferenceCommand(button.Id, "counter", counter.Id));
        _shell.Run(new BindBehaviorCommand(button.Id, SlotNames.Click, "counter.Value++;"));
        Assert.Equal(4, History.Count);

        History.Undo();
        Assert.Empty(_shell.World.GetSnapshot(button.Id).Behaviors);
        History.Undo();
        Assert.Empty(_shell.World.GetSnapshot(button.Id).References);
        History.Undo();
        Assert.Equal(_shell.World.DesktopId, _shell.World.GetSnapshot(button.Id).ParentId);
        History.Undo();
        Assert.Equal("B", _shell.World.GetSnapshot(button.Id).Name);
        Assert.False(History.CanUndo);
    }

    [Fact]
    public void OnlyUserEdits_AreRecorded()
    {
        var label = _shell.World.Create<LabelObject>("L"); // a script or the world API: not recorded
        label.Text = "from a script";
        _shell.RunUnrecorded(new SetPropertyCommand(label.Id, PropertyKeys.Text, WorldValue.Of("from an extension panel")));
        Assert.False(History.CanUndo);

        // Renderers: design-mode edits are user edits, interact-mode input is not.
        IRenderContext context = _shell;
        _shell.Mode = CanvasMode.Interact;
        context.Run(new SetPropertyCommand(label.Id, PropertyKeys.Text, WorldValue.Of("typed while using the world")));
        Assert.False(History.CanUndo);
        _shell.Mode = CanvasMode.Design;
        context.Run(new SetPropertiesCommand(label.Id, new Dictionary<string, WorldValue> { [PropertyKeys.X] = WorldValue.Of(5.0), [PropertyKeys.Y] = WorldValue.Of(6.0) }));
        Assert.Equal("Move L", History.UndoDescription);
    }

    [Fact]
    public void ACommandThatChangesNothing_AddsNoStep()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.Run(new SetPropertyCommand(label.Id, PropertyKeys.Text, WorldValue.Of("Label"))); // same as before
        Assert.False(History.CanUndo);
        Assert.False(_shell.Run(new SetPropertyCommand(label.Id, "nope", WorldValue.Of(1L))).Succeeded);
        Assert.False(History.CanUndo);
    }

    [Fact]
    public void UndoReplacesALaterScriptChange_AndSaysSo()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.Run(new SetPropertyCommand(label.Id, PropertyKeys.Text, WorldValue.Of("mine")));
        label.Text = "a clock behavior's";

        History.Undo();
        Assert.Equal("Label", Text(label.Id));
        Assert.Contains(_shell.World.Diagnostics.Entries, e => e.Category == "undo" && e.Message.Contains("replaced a later change"));
    }

    [Fact]
    public void UndoLeavesOtherPropertiesAlone()
    {
        var label = _shell.World.Create<LabelObject>("L");
        var startX = _shell.World.GetSnapshot(label.Id).GetProperty(PropertyKeys.X);
        _shell.Run(new SetPropertiesCommand(label.Id, new Dictionary<string, WorldValue> { [PropertyKeys.X] = WorldValue.Of(100.0), [PropertyKeys.Y] = WorldValue.Of(50.0) }));
        label.Text = "updated by a behavior";

        History.Undo();
        Assert.Equal(startX, _shell.World.GetSnapshot(label.Id).GetProperty(PropertyKeys.X)); // the move is undone
        Assert.Equal("updated by a behavior", Text(label.Id)); // the script's change is kept
    }

    [Fact]
    public void AFailedUndo_IsReported_AndDropsTheStep()
    {
        var label = _shell.World.Create<LabelObject>("L");
        _shell.Run(new SetPropertyCommand(label.Id, PropertyKeys.Text, WorldValue.Of("mine")));
        _shell.World.Delete(label.Id); // a script deleted it since

        Assert.True(History.Undo());
        Assert.False(History.CanUndo);
        Assert.False(History.CanRedo);
        Assert.Contains(_shell.World.Diagnostics.Entries, e => e.Severity == DiagnosticSeverity.Warning && e.Category == "undo");
    }

    [Fact]
    public void NewEdits_ClearRedo_AndANewWorldClearsEverything()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("one")));
        History.Undo();
        Assert.True(History.CanRedo);
        _shell.Run(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("two")));
        Assert.False(History.CanRedo);

        _shell.NewWorld();
        Assert.False(History.CanUndo);
    }

    [Fact]
    public void RepeatedMoves_MergeIntoOneStep_WithinTheWindow()
    {
        var time = new FakeTimeProvider();
        var world = Core.Runtime.WorldRuntime.CreateNew(new Core.Threading.ManualDispatcher());
        var history = new UndoManager(() => world, time);
        var label = world.Execute(new CreateObjectCommand(TypeKeys.Label)).ObjectId!.Value;
        var startX = world.GetSnapshot(label).GetProperty(PropertyKeys.X);
        CommandResult Move(double x) => history.Execute(
            new SetPropertiesCommand(label, new Dictionary<string, WorldValue> { [PropertyKeys.X] = WorldValue.Of(x), [PropertyKeys.Y] = WorldValue.Of(0.0) }),
            command => world.Execute(command));

        for (var x = 10; x <= 50; x += 10)
        {
            Move(x);
            time.Advance(TimeSpan.FromMilliseconds(30)); // a drag
        }
        Assert.Equal(1, history.Count);
        time.Advance(TimeSpan.FromSeconds(5));
        Move(200); // a separate drag later
        Assert.Equal(2, history.Count);

        history.Undo();
        Assert.Equal(50.0, world.GetSnapshot(label).GetProperty(PropertyKeys.X).AsDouble());
        history.Undo();
        Assert.Equal(startX, world.GetSnapshot(label).GetProperty(PropertyKeys.X)); // the whole first drag at once
    }

    [Fact]
    public void Groups_UndoAsOneStep()
    {
        using (History.BeginGroup("Paste 2 objects"))
        {
            _shell.Run(new CreateObjectCommand(TypeKeys.Label, "A"));
            _shell.Run(new CreateObjectCommand(TypeKeys.Label, "B"));
        }
        Assert.Equal(1, History.Count);
        Assert.Equal("Paste 2 objects", History.UndoDescription);

        History.Undo();
        Assert.Empty(_shell.World.CaptureSnapshot().Desktop.Children);
        History.Redo();
        Assert.Equal(2, _shell.World.CaptureSnapshot().Desktop.Children.Length);
    }

    [AvaloniaFact]
    public void CtrlZ_UndoesWorldEdits_ButNotInsideTextBoxes()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("Hello")));

        // From inside a text box (the explorer's search): the text box's own undo, not the world's.
        var textBox = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).OfType<Avalonia.Controls.TextBox>().First();
        textBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control });
        Assert.Equal("Hello", Text(label));

        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Z, KeyModifiers = KeyModifiers.Control, Source = window });
        Assert.Equal("Label", Text(label));
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Y, KeyModifiers = KeyModifiers.Control, Source = window });
        Assert.Equal("Hello", Text(label));
        window.CloseAndFlush();
    }
}

/// <summary>Undo and redo of changes to the world's files (Spec 41 §2).</summary>
public class FileUndoTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    private static ContentRef Text(string text) => ContentRef.Of(System.Text.Encoding.UTF8.GetBytes(text));

    private string Tree() => string.Join("; ", _shell.World.Files.Entries.Values
        .Select(e => $"{_shell.World.Files.PathOf(e.Id)} {e.Id} {e.Content?.Hash[..6]} {e.ReadOnly} {e.DeletedAt} {e.Modified}").Order(StringComparer.Ordinal));

    [Fact]
    public void Every_file_command_can_be_undone_and_redone()
    {
        FileId Run(FileCommand command)
        {
            var result = _shell.Run(command);
            Assert.True(result.Succeeded, result.Error);
            return result.FileId ?? default;
        }
        var states = new List<string> { Tree() };
        void Step(FileCommand command) { Run(command); states.Add(Tree()); }

        var (folder, file, copy) = (FileId.New(), FileId.New(), FileId.New());
        Step(new CreateFolderCommand(null, "Notes", T0, folder));
        Step(new CreateFileCommand(folder, "a.md", Text("one"), null, T0, file));
        Step(new WriteFileCommand(file, Text("two"), T0.AddHours(1)));
        Step(new RenameFileCommand(file, "b.md", null, T0));
        Step(new CopyFileCommand(folder, null, "Copy", T0, copy));
        Step(new MoveFileCommand(copy, folder, T0));
        Step(new SetFileReadOnlyCommand(file, true, T0));
        Step(new DeleteFileCommand(folder, T0));
        Step(new RestoreFileCommand(folder, T0));
        Step(new DeleteFileCommand(file, T0));
        Step(new PurgeFilesCommand([folder], T0));

        Assert.Equal("Delete Notes for good", _shell.History.UndoDescription);
        Assert.Contains(Text("one"), _shell.History.NamedContents());
        for (var i = states.Count - 2; i >= 0; i--)
        {
            Assert.True(_shell.History.Undo());
            Assert.Equal(states[i], Tree());
        }
        Assert.Contains(Text("two"), _shell.History.NamedContents());
        for (var i = 1; i < states.Count; i++)
        {
            Assert.True(_shell.History.Redo());
            Assert.Equal(states[i], Tree());
        }
    }
}
