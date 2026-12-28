using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Persistence;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 3: run mode shows only the world, in interact mode, and never writes the world file.</summary>
public class RunModeTests
{
    private static Views.MainWindow Open(out ShellViewModel shell)
    {
        shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        Assert.True(window.Document.New());
        return window;
    }

    private static void Press(Views.MainWindow window, Key key) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = window });

    [AvaloniaFact]
    public void RunMode_HidesTheEditor_ForcesInteract_AndRestoresOnReturn()
    {
        var window = Open(out var shell);
        var label = shell.World.Create<LabelObject>();
        shell.SelectedId = label.Id;

        window.RunMode.Enter();
        Assert.True(window.RunMode.IsRunning);
        Assert.All(window.EditorChrome, c => Assert.False(c.IsVisible));
        Assert.True(window.RunBar.IsVisible);
        Assert.True(window.Frame.CanvasOnly);
        Assert.False(window.Frame.InspectorPane.IsVisible || window.Frame.LeftPane.IsVisible || window.Frame.InspectorStrip.IsVisible);
        Assert.Equal(CanvasMode.Interact, shell.Mode);
        Assert.Null(shell.SelectedId);
        shell.Mode = CanvasMode.Design; // nothing switches a running world to design mode
        Assert.Equal(CanvasMode.Interact, shell.Mode);

        Press(window, Key.Escape);
        Assert.False(window.RunMode.IsRunning);
        Assert.All(window.EditorChrome, c => Assert.True(c.IsVisible));
        Assert.False(window.RunBar.IsVisible);
        Assert.Equal(CanvasMode.Design, shell.Mode);
        Assert.Equal(label.Id, shell.SelectedId); // the editor's selection is back
        Assert.True(window.Frame.InspectorPane.IsVisible);

        Press(window, Key.F5);
        Assert.True(window.RunMode.IsRunning);
        Press(window, Key.F5);
        Assert.False(window.RunMode.IsRunning);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void LockedRunMode_IgnoresEscAndF5()
    {
        var window = Open(out _);
        window.RunMode.IsLocked = true;
        window.RunMode.Enter();
        Press(window, Key.Escape);
        Press(window, Key.F5);
        Assert.False(window.RunMode.Exit());
        Assert.True(window.RunMode.IsRunning);
        window.RunMode.IsLocked = false;
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunMode_ShowsTrust_ForAnUntrustedWorld()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(shell, scripting);
        window.Show();
        shell.ReplaceWorld(TestApp.CreateShell().World, trusted: false);
        window.RunMode.Enter();
        Assert.Equal("Untrusted: behaviors are off", window.RunMode.TrustText);
        Assert.True(window.RunMode.CanTrust);
        window.RunMode.Trust();
        Assert.Equal("Trusted", window.RunMode.TrustText);
        Assert.False(window.RunMode.CanTrust);
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunMode_NeverWritesTheWorld_ButTheEditorSavesTheChangesAfterwards()
    {
        var window = Open(out var shell);
        var doc = window.Document;
        var path = doc.Library.PathOf(doc.CurrentId!.Value);
        var label = shell.World.Create<LabelObject>("Status");
        Assert.True(doc.SaveNow());
        var saved = File.ReadAllBytes(path);

        window.RunMode.Enter();
        label.Text = "changed while running"; // a script or the user, in memory only
        Assert.True(doc.SaveNow()); // Ctrl+S, autosave or leaving: nothing is written
        doc.Leave();
        Assert.Equal(saved, File.ReadAllBytes(path));
        Assert.True(doc.IsDirty);

        window.RunMode.Exit();
        Assert.Equal(SaveState.Pending, doc.State); // the editor saves them like any other change
        Assert.True(doc.SaveNow());
        Assert.NotEqual(saved, File.ReadAllBytes(path));
        window.CloseAndFlush();
    }

    /// <summary>A world file outside the library, titled <paramref name="title"/>.</summary>
    private static string WorldFile(string title)
    {
        var world = TestApp.CreateShell().World;
        world.ExecuteOrThrow(new Core.Commands.SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(title)));
        world.Create<LabelObject>("Status");
        var button = world.Create<ButtonObject>("Go");
        world.ExecuteOrThrow(new Core.Commands.BindBehaviorCommand(button.Id, SlotNames.Click, "Print(1);"));
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "run", Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(folder, "dashboard.oworld.json");
        File.WriteAllBytes(path, WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types));
        return path;
    }

    private static void Pump(Views.MainWindow window, ShellViewModel shell, Task task)
    {
        shell.PumpUntil(() => task.IsCompleted);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void RunOption_ImportsAFile_Untrusted_ThenFindsItByTitleOrId()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(shell, scripting);
        window.Show();
        var file = WorldFile("Orders dashboard");

        var run = window.StartRunAsync(file, trust: false, locked: false);
        Pump(window, shell, run);
        Assert.True(run.Result);
        Assert.True(window.RunMode.IsRunning);
        Assert.Equal("Orders dashboard", window.RunMode.Title);
        Assert.False(scripting.IsTrusted); // like any opened file
        var id = window.Document.CurrentId!.Value;

        window.RunMode.Exit();
        Assert.True(window.Document.New());
        run = window.StartRunAsync("orders DASHBOARD", trust: true, locked: true); // by title, with --trust and --locked
        Pump(window, shell, run);
        Assert.Equal(id, window.Document.CurrentId);
        Assert.True(scripting.IsTrusted);
        Assert.True(window.RunMode.IsLocked);
        window.RunMode.IsLocked = false;
        window.RunMode.Exit();

        Assert.True(window.Document.New());
        run = window.StartRunAsync(id.ToString(), trust: false, locked: false); // by ID
        Pump(window, shell, run);
        Assert.Equal(id, window.Document.CurrentId);
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunOption_UnknownWorld_StartsTheEditorWithAnError()
    {
        var window = Open(out var shell);
        var run = window.StartRunAsync("No such world", trust: true, locked: true);
        Pump(window, shell, run);
        Assert.False(run.Result);
        Assert.False(window.RunMode.IsRunning);
        Assert.Contains("No world titled 'No such world'", shell.StatusMessage);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public async Task Reload_DropsChanges_KeepsTrustUnlessTheFileChanged()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(shell, scripting);
        window.Show();
        var run = window.RunWorldFileAsync(WorldFile("Board"));
        Pump(window, shell, run);
        Assert.True(window.RunMode.IsRunning);
        window.RunMode.Trust();

        shell.World.Find<LabelObject>("Status").Text = "in memory only";
        Assert.True(await window.Document.ReloadAsync());
        Assert.Equal("Label", shell.World.Find<LabelObject>("Status").Text);
        Assert.True(scripting.IsTrusted); // same contents: still trusted
        Assert.True(window.RunMode.IsRunning);
        Assert.Equal(CanvasMode.Interact, shell.Mode);

        // Someone changes the file's code: Reload reads the new contents and asks for trust again.
        var path = window.Document.Library.PathOf(window.Document.CurrentId!.Value);
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"Board\"", "\"Board v2\"").Replace("Print(1);", "Print(2);"));
        Assert.True(await window.Document.ReloadAsync());
        Assert.Equal("Board v2", window.RunMode.Title);
        Assert.False(scripting.IsTrusted);
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [Theory]
    [InlineData(RunScales.None, 1600, 1000, 800, 600, 1.0)]
    [InlineData(RunScales.Fit, 1600, 1000, 800, 600, 0.5)] // width limits
    [InlineData(RunScales.Fit, 1000, 1000, 800, 600, 0.6)] // height limits
    [InlineData(RunScales.Fit, 100, 100, 800, 600, 2.0)] // never above 200%
    [InlineData(RunScales.FillWidth, 1600, 1000, 800, 600, 0.5)]
    [InlineData(RunScales.FillWidth, 400, 3000, 800, 600, 2.0)] // width only; scrolls vertically
    [InlineData(RunScales.Fit, 1600, 1000, 0, 0, 1.0)] // not laid out yet
    public void RunScaling_Modes(string mode, double w, double h, double vw, double vh, double expected) =>
        Assert.Equal(expected, RunScaling.Scale(mode, w, h, vw, vh), 6);

    [AvaloniaFact]
    public void RunScale_AppliesOnlyInRunMode_AndFollowsTheSetting()
    {
        var window = Open(out var shell);
        var root = shell.World.Get<WorldObject>(shell.World.RootId);
        root.RunScale = RunScales.Fit;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1.0, window.CanvasScale); // the editor shows 100%

        window.RunMode.Enter();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.InRange(window.CanvasScale, 0.01, 0.999); // 1600x1000 desktop in a smaller window
        root.RunScale = RunScales.None;
        Assert.Equal(1.0, window.CanvasScale);

        window.RunMode.Exit();
        Assert.Equal(1.0, window.CanvasScale);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunMode_RemembersTheWindowSizePerWorld()
    {
        var window = Open(out _);
        var id = window.Document.CurrentId!.Value;
        window.RunMode.Enter();
        window.Width = 900;
        window.Height = 640;
        window.RunMode.Exit();
        Assert.Equal(new Hosting.WindowSize(900, 640), window.Panes.RunWindowSize(id));

        window.Width = 1300; // the editor's own size
        window.RunMode.Enter();
        Assert.Equal((900.0, 640.0), (window.Width, window.Height));
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Errors_ShowAsToasts_OnlyInRunMode_AndStayInMessages()
    {
        var window = Open(out var shell);
        shell.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Error, "test", "editor error");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.Toasts); // the editor has its status bar and Diagnostics

        window.RunMode.Enter();
        Task.Run(() => shell.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, "sql", "Query 'Orders' failed: timeout")).Wait();
        shell.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Info, "test", "just info");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Query 'Orders' failed: timeout"], window.Toasts);
        Assert.Equal(["Query 'Orders' failed: timeout"], window.RunMode.Messages.Select(m => m.Message));

        window.RunMode.Exit();
        Assert.Empty(window.Toasts);
        window.CloseAndFlush();
    }
}
