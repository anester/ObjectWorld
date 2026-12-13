using System.Reflection;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// E4 "done when": a fake data source drives the real grid, loaded from its extension folder into its
/// own load context exactly as at startup.
/// </summary>
public class DataGridExtensionTests
{
    private static readonly Lazy<ExtensionSource> Grid = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "grid", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.DataGrid"), root, "objectworld.datagrid");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private sealed class FakeSourceExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("fake.source", "Fake source", isVisual: false, isUserCreatable: true, ContainmentKind.None, []))
                .WithRuntime(ctx => new DataSourceBindingTests.FakeSourceRuntime(ctx));
    }

    private sealed record Setup(ShellViewModel Shell, ScriptingViewModel Scripting, WorldViewHost Host) : IDisposable
    {
        public void Dispose()
        {
            Host.Dispose();
            Shell.World.Close();
            Scripting.Dispose();
        }
    }

    private static Setup Create()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new FakeSourceExtension()), Grid.Value]));
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        return new Setup(shell, scripting, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    // The grid view lives in the extension's load context; read its public surface by reflection.
    private static object Model(ObjectView view) => view.GetType().GetProperty("Model")!.GetValue(view)!;
    private static IReadOnlyList<string> Columns(ObjectView view) => (IReadOnlyList<string>)Model(view).GetType().GetProperty("ColumnNames")!.GetValue(Model(view))!;
    private static int Rows(ObjectView view) => ((IReadOnlyList<int>)Model(view).GetType().GetProperty("RowOrder")!.GetValue(Model(view))!).Count;
    private static string Cell(ObjectView view, int row, int column) => (string)Model(view).GetType().GetMethod("CellText")!.Invoke(Model(view), [row, column])!;
    private static string Footer(ObjectView view) => (string)view.GetType().GetProperty("FooterText")!.GetValue(view)!;

    private static void Flush(ShellViewModel shell)
    {
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Grid_IsInThePalette_AndRendersFromItsOwnLoadContext()
    {
        using var s = Create();

        var type = Assert.Single(s.Shell.PaletteTypes, t => t.Key == "grid.datagrid");
        Assert.Equal("Data", type.Category);
        var grid = s.Shell.CreateFromPalette("grid.datagrid").ObjectId!.Value;

        var view = s.Host.Views[grid];
        Assert.Equal("DataGridView", view.GetType().Name);
        Assert.NotSame(Assembly.GetExecutingAssembly(), view.GetType().Assembly);
        Assert.StartsWith("No data", Footer(view));
    }

    [AvaloniaFact]
    public void FakeSource_DrivesTheRealGrid()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Orders");
        var grid = world.Create("grid.datagrid", "Grid");
        grid.SetReference("source", source);
        var view = s.Host.Views[grid.Id];

        var runtime = world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id);
        Task.Run(() => runtime.PublishRows("pear", "apple", "fig")).Wait();
        Flush(s.Shell);

        Assert.Equal(["value"], Columns(view));
        Assert.Equal(3, Rows(view));
        Assert.Equal("pear", Cell(view, 0, 0));
        Assert.StartsWith("3 rows", Footer(view));

        // Header sorting is a saved setting (interact mode), and re-sorts what's shown.
        s.Shell.Mode = CanvasMode.Interact;
        view.GetType().GetMethod("SortBy")!.Invoke(view, ["value"]);
        Assert.Equal("value", grid.GetProperty("sortColumn").AsString());
        Assert.Equal("apple", Cell(view, 0, 0));
        view.GetType().GetMethod("SortBy")!.Invoke(view, ["value"]);
        Assert.True(grid.GetProperty("sortDescending").AsBool());
        Assert.Equal("pear", Cell(view, 0, 0));

        // New results replace the old ones.
        runtime.PublishRows("only");
        Flush(s.Shell);
        Assert.Equal(1, Rows(view));
    }

    [AvaloniaFact]
    public void ColumnsProperty_FiltersColumns()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        var grid = world.Create("grid.datagrid");
        grid.SetReference("source", source);
        world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id).PublishRows("a");
        Flush(s.Shell);

        grid.SetProperty("columns", "missing");
        var view = s.Host.Views[grid.Id];
        Assert.Empty(Columns(view));
        Assert.Contains("unknown columns: missing", Footer(view));
    }

    [AvaloniaFact]
    public void ScriptsCanDriveTheGrid_ThroughItsHandle()
    {
        using var s = Create();
        var world = s.Shell.World;
        world.Create("fake.source", "Orders");
        world.Create("grid.datagrid", "Grid");

        s.Scripting.WorkspaceText = """
            var grid = World.Find<DataGridObject>("Grid");
            grid.SetReference("source", World.Find("Orders"));
            grid.ColumnWidth = 200;
            grid.Source == World.Find("Orders").Id
            """;
        var run = s.Scripting.RunAsync();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!run.IsCompleted && DateTime.UtcNow < deadline)
        {
            Flush(s.Shell);
            Thread.Sleep(5);
        }

        Assert.Contains("=> True", s.Scripting.Output);
        Assert.Equal(200.0, world.Find("Grid").GetProperty("columnWidth").AsDouble());
    }

    [AvaloniaFact]
    public void RowSelection_RaisesRowSelected_WithTheRowAsData()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        var grid = world.Create("grid.datagrid");
        grid.SetReference("source", source);
        world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id).PublishRows("first", "second");
        Flush(s.Shell);
        var raised = new List<ObjectEvent>();
        s.Shell.ObjectEventRaised += (_, e) => raised.Add(e);

        s.Shell.Mode = CanvasMode.Interact;
        var list = FindListBox(s.Host.Views[grid.Id]);
        list.SelectedIndex = 1;

        var e = Assert.Single(raised);
        Assert.Equal("RowSelected", e.Slot);
        Assert.Equal(WorldValue.Of("second"), ((MapValue)e.Data!).Entries["value"]);
    }

    [AvaloniaFact]
    public void SelectedRow_IsBindable_StaysByKey_AndRunsRowActions()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source");
        var grid = world.Create("grid.datagrid", "Grid");
        grid.SetReference("source", source);
        grid.SetProperty("keyColumn", "value");
        grid.SetProperty("rowActions", "Open, Retry");
        var label = world.Create<LabelObject>("Picked");
        label.Bind("text", "{Grid.row.value}");
        var runtime = world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id);
        runtime.PublishRows("first", "second");
        Flush(s.Shell);
        var raised = new List<ObjectEvent>();
        s.Shell.ObjectEventRaised += (_, e) => raised.Add(e);
        s.Shell.Mode = CanvasMode.Interact;
        var view = s.Host.Views[grid.Id];
        var list = FindListBox(view);
        var saved = world.PersistentRevision;

        list.SelectedIndex = 1;
        void Settle()
        {
            for (var i = 0; i < 3; i++)
            {
                Flush(s.Shell);
                s.Shell.PumpUntil(() => !s.Scripting.Session.Bindings.Busy);
            }
        }
        Settle();
        Assert.Equal("second", label.Text);
        Assert.Equal(saved, world.PersistentRevision); // the selection is not saved

        runtime.PublishRows("new", "first", "second");
        Settle();
        Assert.Equal(2, list.SelectedIndex);

        view.GetType().GetMethod("RunAction")!.Invoke(view, ["Retry"]);
        var action = (MapValue)raised.Last(e => e.Slot == "RowAction").Data!;
        Assert.Equal(WorldValue.Of("Retry"), action.Entries["action"]);
        Assert.Equal(WorldValue.Of("second"), ((MapValue)action.Entries["row"]).Entries["value"]);

        runtime.PublishRows("first");
        Settle();
        Assert.True(grid.GetProperty("row").IsNull);
        Assert.Equal("", label.Text);

        grid.SetProperty("filter", "zzz");
        Settle();
        Assert.Equal(0, Rows(view));
    }

    private static Avalonia.Controls.ListBox FindListBox(Avalonia.Visual root) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<Avalonia.Controls.ListBox>().First();
}
