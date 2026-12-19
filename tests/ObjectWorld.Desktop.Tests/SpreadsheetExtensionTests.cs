using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The spreadsheet view, loaded from its extension folder as at startup. The grid draws itself, so only its state is checked.</summary>
public class SpreadsheetExtensionTests
{
    private const string Workbook = """
        {"format":"objectworld-workbook","version":1,"styles":[{}],"sheets":[{"name":"Sheet1","cells":{"A1":{"v":2},"A2":{"v":5}}}]}
        """;

    private static readonly Lazy<ExtensionSource> Source = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "spreadsheet", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Spreadsheet"), root, "objectworld.spreadsheet");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private static T Get<T>(object target, string property) => (T)target.GetType().GetProperty(property)!.GetValue(target)!;

    private static (ShellViewModel Shell, WorldViewHost Host) Create()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Source.Value]));
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        return (shell, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    [AvaloniaFact]
    public void View_asks_for_a_workbook_then_shows_it_and_follows_changes()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        var v = host.Views[view.Id];
        Assert.Equal("SpreadsheetView", v.GetType().Name);
        Assert.Contains("Pick a Spreadsheet", Get<string>(v, "MessageText"));

        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("", Get<string>(v, "MessageText"));
        Assert.Contains("Sum: 2", Get<string>(v, "StatusText"));
        Assert.Equal("A1", Get<string>(v, "NameBoxText"));

        sheet.SetProperty("workbook", "{ not json");
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("can't be shown", Get<string>(v, "MessageText"));
    }
}
