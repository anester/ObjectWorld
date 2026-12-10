using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Commands;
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
}
