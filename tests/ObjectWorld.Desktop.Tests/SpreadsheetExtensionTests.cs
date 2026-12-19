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

    private static object? Call(object target, string method, params object[] args) =>
        target.GetType().GetMethods().First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(target, args);

    [AvaloniaFact]
    public void Typing_in_the_grid_is_saved_in_the_workbook_and_the_formula_bar_shows_it()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        var grid = Get<object>(v, "GridControl");

        Call(grid, "TypeText", "hello");
        Call(grid, "Commit", 1, 0);
        shell.Dispatcher().RunPending();
        Assert.Contains("hello", sheet.GetProperty("workbook").AsString());
        Assert.Equal("5", Get<string>(v, "FormulaBarText"));   // moved down to A2, which holds 5

        Assert.True((bool)Call(v, "CommitFormulaBar", "=A1+A2")!);
        shell.Dispatcher().RunPending();
        Assert.Contains("A1+A2", sheet.GetProperty("workbook").AsString());
    }

    [AvaloniaFact]
    public void Sheet_tabs_add_switch_rename_and_save_in_the_workbook()
    {
        var (shell, host) = Create();
        using var _ = host;
        var world = shell.World;
        var sheet = world.Create("spreadsheet.spreadsheet", "Book");
        var view = world.Create("spreadsheet.view", "View");
        sheet.SetProperty("workbook", Workbook);
        view.SetReference("workbook", sheet);
        shell.Dispatcher().RunPending();
        var v = host.Views[view.Id];
        Assert.Equal(["Sheet1"], Get<IReadOnlyList<string>>(v, "TabNames"));

        Assert.True((bool)Call(v, "AddSheetFromUi")!);
        shell.Dispatcher().RunPending();
        Assert.Equal(["Sheet1", "Sheet2"], Get<IReadOnlyList<string>>(v, "TabNames"));
        Assert.Equal("Sheet2", Get<string>(v, "ActiveSheetName"));
        Assert.Contains("Sheet2", sheet.GetProperty("workbook").AsString());
        Assert.Equal("Ready", Get<string>(v, "StatusText"));

        Assert.True((bool)Call(v, "SelectSheet", "Sheet1")!);
        Assert.Equal("A1", Get<string>(v, "NameBoxText"));
        Assert.False((bool)Call(v, "SelectSheet", "Nope")!);

        var grid = Get<object>(v, "GridControl");
        Assert.True((bool)Call(grid, "Undo")!);
        shell.Dispatcher().RunPending();
        Assert.Equal(["Sheet1"], Get<IReadOnlyList<string>>(v, "TabNames"));
        Assert.Equal("Sheet1", Get<string>(v, "ActiveSheetName"));
        Assert.DoesNotContain("Sheet2", sheet.GetProperty("workbook").AsString());
    }
}
