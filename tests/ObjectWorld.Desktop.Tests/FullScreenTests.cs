using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using Microsoft.Extensions.Time.Testing;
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
        Assert.True(window.RunBarAutoHides); // only the desktop, with the run bar hidden until wanted
        window.ToggleFullScreen();
        Assert.False(window.IsFullScreen);
        Assert.True(window.RunMode.IsRunning);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunMode_Esc_LeavesFullScreenFirst_ThenRunMode()
    {
        var window = Open(out _, out _);
        window.RunMode.Enter();
        window.ToggleFullScreen();
        Press(window, Key.Escape);
        Assert.False(window.IsFullScreen);
        Assert.True(window.RunMode.IsRunning);
        Press(window, Key.Escape);
        Assert.False(window.RunMode.IsRunning);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void LockedRunMode_IgnoresEscAndF11()
    {
        var window = Open(out _, out _);
        window.RunMode.IsLocked = true;
        window.RunMode.Enter();
        Press(window, Key.F11);
        Assert.False(window.IsFullScreen);
        window.SetFullScreen(true); // as --fullscreen does
        Press(window, Key.Escape);
        Press(window, Key.F11);
        Assert.True(window.IsFullScreen);
        Assert.True(window.RunMode.IsRunning);
        window.RunMode.IsLocked = false;
        window.SetFullScreen(false);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void FullScreenRunMode_TheRunBarFloatsAndHides_AndIsDockedAgainAfter()
    {
        var window = Open(out _, out _);
        window.RunMode.Enter();
        Assert.True(window.RunBar.IsVisible);
        Assert.False(window.RunBarAutoHides);

        window.ToggleFullScreen();
        Assert.True(window.RunBarAutoHides);
        Assert.False(window.RunBar.IsVisible);
        window.OpenRunMenu(); // Alt
        Assert.True(window.RunBar.IsVisible);

        window.ToggleFullScreen();
        Assert.False(window.RunBarAutoHides);
        Assert.True(window.RunBar.IsVisible);
        window.RunMode.Exit();
        Assert.False(window.RunBar.IsVisible);
        window.CloseAndFlush();
    }

    [Fact]
    public void RunBarAutoHide_ShowsAfterRestingAtTheTop_AndHidesASecondAfterLeaving()
    {
        var time = new FakeTimeProvider();
        using var bar = new RunBarAutoHide(time);
        Assert.True(bar.IsShown); // off: always shown
        bar.Enabled = true;
        Assert.False(bar.IsShown);

        bar.PointerMoved(atTopEdge: true, overBar: false);
        time.Advance(TimeSpan.FromMilliseconds(299));
        Assert.False(bar.IsShown);
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(bar.IsShown);

        bar.PointerMoved(atTopEdge: false, overBar: true); // on the bar: stays
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(bar.IsShown);

        bar.PointerMoved(atTopEdge: false, overBar: false);
        time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.True(bar.IsShown);
        bar.PointerMoved(atTopEdge: false, overBar: false); // moving below doesn't restart the delay
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(bar.IsShown);
    }

    [Fact]
    public void RunBarAutoHide_PassingTheTopEdge_DoesNotShowIt_AndTheMenuKeepsItOpen()
    {
        var time = new FakeTimeProvider();
        using var bar = new RunBarAutoHide(time) { Enabled = true };
        bar.PointerMoved(atTopEdge: true, overBar: false);
        time.Advance(TimeSpan.FromMilliseconds(200));
        bar.PointerMoved(atTopEdge: false, overBar: false);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(bar.IsShown);

        bar.SetMenuOpen(true);
        Assert.True(bar.IsShown);
        bar.PointerMoved(atTopEdge: false, overBar: false);
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.True(bar.IsShown);
        bar.SetMenuOpen(false);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(bar.IsShown);

        bar.Enabled = false;
        Assert.True(bar.IsShown);
    }
}
