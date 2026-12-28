using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The charts sample (samples/charts.oworld.json, Spec 40.15): one chart of every kind over made-up numbers kept in a Spreadsheet,
/// each chart reading a range of it. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class ChartsSampleTests
{
    private static readonly ManualDispatcher Dispatcher = new();

    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "charts-sample", Guid.NewGuid().ToString("N"));
        ExtensionSource Load(string project, string id)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
        }
        return new WorldEnvironment(Dispatcher, ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            Load("ObjectWorld.Extensions.Spreadsheet", "objectworld.spreadsheet"),
            Load("ObjectWorld.Extensions.Charts", "objectworld.charts"),
        ]));
    });

    private static string Cells(string[] headers, IEnumerable<object[]> rows)
    {
        var parts = new List<string>();
        for (var c = 0; c < headers.Length; c++) parts.Add($"\"{(char)('A' + c)}1\":{{\"v\":\"{headers[c]}\",\"s\":1}}");
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
                parts.Add($"\"{(char)('A' + c)}{r}\":{{\"v\":{(row[c] is string s ? $"\"{s}\"" : Convert.ToString(row[c], System.Globalization.CultureInfo.InvariantCulture))}}}");
            r++;
        }
        return "{" + string.Join(",", parts) + "}";
    }

    // Made-up numbers only.
    private static string Workbook()
    {
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun"];
        int[] online = [120, 135, 150, 170, 160, 190];
        int[] store = [200, 190, 185, 180, 175, 170];
        var sales = Cells(["Month", "Online", "Store"], months.Select((m, i) => new object[] { m, online[i], store[i] }));
        var channels = Cells(["Channel", "Orders"], [["Web", 420], ["Phone", 90], ["Shop", 310], ["Partner", 140]]);
        var points = Cells(["Spend", "Revenue", "Customers"], Enumerable.Range(0, 12).Select(i =>
            new object[] { 10 + i * 7, Math.Round((10 + i * 7) * 3.1 + (i * 37) % 23 - 10, 1), 5 + i * 13 % 40 }));
        var orders = Cells(["Value"], Enumerable.Range(0, 40).Select(i => new object[] { Math.Round(20.0 + i * 29 % 61 + i * 7 % 13, 1) }));
        var load = Cells(["Load"], [[48], [55], [63], [71.5]]);
        return $$"""{"format":"objectworld-workbook","version":1,"styles":[{},{"bold":true,"fill":"#CFE2F3"}],"sheets":[{"name":"Sales","cells":{{sales}}},{"name":"Channels","cells":{{channels}}},{"name":"Points","cells":{{points}}},{"name":"Orders","cells":{{orders}}},{"name":"Load","cells":{{load}}}]}""";
    }

    private static ObjectId Id(int n) => new(Guid.Parse($"c4a27e10-0000-4000-8000-{n:D12}"));

    private static readonly (string Name, string Kind, string Range, string Title, (string Key, object Value)[] Props)[] Charts =
    [
        ("Column", "column", "Sales!A1:C7", "Sales by month", [("xColumn", "Month"), ("yColumns", "Online"), ("showValues", true)]),
        ("Bar", "bar", "Sales!A1:C7", "Sales by month (bars)", [("xColumn", "Month"), ("yColumns", "Online")]),
        ("Line", "line", "Sales!A1:C7", "Sales trend", [("xColumn", "Month"), ("yColumns", "Online, Store")]),
        ("Area", "area", "Sales!A1:C7", "Sales area", [("xColumn", "Month"), ("yColumns", "Online")]),
        ("Stacked", "stackedColumn", "Sales!A1:C7", "Both channels together", [("xColumn", "Month"), ("yColumns", "Online, Store")]),
        ("Pie", "pie", "Channels!A1:B5", "Orders by channel", [("xColumn", "Channel"), ("yColumns", "Orders")]),
        ("Donut", "donut", "Channels!A1:B5", "Orders by channel (donut)", [("xColumn", "Channel"), ("yColumns", "Orders")]),
        ("Scatter", "scatter", "Points!A1:C13", "Revenue by spend", [("xColumn", "Spend"), ("yColumns", "Revenue")]),
        ("Bubble", "bubble", "Points!A1:C13", "Revenue by spend, sized by customers", [("xColumn", "Spend"), ("yColumns", "Revenue"), ("sizeColumn", "Customers")]),
        ("Histogram", "histogram", "Orders!A1:A41", "Order values", [("yColumns", "Value"), ("bins", 8L)]),
        ("Gauge", "gauge", "Load!A1:A5", "Server load", [("yColumns", "Load"), ("min", 0.0), ("max", 100.0), ("bands", "60,85")]),
        ("Stat", "stat", "Load!A1:A5", "Load now", [("yColumns", "Load")]),
    ];

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("c4a27e10-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Charts sample")));
        Add(10, "spreadsheet.spreadsheet", "ChartData", ("workbook", Workbook().ReplaceLineEndings("\n")));
        for (var i = 0; i < Charts.Length; i++)
        {
            var (name, kind, range, title, props) = Charts[i];
            Add(100 + i, "spreadsheet.range", name + "Data", ("range", range), ("header", true));
            world.ExecuteOrThrow(new SetReferenceCommand(Id(100 + i), "workbook", Id(10)));
            Add(200 + i, "charts.chart", name, [(PropertyKeys.X, 20.0 + i % 4 * 340), (PropertyKeys.Y, 20.0 + i / 4 * 250), (PropertyKeys.Width, 320.0), (PropertyKeys.Height, 230.0),
                ("kind", kind), ("title", title), .. props]);
            world.ExecuteOrThrow(new SetReferenceCommand(Id(200 + i), "source", Id(100 + i)));
        }
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types, world.Contents);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "charts.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/charts.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_Loads_WithOneChartOfEveryKind()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);
        var kinds = loaded.Snapshot.Objects.Values.Where(o => o.TypeKey == "charts.chart").Select(o => o.GetProperty("kind").AsString()).ToHashSet();
        Assert.Superset(new HashSet<string>(["column", "bar", "line", "area", "stackedColumn", "pie", "donut", "scatter", "bubble", "histogram", "gauge", "stat"]), kinds);
        Assert.Equal(12, kinds.Count);
        Assert.All(loaded.Snapshot.Objects.Values.Where(o => o.TypeKey == "charts.chart"), c => Assert.True(c.References.ContainsKey("source")));
    }
}
