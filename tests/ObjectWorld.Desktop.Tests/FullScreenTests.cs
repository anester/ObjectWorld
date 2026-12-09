using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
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

    private readonly FakeTimeProvider _time = new();

    private MainWindow Open(out ShellViewModel shell, out UserSettingsStore settings)
    {
        shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        settings = new UserSettingsStore(_settingsPath, RibbonViewModel.DefaultFavorites);
        var window = new MainWindow(shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(), TestApp.CreateDocument(shell, scripting), settings: settings, time: _time)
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
        Assert.False(window.RunBarShown);
        Assert.False(window.RunBar.IsHitTestVisible);
        window.OpenRunMenu(); // Alt
        Assert.True(window.RunBarShown);
        Assert.True(window.RunBar.IsHitTestVisible);

        window.ToggleFullScreen();
        Assert.False(window.RunBarAutoHides);
        Assert.True(window.RunBarShown);
        window.RunMode.Exit();
        Assert.False(window.RunBar.IsVisible);
        Assert.False(window.RunBarShown);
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

    private static Canvas Desktop(MainWindow window) => window.ViewHost.DesktopCanvas;

    private static void Stretch(ShellViewModel shell, MainWindow window)
    {
        shell.World.Root.SetProperty(PropertyKeys.DesktopSize, DesktopSizes.Stretch);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [AvaloniaFact]
    public void Stretch_TheDesktopTakesTheViewportSize_WithoutChangingTheWorld()
    {
        var window = Open(out var shell, out _);
        Assert.Equal(1600, Desktop(window).Width); // fixed: the designed size
        Assert.Null(shell.World.DesktopActualSize);
        Assert.Equal(1600, shell.World.Desktop.ActualWidth);

        shell.World.Desktop.MinWidth = 100;
        shell.World.Desktop.MinHeight = 100;
        Stretch(shell, window);
        window.Document.SaveNow();
        var saved = shell.World.PersistentRevision;
        var viewport = window.ViewHost.Viewport;
        Assert.True(viewport.Width > 100 && viewport.Height > 100);
        Assert.Equal(Math.Floor(viewport.Width), Desktop(window).Width);
        Assert.Equal(Math.Floor(viewport.Height), Desktop(window).Height);
        Assert.Equal(Desktop(window).Width, shell.World.Desktop.ActualWidth);
        Assert.Equal(Desktop(window).Height, shell.World.Desktop.ActualHeight);

        window.Width = 1000; // resizing the window resizes the desktop, never the world
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(Math.Floor(window.ViewHost.Viewport.Width), Desktop(window).Width);
        Assert.True(Desktop(window).Width < viewport.Width);
        Assert.Equal(1600, shell.World.Desktop.Width);
        Assert.Equal(saved, shell.World.PersistentRevision);
        Assert.False(window.Document.IsDirty);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Stretch_NeverGoesBelowTheMinimumSize()
    {
        var window = Open(out var shell, out _);
        shell.World.Desktop.MinWidth = 4000;
        shell.World.Desktop.MinHeight = 3000;
        Stretch(shell, window);
        Assert.Equal((4000.0, 3000.0), (Desktop(window).Width, Desktop(window).Height));
        Assert.Equal(4000, shell.World.Desktop.ActualWidth);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Stretch_RunScaleDoesNotApply()
    {
        var window = Open(out var shell, out _);
        shell.World.Root.SetProperty(PropertyKeys.RunScale, RunScales.Fit);
        window.RunMode.Enter();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.NotEqual(1, window.CanvasScale); // fixed 1600 x 1000 is scaled to fit

        Stretch(shell, window);
        Assert.Equal(1, window.CanvasScale);
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Stretch_ResizedIsDebounced_AndCarriesTheSize()
    {
        var window = Open(out var shell, out _);
        var raised = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => raised.Add(e);
        shell.World.Desktop.MinWidth = 100;
        shell.World.Desktop.MinHeight = 100;
        window.RunMode.Enter();
        Stretch(shell, window);
        _time.Advance(TimeSpan.FromSeconds(1));
        shell.Dispatcher().RunPending();
        raised.Clear();

        window.ViewHost.Viewport = new Size(900, 700);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        window.ViewHost.Viewport = new Size(950, 720);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        shell.Dispatcher().RunPending();
        Assert.Empty(raised);
        _time.Advance(TimeSpan.FromMilliseconds(50));
        shell.Dispatcher().RunPending();

        var e = Assert.Single(raised);
        Assert.Equal(shell.World.DesktopId, e.Target);
        Assert.Equal(SlotNames.Resized, e.Slot);
        var data = Assert.IsType<MapValue>(e.Data);
        Assert.Equal(950, data.Entries["width"].AsDouble());
        Assert.Equal(720, data.Entries["height"].AsDouble());
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Fixed_NeverRaisesResized()
    {
        var window = Open(out var shell, out _);
        var raised = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => raised.Add(e);
        window.RunMode.Enter();
        window.ViewHost.Viewport = new Size(900, 700);
        _time.Advance(TimeSpan.FromSeconds(1));
        shell.Dispatcher().RunPending();
        Assert.Empty(raised);
        Assert.Equal(1600, Desktop(window).Width);
        window.RunMode.Exit();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Inspector_DisablesRunScale_WhileTheDesktopStretches()
    {
        var window = Open(out var shell, out _);
        shell.SelectedId = null; // world settings
        var runScale = shell.Inspector.Properties.Single(r => r.Key == PropertyKeys.RunScale);
        Assert.Null(runScale.DisabledHint);
        Assert.Equal("Designed width", shell.World.Types.Get(TypeKeys.Desktop).Properties[PropertyKeys.Width].Label);
        Stretch(shell, window);
        Assert.Equal(InspectorViewModel.RunScaleUnusedHint, runScale.DisabledHint);
        shell.World.Root.SetProperty(PropertyKeys.DesktopSize, DesktopSizes.Fixed);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Null(runScale.DisabledHint);
        window.CloseAndFlush();
    }

    [Fact]
    public void StartupOptions_FullScreen_OnlyWithRun()
    {
        Assert.True(StartupOptions.Parse(["--run", "Orders dashboard", "--fullscreen"]).FullScreen);
        Assert.False(StartupOptions.Parse(["--fullscreen"]).FullScreen);
        Assert.False(StartupOptions.Parse(["--run", "Orders dashboard"]).FullScreen);
    }

    [AvaloniaFact]
    public void RunMode_RemembersFullScreenPerWorld_AndTheEditorKeepsItsOwn()
    {
        var window = Open(out _, out var settings);
        var id = window.Document.CurrentId!.Value;
        window.RunMode.Enter();
        Press(window, Key.F11);
        Assert.True(window.IsFullScreen);
        window.RunMode.Exit();
        Assert.False(window.IsFullScreen); // the editor wasn't in full screen
        Assert.False(settings.Layout.FullScreen);
        Assert.Equal(new WindowSize(1200, 800, FullScreen: true), settings.Layout.RunWindowSizes![id.ToString("D")]);

        window.RunMode.Enter();
        Assert.True(window.IsFullScreen); // back as it was left
        window.SetFullScreen(false);
        window.RunMode.Exit();
        Assert.False(settings.Layout.RunWindowSizes![id.ToString("D")].FullScreen);

        Press(window, Key.F11); // the editor's own state
        Assert.True(settings.Layout.FullScreen);
        window.RunMode.Enter();
        Assert.False(window.IsFullScreen); // this world was last left windowed
        window.RunMode.Exit();
        Assert.True(window.IsFullScreen);
        window.SetFullScreen(false);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void TheEditorsFullScreen_IsRestoredAtStartup()
    {
        var first = Open(out _, out var settings);
        first.ToggleFullScreen();
        first.CloseAndFlush();
        Assert.True(new UserSettingsStore(_settingsPath, []).Layout.FullScreen);
        Assert.Equal(1200, settings.Layout.WindowWidth);

        var second = Open(out _, out _);
        Assert.True(second.IsFullScreen);
        second.ToggleFullScreen();
        Assert.Equal(WindowState.Normal, second.WindowState);
        second.CloseAndFlush();
    }
}
