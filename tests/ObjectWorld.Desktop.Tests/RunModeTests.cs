using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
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
}
