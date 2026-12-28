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
/// The spreadsheet sample (samples/spreadsheet.oworld.json, Spec 40.6): a made-up household budget with two sheets, formulas, formats,
/// a name, a chart on a range, a label bound to a cell and a button that adds a generated row. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class SpreadsheetSampleTests
{
    private static readonly ManualDispatcher Dispatcher = new();

    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "spreadsheet-sample", Guid.NewGuid().ToString("N"));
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

    // Made-up numbers. Styles: 1 header, 2 money, 3 money total (bold), 4 bold.
    private const string Workbook = """
        {"format":"objectworld-workbook","version":1,"names":{"Total":"Plan!$C$8"},
         "styles":[{},{"bold":true,"fill":"#CFE2F3"},{"numFmt":"#,##0.00"},{"bold":true,"numFmt":"#,##0.00"},{"bold":true}],
         "sheets":[
          {"name":"Plan","tab":"#1A73E8","frozen":{"rows":1,"cols":0},"cols":{"A":{"w":130},"B":{"w":90},"C":{"w":90},"D":{"w":90}},"cells":{
            "A1":{"v":"Category","s":1},"B1":{"v":"Planned","s":1},"C1":{"v":"Actual","s":1},"D1":{"v":"Difference","s":1},
            "A2":{"v":"Rent"},"B2":{"v":1200,"s":2},"C2":{"v":1200,"s":2},"D2":{"f":"C2-B2","s":2},
            "A3":{"v":"Food"},"B3":{"v":400,"s":2},"C3":{"v":455.5,"s":2},"D3":{"f":"C3-B3","s":2},
            "A4":{"v":"Transport"},"B4":{"v":120,"s":2},"C4":{"v":98,"s":2},"D4":{"f":"C4-B4","s":2},
            "A5":{"v":"Fun"},"B5":{"v":150,"s":2},"C5":{"v":210.25,"s":2},"D5":{"f":"C5-B5","s":2},
            "A6":{"v":"Savings"},"B6":{"v":300,"s":2},"C6":{"v":300,"s":2},"D6":{"f":"C6-B6","s":2},
            "A7":{"v":"Extras"},"B7":{"v":50,"s":2},"C7":{"f":"SUM(Log!B2:B500)","s":2},"D7":{"f":"C7-B7","s":2},
            "A8":{"v":"Total","s":4},"B8":{"f":"SUM(B2:B7)","s":3},"C8":{"f":"SUM(C2:C7)","s":3},"D8":{"f":"C8-B8","s":3}}},
          {"name":"Log","tab":"#F29900","frozen":{"rows":1,"cols":0},"cols":{"A":{"w":160}},"cells":{
            "A1":{"v":"Item","s":1},"B1":{"v":"Amount","s":1},
            "A2":{"v":"Coffee"},"B2":{"v":3.5,"s":2},
            "A3":{"v":"Bus pass"},"B3":{"v":40,"s":2}}}]}
        """;

    private static ObjectId Id(int n) => new(Guid.Parse($"5b7e4c10-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("5b7e4c10-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Spreadsheet sample")));
        Add(10, "spreadsheet.spreadsheet", "Budget", ("workbook", Workbook.ReplaceLineEndings("\n")));
        Add(11, "spreadsheet.range", "PlanData", ("range", "Plan!A1:C7"), ("header", true));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(11), "workbook", Id(10)));

        Place(20, "spreadsheet.view", "Grid", 20, 20, 560, 360);
        world.ExecuteOrThrow(new SetReferenceCommand(Id(20), "workbook", Id(10)));
        Place(21, "charts.chart", "PlanChart", 600, 20, 420, 300,
            ("kind", "column"), ("title", "Planned and actual"), ("xColumn", "Category"), ("yColumns", "Planned, Actual"));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(21), "source", Id(11)));
        Place(22, TypeKeys.Label, "Spent", 600, 340, 420, 32);
        world.ExecuteOrThrow(new SetBindingCommand(Id(22), PropertyKeys.Text, "Spent so far: {sheet:Budget!Total}"));
        Place(23, TypeKeys.Button, "AddExpense", 20, 400, 160, 36, (PropertyKeys.Text, "Add an expense"));
        // Appends a made-up expense to the Log sheet; the Extras row of the Plan sheet sums the log, so the label and chart follow.
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(23), SlotNames.Click, """
            var log = Sheets["Budget"].Sheet("Log");
            string used = log.UsedRange;
            var row = int.Parse(used.Substring(used.LastIndexOf('B') + 1)) + 1;
            var items = new[] { "Coffee", "Bus pass", "Books", "Lunch" };
            log.Range($"A{row}:B{row}").Values = new object?[,] { { items[row % items.Length], row * 1.25 } };
            """.ReplaceLineEndings("\n")));
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types, world.Contents);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "spreadsheet.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/spreadsheet.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_Loads_AndAllBehaviorsCompile()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);

        var compiler = Environment.Value.CreateCompiler();
        foreach (var behavior in loaded.Snapshot.Objects.Values.SelectMany(o => o.Behaviors.Values))
        {
            var result = compiler.Compile<BehaviorGlobals>(behavior.Source);
            Assert.True(result.Succeeded, result.FormatErrors());
        }
    }

    [Fact]
    public void Button_AddsARow_AndTheBoundLabelFollowsTheTotal()
    {
        var environment = Environment.Value;
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), environment.Catalog.CreateTypeRegistry);
        var world = environment.Restore(loaded);
        using var session = new ScriptingSession(world, environment.CreateCompiler(), trusted: true);
        var runtimes = new ObjectRuntimeManager(world, environment.Catalog, session.Behaviors.Events, new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        GC.KeepAlive(runtimes);
        session.Start();
        var timeout = TimeSpan.FromSeconds(System.Environment.GetEnvironmentVariable("CI") is { Length: > 0 } ? 90 : 30);
        string Spent() => world.GetSnapshot(Id(22)).GetProperty(PropertyKeys.Text).AsString();

        Assert.True(Dispatcher.RunUntil(() => Spent() == "Spent so far: 2,307.25", timeout), Spent());
        session.Behaviors.Raise(Id(23), SlotNames.Click);
        Assert.True(Dispatcher.RunUntil(() => Spent() == "Spent so far: 2,312.25", timeout), Spent());
    }
}
