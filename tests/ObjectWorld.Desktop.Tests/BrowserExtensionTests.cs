using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// Spec 11.3: the Browser view loaded from its extension folder. Headless Avalonia hosts no native
/// windows, so these cover the stand-in, the address bar and the notices; the live page is covered by
/// the extension's integration tests.
/// </summary>
public class BrowserExtensionTests
{
    private static readonly Lazy<ExtensionSource> Browser = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "browser", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Browser"), root, "objectworld.browser");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private sealed record Setup(ShellViewModel Shell, WorldViewHost Host) : IDisposable
    {
        public void Dispose()
        {
            Host.Dispose();
            Shell.World.Close();
        }
    }

    private static Setup Create()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Browser.Value]));
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        return new Setup(shell, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    private static void Flush(ShellViewModel shell)
    {
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    // The view lives in the extension's load context; read its public surface by reflection.
    private static T Get<T>(object target, string property) => (T)target.GetType().GetProperty(property)!.GetValue(target)!;

    [AvaloniaFact]
    public void Browser_IsInAWebGroup_AndShowsTheStandInInDesignMode()
    {
        using var s = Create();
        var type = Assert.Single(s.Shell.PaletteTypes, t => t.Key == "browser.browser");
        Assert.Equal("Web", RibbonGroups.For(type));

        var id = s.Shell.CreateFromPalette("browser.browser").ObjectId!.Value;
        s.Shell.World.Execute(new SetPropertyCommand(id, "url", WorldValue.Of("http://127.0.0.1:5000/docs")));
        Flush(s.Shell);

        var view = s.Host.Views[id];
        Assert.Equal("BrowserView", view.GetType().Name);
        Assert.NotSame(Assembly.GetExecutingAssembly(), view.GetType().Assembly);
        Assert.Equal("http://127.0.0.1:5000/docs", Get<string>(view, "StandInText"));
        Assert.Equal("http://127.0.0.1:5000/docs", Get<TextBox>(view, "AddressBox").Text);
        Assert.False(Get<bool>(view, "ShowsLivePage"));
        Assert.Null(view.GetType().GetProperty("Notice")!.GetValue(view));
    }

    [AvaloniaFact]
    public void AddressBarAndNavigation_FollowTheirSwitches()
    {
        using var s = Create();
        var id = s.Shell.CreateFromPalette("browser.browser").ObjectId!.Value;
        Flush(s.Shell);
        var view = s.Host.Views[id];
        Assert.True(Get<Control>(view, "AddressBar").IsVisible);
        Assert.True(Get<Control>(view, "NavigationButtons").IsVisible);

        s.Shell.World.Execute(new SetPropertyCommand(id, "showNavigation", WorldValue.Of(false)));
        Flush(s.Shell);
        Assert.True(Get<Control>(view, "AddressBar").IsVisible);
        Assert.False(Get<Control>(view, "NavigationButtons").IsVisible);

        s.Shell.World.Execute(new SetPropertyCommand(id, "showAddressBar", WorldValue.Of(false)));
        Flush(s.Shell);
        Assert.False(Get<Control>(view, "AddressBar").IsVisible);
    }

    [AvaloniaFact]
    public void InteractMode_WithoutABrowserFolder_ExplainsAndStartsNothing()
    {
        using var s = Create();
        var id = s.Shell.CreateFromPalette("browser.browser").ObjectId!.Value;
        var window = new Window { Content = s.Host.DesktopCanvas, Width = 1000, Height = 800 };
        window.Show();
        try
        {
            Flush(s.Shell);
            s.Shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
            Flush(s.Shell);

            var view = s.Host.Views[id];
            Assert.Equal("The browser is not available in this app", view.GetType().GetProperty("Notice")!.GetValue(view));
            Assert.False(Get<bool>(view, "ShowsLivePage"));

            s.Shell.Mode = Extensibility.Avalonia.CanvasMode.Design;
            Flush(s.Shell);
            Assert.Null(view.GetType().GetProperty("Notice")!.GetValue(view));
        }
        finally
        {
            window.Close();
        }
    }

    private static (Window Window, IDisposable Close) Show(Setup s)
    {
        var window = new Window { Content = s.Host.DesktopCanvas, Width = 1400, Height = 1000 };
        window.Show();
        return (window, new Closer(window));
    }

    private sealed class Closer(Window window) : IDisposable
    {
        public void Dispose() => window.Close();
    }

    private static ObjectId Create(Setup s, string type, double x, double y, double width, double height, ObjectId? parent = null)
    {
        var result = s.Shell.World.Execute(new CreateObjectCommand(type, ParentId: parent, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["x"] = WorldValue.Of(x), ["y"] = WorldValue.Of(y), ["width"] = WorldValue.Of(width), ["height"] = WorldValue.Of(height),
        }));
        Assert.True(result.Succeeded, result.Error);
        return result.ObjectId!.Value;
    }

    private static void Move(Setup s, ObjectId id, double x, double y) =>
        s.Shell.World.Execute(new SetPropertiesCommand(id, new Dictionary<string, WorldValue> { ["x"] = WorldValue.Of(x), ["y"] = WorldValue.Of(y) }));

    [AvaloniaFact]
    public void Inspector_WarnsWhenAnObjectOverlapsABrowser()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        s.Shell.Inspector.BehindNativeSurface = s.Host.IsBehindNativeSurface;
        var browser = Create(s, "browser.browser", 100, 100, 400, 300);
        var button = Create(s, "button", 200, 150, 100, 30);
        Flush(s.Shell);

        s.Shell.SelectedId = button;
        Flush(s.Shell);
        s.Shell.Inspector.RefreshAirspace();
        Assert.Equal(InspectorViewModel.BehindBrowserWarning, s.Shell.Inspector.AirspaceWarning);

        s.Shell.SelectedId = browser;
        Flush(s.Shell);
        s.Shell.Inspector.RefreshAirspace();
        Assert.Null(s.Shell.Inspector.AirspaceWarning);

        Move(s, button, 700, 150);
        s.Shell.SelectedId = button;
        Flush(s.Shell);
        s.Shell.Inspector.RefreshAirspace();
        Assert.Null(s.Shell.Inspector.AirspaceWarning);
    }

    [AvaloniaFact]
    public void Inspector_DoesNotWarnAboutTheContainerHoldingTheBrowser()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        var panel = Create(s, "panel", 50, 50, 600, 500);
        Create(s, "browser.browser", 10, 10, 300, 200, panel);
        Flush(s.Shell);
        Assert.False(s.Host.IsBehindNativeSurface(panel));
    }

    [AvaloniaFact]
    public void Browser_IsCoveredOnlyByAWindowAboveItsOwn()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        var lower = Create(s, "window", 50, 50, 600, 500);
        var browserId = Create(s, "browser.browser", 0, 0, 400, 300, lower);
        var upper = Create(s, "window", 300, 200, 300, 200);
        Flush(s.Shell);
        var browser = s.Host.Views[browserId];
        bool Covered() => (bool)browser.GetType().GetMethod("IsCoveredByWindow")!.Invoke(browser, null)!;

        Assert.True(Covered());

        Move(s, upper, 800, 200);
        Flush(s.Shell);
        Assert.False(Covered());

        // A window below the browser's own window may overlap it: the browser's window hides it anyway.
        Move(s, upper, 300, 200);
        s.Shell.World.Execute(new ReparentCommand(upper, s.Shell.World.DesktopId, Index: 0));
        Flush(s.Shell);
        Assert.False(Covered());
    }

    private static string? Notice(ObjectView view) => (string?)view.GetType().GetProperty("Notice")!.GetValue(view);

    [AvaloniaFact]
    public void UntrustedWorld_ShowsLoadThisPage_AndLoadingOnceGoesOn()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        var trusted = false;
        s.Shell.SetTrustSource(() => trusted, () => false);
        var id = Create(s, "browser.browser", 0, 0, 400, 300);
        Flush(s.Shell);
        s.Shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        Flush(s.Shell);
        var view = s.Host.Views[id];
        Assert.Equal("Web pages are off until you trust this world", Notice(view));

        // One click loads it for this session; here the test app has no profile folder, which then shows.
        view.GetType().GetMethod("LoadOnce")!.Invoke(view, null);
        Assert.Equal("The browser is not available in this app", Notice(view));
    }

    [AvaloniaFact]
    public void TrustingTheWorld_LiftsTheGate()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        var trusted = false;
        s.Shell.SetTrustSource(() => trusted, () => false);
        var id = Create(s, "browser.browser", 0, 0, 400, 300);
        s.Shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        Flush(s.Shell);
        var view = s.Host.Views[id];
        Assert.Equal("Web pages are off until you trust this world", Notice(view));

        trusted = true;
        s.Shell.RaiseTrustChanged();
        Assert.Equal("The browser is not available in this app", Notice(view));
    }

    [AvaloniaFact]
    public void SafeMode_NeverLoadsPages()
    {
        using var s = Create();
        var (_, close) = Show(s);
        using var _ = close;
        s.Shell.SetTrustSource(() => true, () => true);
        var id = Create(s, "browser.browser", 0, 0, 400, 300);
        s.Shell.Mode = Extensibility.Avalonia.CanvasMode.Interact;
        Flush(s.Shell);
        Assert.Equal("Web pages are off in safe mode", Notice(s.Host.Views[id]));
    }

    [Fact]
    public void BrowserData_FollowsTheOptions()
    {
        var local = Path.Combine(Path.GetTempPath(), "local");
        var defaultSettings = Path.Combine(local, "ObjectWorld", "settings.json");
        var scratch = Path.Combine(Path.GetTempPath(), "ow-check");

        Assert.Equal(Path.Combine(local, "ObjectWorld", "Browser"),
            StartupOptions.Parse([]).BrowserDataFolder(defaultSettings, local));
        Assert.Equal(Path.Combine(local, "ObjectWorld", "Browser"),
            StartupOptions.Parse(["--settings", defaultSettings]).BrowserDataFolder(defaultSettings, local));
        Assert.Equal(Path.Combine(scratch, "check.browser"),
            StartupOptions.Parse(["--settings", Path.Combine(scratch, "check.json")]).BrowserDataFolder(defaultSettings, local));
        Assert.Equal(Path.Combine(scratch, "profile"),
            StartupOptions.Parse(["--settings", Path.Combine(scratch, "check.json"), "--browser-data", Path.Combine(scratch, "profile")]).BrowserDataFolder(defaultSettings, local));
    }

    [Fact]
    public void DataFolder_FollowsTheOptions()
    {
        var local = Path.Combine(Path.GetTempPath(), "local");
        var defaultSettings = Path.Combine(local, "ObjectWorld", "settings.json");
        var scratch = Path.Combine(Path.GetTempPath(), "ow-check");

        Assert.Equal(Path.Combine(local, "ObjectWorld", "Data"), StartupOptions.Parse([]).DataFolder(defaultSettings, local));
        Assert.Equal(Path.Combine(scratch, "check.data"),
            StartupOptions.Parse(["--settings", Path.Combine(scratch, "check.json")]).DataFolder(defaultSettings, local));
        Assert.Equal(Path.Combine(scratch, "d"),
            StartupOptions.Parse(["--settings", Path.Combine(scratch, "check.json"), "--data", Path.Combine(scratch, "d")]).DataFolder(defaultSettings, local));
        // Secrets stay the user's own unless a file is named.
        Assert.Null(StartupOptions.Parse(["--settings", Path.Combine(scratch, "check.json")]).SecretsPath);
        Assert.Equal(Path.Combine(scratch, "s.json"), StartupOptions.Parse(["--secrets", Path.Combine(scratch, "s.json")]).SecretsPath);
    }

    private static WorldEnvironment SampleEnvironment() => new(new ManualDispatcher(), ExtensionCatalog.Build(
        [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Browser.Value]));

    [Fact]
    public void DocsBrowserSample_IsCheckedIn_AndItsScriptsCompile()
    {
        static byte[] Generate()
        {
            var w = Samples.DocsBrowserSample.Create(SampleEnvironment());
            return Persistence.WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), Persistence.WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types);
        }
        var path = Path.Combine(SampleWorldTests.RepoRoot(), "samples", Samples.DocsBrowserSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var environment = SampleEnvironment();
        var world = Samples.DocsBrowserSample.Create(environment);
        var docs = world.Find("Docs");
        Assert.Equal("browser.browser", docs.TypeKey);
        Assert.Equal(Samples.DocsBrowserSample.Bookmarks[0], docs.GetProperty("url").AsString());
        Assert.Equal(DockModes.Fill, docs.GetProperty(PropertyKeys.Dock).AsString());
        var compiler = environment.CreateCompiler();
        Assert.True(compiler.Compile<Scripting.WorkspaceGlobals>(Samples.DocsBrowserSample.Workspace).Succeeded);
        foreach (var behavior in world.CaptureSnapshot().Objects.Values.SelectMany(o => o.Behaviors.Values))
        {
            var result = compiler.Compile<Scripting.BehaviorGlobals>(behavior.Source);
            Assert.True(result.Succeeded, result.FormatErrors());
        }
    }
}
