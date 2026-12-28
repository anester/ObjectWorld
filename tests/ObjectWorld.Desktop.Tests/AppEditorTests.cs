using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 12.2: the app editor.</summary>
public class AppEditorTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    private ObjectId CreateApp(string name = "Notes app") => _shell.CreateFromPalette(TypeKeys.App).ObjectId is { } id
        && _shell.Run(new RenameCommand(id, name)).Succeeded ? id : throw new InvalidOperationException();

    private IReadOnlyList<string?> AppNames(ObjectId app) =>
        [.. _shell.DocumentWorld.GetSnapshot(app).App!.World.Objects.Values.Select(o => o.Name)];

    [Fact]
    public void EditingAnApp_ShowsItsOwnWorld_AndWritesChangesBack()
    {
        var hostLabel = _shell.World.Create<LabelObject>("Host label");
        var app = CreateApp();
        var host = _shell.World;

        Assert.True(_shell.EditApp(app));
        Assert.True(_shell.IsEditingApp);
        Assert.NotSame(host, _shell.World);
        Assert.Same(host, _shell.DocumentWorld);
        Assert.False(_shell.World.Contains(hostLabel.Id));
        Assert.Null(_shell.SelectedId);

        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        _shell.Run(new RenameCommand(button, "Add note"));
        _shell.FlushAppEdits();
        Assert.Contains("Add note", AppNames(app));
        Assert.False(host.Contains(button));

        var inner = _shell.World;
        _shell.CloseAppEditor();
        Assert.Same(host, _shell.World);
        Assert.True(inner.IsClosed);
        Assert.False(host.IsClosed);
        Assert.Equal(app, _shell.SelectedId);

        Assert.True(_shell.EditApp(app));
        Assert.True(_shell.World.Contains(button));
        _shell.CloseAppEditor();
    }

    [Fact]
    public void EachDocumentHasItsOwnUndoHistory()
    {
        var app = CreateApp();
        var hostSteps = _shell.History.Count;

        _shell.EditApp(app);
        Assert.False(_shell.History.CanUndo);
        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        _shell.CloseAppEditor();
        Assert.Equal(hostSteps, _shell.History.Count);

        _shell.EditApp(app);
        Assert.True(_shell.History.Undo()); // kept while the host world is open
        Assert.False(_shell.World.Contains(button));
        Assert.True(_shell.History.Redo());
        Assert.True(_shell.World.Contains(button));
        _shell.CloseAppEditor();
    }

    [Fact]
    public void UndoingAndRedoingTheAppsCreation_KeepsItsContents()
    {
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        _shell.EditApp(app);
        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        _shell.CloseAppEditor();

        Assert.True(_shell.History.Undo());
        Assert.False(_shell.World.Contains(app));
        Assert.True(_shell.History.Redo());
        Assert.True(_shell.World.GetSnapshot(app).App!.World.Objects.ContainsKey(button));
    }

    [Fact]
    public void AppsCannotBeMadeOrPastedInsideAnApp()
    {
        var app = CreateApp();
        _shell.EditApp(app);
        Assert.DoesNotContain(_shell.PaletteTypes, t => t.Key == TypeKeys.App);
        Assert.False(_shell.CreateFromPalette(TypeKeys.App).Succeeded);
        Assert.False(_shell.EditApp(app));
        _shell.CloseAppEditor();
        Assert.Contains(_shell.PaletteTypes, t => t.Key == TypeKeys.App);
    }

    [Fact]
    public void OpeningAnotherWorld_ClosesTheEditor()
    {
        var app = CreateApp();
        _shell.EditApp(app);
        _shell.NewWorld();
        Assert.False(_shell.IsEditingApp);
        Assert.Same(_shell.World, _shell.DocumentWorld);
        Assert.False(_shell.History.CanUndo);
    }

    [AvaloniaFact]
    public void TheWindow_ShowsABreadcrumbAndFrame_SavesTheApp_AndKeepsTheWorkspacesApart()
    {
        var scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(_shell, scripting);
        window.Show();
        window.Document.New();
        var app = CreateApp();
        _shell.Run(new SetPropertyCommand(app, PropertyKeys.Title, WorldValue.Of("Notes")));
        scripting.WorkspaceText = "// world";
        window.Document.SaveNow();
        Assert.False(window.AppEditor.Breadcrumb.IsVisible);

        _shell.EditApp(app);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.AppEditor.Breadcrumb.IsVisible);
        Assert.EndsWith("› Notes", window.AppEditor.Path);
        Assert.Equal(new Avalonia.Size(640, 480), window.ViewHost.Viewport);
        Assert.Equal(640, window.ViewHost.DesktopCanvas.Width);
        Assert.Equal("", scripting.WorkspaceText);
        scripting.WorkspaceText = "// app";
        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        Assert.True(window.ViewHost.Views.ContainsKey(button));
        _shell.Dispatcher().RunPending(); // the posted write-back to the App object
        Assert.True(window.Document.IsDirty);

        Assert.True(window.Document.SaveNow());
        Assert.False(window.Document.IsDirty);
        var saved = window.Document.Library.Open(window.Document.CurrentId!.Value).Snapshot.Objects[app].App!;
        Assert.Equal("// app", saved.WorkspaceText);
        Assert.True(saved.World.Objects.ContainsKey(button));

        _shell.CloseAppEditor();
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.AppEditor.Breadcrumb.IsVisible);
        Assert.Equal("// world", scripting.WorkspaceText);
        Assert.False(window.ViewHost.Views.ContainsKey(button));
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void DraggingTheGrip_ResizesTheAppsWindow()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        window.Document.New();
        var app = CreateApp();
        Assert.False(window.AppEditor.ResizeGrip.IsVisible);
        _shell.EditApp(app);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.AppEditor.ResizeGrip.IsVisible);

        void Drag(double x, double y)
        {
            var grip = window.AppEditor.ResizeGrip;
            grip.RaiseEvent(new Avalonia.Input.VectorEventArgs { RoutedEvent = Avalonia.Controls.Primitives.Thumb.DragStartedEvent });
            grip.RaiseEvent(new Avalonia.Input.VectorEventArgs { RoutedEvent = Avalonia.Controls.Primitives.Thumb.DragDeltaEvent, Vector = new Avalonia.Vector(x, y) });
            Dispatcher.UIThread.RunJobs();
        }

        Drag(360, 240);
        Assert.Equal((1000d, 720d), _shell.AppWindowSize);
        Assert.Equal(1000, window.ViewHost.DesktopCanvas.Width);
        Assert.Equal(720, window.ViewHost.DesktopCanvas.Height);

        Drag(-5000, -5000);
        Assert.Equal((ShellViewModel.MinAppWindowWidth, ShellViewModel.MinAppWindowHeight), _shell.AppWindowSize);

        Drag(600, 450);
        _shell.CloseAppEditor();
        Assert.Equal(800, _shell.World.GetSnapshot(app).GetProperty(PropertyKeys.WindowWidth).AsDouble());
        Assert.Equal(600, _shell.World.GetSnapshot(app).App!.World.Objects[_shell.World.GetSnapshot(app).App!.World.DesktopId].GetProperty(PropertyKeys.Height).AsDouble());
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task F5InTheEditor_RunsTheApp_AndDiscardsWhatTheRunChanged()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        window.Document.New();
        var app = CreateApp();
        _shell.EditApp(app);
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("designed")));
        string Saved() => _shell.DocumentWorld.GetSnapshot(app).App!.World.Objects[label].GetProperty(PropertyKeys.Text).AsString();
        string Shown() => _shell.World.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString();

        window.RunMode.Enter();
        Assert.True(window.RunMode.IsRunning);
        Assert.True(_shell.IsEditingApp);
        Assert.False(window.AppEditor.Breadcrumb.IsVisible);
        Assert.Equal("designed", Saved());
        _shell.World.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("while running")));
        _shell.Dispatcher().RunPending();
        Assert.Equal("designed", Saved());

        await window.ReloadAsync();
        Assert.Equal("designed", Shown());
        Assert.True(window.RunMode.IsRunning);
        _shell.World.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("again")));

        Assert.True(window.RunMode.Exit());
        Assert.True(_shell.IsEditingApp);
        Assert.True(window.AppEditor.Breadcrumb.IsVisible);
        Assert.Equal("designed", Shown());
        Assert.Equal("designed", Saved());
        Assert.True(_shell.History.CanUndo); // the editing history survives the run
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task BehaviorsEditedInTheApp_RunInItsOwnSession()
    {
        var scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(_shell, scripting);
        window.Show();
        window.Document.New();
        var app = CreateApp();
        var hostSession = scripting.Session;
        _shell.EditApp(app);
        Assert.NotSame(hostSession, scripting.Session);
        Assert.True(scripting.IsTrusted);
        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;

        var apply = scripting.ApplyBehaviorAsync(button, SlotNames.Click, "((ButtonObject)Self).Text = \"clicked\";");
        // Compiling continues on Avalonia's dispatcher, then the bind goes to the world's.
        Assert.True(_shell.Dispatcher().RunUntil(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return apply.IsCompleted;
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(await apply);

        _shell.CloseAppEditor();
        Assert.Same(hostSession, scripting.Session);
        var behaviors = _shell.World.GetSnapshot(app).App!.World.Objects[button].Behaviors;
        Assert.Contains("clicked", behaviors[SlotNames.Click].Source);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ClosingTheWindowInTheEditor_SavesTheApp()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        window.Document.New();
        var id = window.Document.CurrentId!.Value;
        var app = CreateApp();
        _shell.EditApp(app);
        var button = _shell.CreateFromPalette(TypeKeys.Button).ObjectId!.Value;
        var library = window.Document.Library;
        window.CloseAndFlush();

        Assert.True(library.Open(id).Snapshot.Objects[app].App!.World.Objects.ContainsKey(button));
    }
}
