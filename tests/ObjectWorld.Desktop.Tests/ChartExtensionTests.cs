using System.Reflection;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>A fake data source drives the real chart, loaded from its extension folder as at startup.</summary>
public class ChartExtensionTests
{
    private static readonly Lazy<ExtensionSource> Charts = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "charts", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Charts"), root, "objectworld.charts");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private sealed class FakeSourceExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new Core.Schema.ObjectTypeDefinition("fake.source", "Fake source", isVisual: false, isUserCreatable: true, Core.Schema.ContainmentKind.None, []))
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
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new FakeSourceExtension()), Charts.Value]));
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        return new Setup(shell, scripting, new WorldViewHost(shell, environment.CreateRenderers()));
    }

    private static void Flush(ShellViewModel shell)
    {
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    // The view lives in the extension's load context; read its public surface by reflection.
    private static T Get<T>(object target, string property) => (T)target.GetType().GetProperty(property)!.GetValue(target)!;
    private static IReadOnlyList<string> Categories(ObjectView view) => Get<IReadOnlyList<string>>(Get<object>(view, "Model"), "Categories");

    [AvaloniaFact]
    public void Chart_IsADataView_AndExplainsWhatItNeeds()
    {
        using var s = Create();

        var type = Assert.Single(s.Shell.PaletteTypes, t => t.Key == "charts.chart");
        Assert.Equal(RibbonGroups.DataViews, RibbonGroups.For(type));
        var chart = s.Shell.CreateFromPalette("charts.chart").ObjectId!.Value;

        var view = s.Host.Views[chart];
        Assert.Equal("ChartView", view.GetType().Name);
        Assert.NotSame(Assembly.GetExecutingAssembly(), view.GetType().Assembly);
        Assert.Contains("Pick a query", Get<string>(view, "MessageText"));
    }

    [AvaloniaFact]
    public void The_object_menu_lists_the_commands_an_extension_declares_and_they_run_through_the_handle()
    {
        using var s = Create();
        var world = s.Shell.World;
        var chart = world.Create("charts.chart", "Chart");
        var menu = new ObjectMenu(s.Shell, null, null, null);

        var entries = menu.For(chart.Id).Select(e => e.Header).ToList();
        Assert.Contains("Show as line", entries);
        Assert.DoesNotContain("Show as column", entries); // the current kind is hidden by its condition
        Assert.True(entries.IndexOf("Show as line") < entries.IndexOf("Copy name") || !entries.Contains("Copy name"), "extension commands come before the common entries");

        menu.For(chart.Id).Single(e => e.Header == "Show as pie").Run!().GetAwaiter().GetResult();
        Assert.Equal("pie", world.GetSnapshot(chart.Id).GetProperty("kind").AsString());
        Assert.Contains("Show as column", menu.For(chart.Id).Select(e => e.Header));
        Assert.DoesNotContain("Show as pie", menu.For(chart.Id).Select(e => e.Header));

        // Other types are untouched.
        var counter = world.Create("counter", "C");
        Assert.DoesNotContain(menu.For(counter.Id), e => e.Header.StartsWith("Show as"));
    }

    [AvaloniaFact]
    public void The_new_kinds_show_their_model_and_draw_without_throwing()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Numbers");
        var chart = world.Create("charts.chart", "Chart");
        chart.SetReference("source", source);
        var view = s.Host.Views[chart.Id];
        var runtime = world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id);
        var rows = Enumerable.Range(1, 12).Select(i => new Dictionary<string, WorldValue>
        {
            ["x"] = WorldValue.Of((double)i), ["y"] = WorldValue.Of(i * i % 17 + 0.5), ["size"] = WorldValue.Of((double)(i % 4 + 1)),
        }).ToList();
        Task.Run(() => runtime.PublishResult(DataResult.FromRows(rows, DateTimeOffset.UnixEpoch))).Wait();
        Flush(s.Shell);

        chart.SetProperty("xColumn", "x");
        chart.SetProperty("yColumns", "y");
        chart.SetProperty("sizeColumn", "size");
        chart.SetProperty("bands", "5,10");
        chart.SetProperty("max", 20.0);
        foreach (var kind in new[] { "scatter", "bubble", "histogram", "gauge", "stat" })
        {
            chart.SetProperty("kind", kind);
            Flush(s.Shell);
            Assert.Equal(kind, Get<object>(view, "Kind").ToString(), ignoreCase: true);
            Assert.Equal("", Get<string>(view, "MessageText"));
            Assert.NotNull(Get<object?>(view, "ShapeModel"));
            Assert.NotEqual("", Get<string>(view, "TitleText"));
            view.Measure(new Avalonia.Size(480, 300));
            view.Arrange(new Avalonia.Rect(0, 0, 480, 300));
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize(480, 300));
            bitmap.Render(view);
        }

        // A kind that can't use the data says why instead of drawing.
        chart.SetProperty("kind", "gauge");
        chart.SetProperty("max", 0.0);
        Flush(s.Shell);
        Assert.Contains("above", Get<string>(view, "MessageText"));
    }

    [AvaloniaFact]
    public void FakeSource_DrivesTheChart_AndSettingsChangeWhatIsPlotted()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Fruit");
        var chart = world.Create("charts.chart", "Chart");
        chart.SetReference("source", source);
        var view = s.Host.Views[chart.Id];

        var runtime = world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id);
        Task.Run(() => runtime.PublishRows("pear", "apple", "pear")).Wait();
        Flush(s.Shell);
        Assert.Contains("No numeric column", Get<string>(view, "MessageText")); // text only, nothing to plot yet

        chart.SetProperty("aggregate", "count");
        Assert.Equal("", Get<string>(view, "MessageText"));
        Assert.Equal(["pear", "apple"], Categories(view));
        Assert.Equal("count by value", Get<string>(view, "TitleText"));
        Assert.Equal("2 groups", Get<string>(view, "FooterText"));
        Assert.Empty(Get<IReadOnlyList<string>>(view, "LegendEntries")); // one series: the title names it

        chart.SetProperty("title", "Fruit sold");
        chart.SetProperty("kind", "bar");
        Assert.Equal("Fruit sold", Get<string>(view, "TitleText"));
        Assert.Equal("Bar", Get<object>(view, "Kind").ToString());

        Assert.ThrowsAny<Exception>(() => chart.SetProperty("kind", "sparkles")); // only the listed kinds

        // Spec 31: switching kind keeps the source; a pie's legend names its slices.
        chart.SetProperty("kind", "pie");
        Assert.Equal("Pie", Get<object>(view, "Kind").ToString());
        Assert.Equal(["pear", "apple"], Categories(view));
        Assert.Equal(["pear", "apple"], Get<IReadOnlyList<string>>(view, "LegendEntries"));
        foreach (var kind in new[] { "donut", "area", "stackedColumn", "stackedBar", "stackedArea" })
        {
            chart.SetProperty("kind", kind);
            Assert.Equal(kind, Get<object>(view, "Kind").ToString(), ignoreCase: true);
            Assert.Equal("", Get<string>(view, "MessageText"));
        }
    }

    [AvaloniaFact]
    public void ClickingACategory_InInteractMode_RaisesPointSelected()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Fruit");
        var chart = world.Create("charts.chart", "Chart");
        chart.SetProperty("aggregate", "count");
        chart.SetReference("source", source);
        var view = s.Host.Views[chart.Id];
        world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id).PublishRows("pear", "apple", "pear");
        Flush(s.Shell);
        var raised = new List<ObjectEvent>();
        s.Shell.ObjectEventRaised += (_, e) => raised.Add(e);
        var select = view.GetType().GetMethod("SelectCategory")!;

        select.Invoke(view, [0]);
        Assert.Empty(raised); // design mode: clicks select the object instead

        s.Shell.Mode = CanvasMode.Interact;
        select.Invoke(view, [0]);
        var e = Assert.Single(raised);
        Assert.Equal("PointSelected", e.Slot);
        var data = Assert.IsType<MapValue>(e.Data);
        Assert.Equal(WorldValue.Of("pear"), data.Entries["category"]);
        Assert.Equal(WorldValue.Of(2.0), ((MapValue)data.Entries["values"]).Entries["count"]);
    }

    [AvaloniaFact]
    public void TimeKind_DrawsATimeAxis_AndAClickGivesTheValues()
    {
        using var s = Create();
        var world = s.Shell.World;
        var source = world.Create("fake.source", "Times");
        var chart = world.Create("charts.chart", "Chart");
        chart.SetProperty("kind", "time");
        chart.SetProperty("aggregate", "none");
        chart.SetReference("source", source);
        var view = s.Host.Views[chart.Id];
        var start = new DateTimeOffset(2026, 1, 5, 10, 0, 0, TimeSpan.Zero);
        var builder = new DataResultBuilder([new DataColumn("at", ValueKind.DateTime), new DataColumn("cpu", ValueKind.Double)]);
        builder.AddRow(WorldValue.Of(start), WorldValue.Of(1.5));
        builder.AddRow(WorldValue.Of(start.AddHours(2)), WorldValue.Of(2.5));
        world.GetRuntime<DataSourceBindingTests.FakeSourceRuntime>(source.Id).PublishResult(builder.Build(start));
        Flush(s.Shell);

        Assert.Equal("Time", Get<object>(view, "Kind").ToString());
        Assert.Equal("", Get<string>(view, "MessageText"));
        Assert.Equal("cpu", Get<string>(view, "TitleText"));
        Assert.StartsWith("2 points", Get<string>(view, "FooterText"));
        chart.SetProperty("window", "1h");
        Assert.StartsWith("1 point ", Get<string>(view, "FooterText"));

        var raised = new List<ObjectEvent>();
        s.Shell.ObjectEventRaised += (_, e) => raised.Add(e);
        s.Shell.Mode = CanvasMode.Interact;
        view.GetType().GetMethod("SelectTime")!.Invoke(view, [start.AddHours(2)]);
        var data = Assert.IsType<MapValue>(Assert.Single(raised).Data);
        Assert.Equal(WorldValue.Of(2.5), ((MapValue)data.Entries["values"]).Entries["cpu"]);

        chart.SetProperty("kind", "column");
        Assert.Equal("Column", Get<object>(view, "Kind").ToString());
    }
}
