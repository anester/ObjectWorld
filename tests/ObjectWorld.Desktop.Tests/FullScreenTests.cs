using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 8: full screen (F11) and the stretching desktop.</summary>
public sealed class FullScreenTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), "objectworld-tests", "fullscreen", Guid.NewGuid().ToString("N"), "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_settingsPath)!, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    private MainWindow Open(out ShellViewModel shell, out UserSettingsStore settings)
    {
        shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        settings = new UserSettingsStore(_settingsPath, RibbonViewModel.DefaultFavorites);
        var window = new MainWindow(shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(), TestApp.CreateDocument(shell, scripting), settings: settings)
        {
            Width = 1200,
            Height = 800,
        };
        window.Show();
        Assert.True(window.Document.New());
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void Press(MainWindow window, Key key) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = window });

    [AvaloniaFact]
    public void F11_TogglesFullScreen_AndRestoresTheNormalWindow_WithoutChangingModeOrSelection()
    {
        var window = Open(out var shell, out _);
        var label = shell.World.Create<LabelObject>();
        shell.SelectedId = label.Id;
        window.Position = new PixelPoint(40, 30);

        Press(window, Key.F11);
        Assert.True(window.IsFullScreen);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Assert.Equal(label.Id, shell.SelectedId);
        Assert.Equal(CanvasMode.Design, shell.Mode);
        Assert.False(window.RunMode.IsRunning);
        Assert.All([window.EditorChrome[0], window.EditorChrome[1], window.EditorChrome[^1]], c => Assert.True(c.IsVisible)); // menu, ribbons, status bar stay

        Press(window, Key.F11);
        Assert.False(window.IsFullScreen);
        Assert.Equal(WindowState.Normal, window.WindowState);
        Assert.Equal((1200.0, 800.0), (window.Width, window.Height));
        Assert.Equal(new PixelPoint(40, 30), window.Position);
        Assert.Equal(label.Id, shell.SelectedId);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void LeavingFullScreen_ReturnsToMaximized()
    {
        var window = Open(out _, out _);
        window.WindowState = WindowState.Maximized;
        window.ToggleFullScreen();
        Assert.True(window.IsFullScreen);
        window.ToggleFullScreen();
        Assert.Equal(WindowState.Maximized, window.WindowState);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void ClosingInFullScreen_SavesThePlacementFromBefore_NotTheScreenBounds()
    {
        var window = Open(out _, out var settings);
        window.Position = new PixelPoint(50, 60);
        window.ToggleFullScreen();
        window.Width = 3000; // what a monitor might report while full screen
        window.Height = 2000;
        window.CloseAndFlush();

        var layout = settings.Layout;
        Assert.Equal((1200.0, 800.0), (layout.WindowWidth, layout.WindowHeight));
        Assert.Equal((50, 60), (layout.WindowX, layout.WindowY));
        Assert.False(layout.Maximized);
    }

    [AvaloniaFact]
    public void FullScreen_WorksInRunMode_AndKeepsRunMode()
    {
        var window = Open(out var shell, out _);
        window.RunMode.Enter();
        Press(window, Key.F11);
        Assert.True(window.IsFullScreen);
        Assert.True(window.RunMode.IsRunning);
        Assert.Equal(CanvasMode.Interact, shell.Mode);
        Assert.All(window.EditorChrome, c => Assert.False(c.IsVisible));
        Assert.True(window.RunBar.IsVisible);
        window.ToggleFullScreen();
        Assert.False(window.IsFullScreen);
        Assert.True(window.RunMode.IsRunning);
        window.CloseAndFlush();
    }
}
