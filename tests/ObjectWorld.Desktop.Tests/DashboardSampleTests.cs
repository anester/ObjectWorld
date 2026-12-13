using Avalonia.Headless.XUnit;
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
/// The dashboard sample (samples/dashboard.oworld.json, Spec 17): made-up services in text tables, a
/// grid with a bound filter, bound labels, a status light, a time chart, a log and alerts. Generated
/// here because it needs the data grid and charts extensions; regenerate with
/// OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class DashboardSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "dashboard", Guid.NewGuid().ToString("N"));
        ExtensionSource Load(string project, string id)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
        }
        return new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            Load("ObjectWorld.Extensions.Charts", "objectworld.charts"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"da5b0a4d-0000-4000-8000-{n:D12}"));

    private const string Pods = """
        name,status,restarts
        shop-web-1,Running,0
        shop-web-2,Running,1
        shop-api-1,Running,0
        mail-worker-1,Failed,6
        billing-job-1,Pending,0
        """;

    private static string Load()
    {
        var lines = new List<string> { "at,service,cpu" };
        for (var minute = 0; minute <= 55; minute += 5)
        {
            lines.Add($"2026-01-05T10:{minute:D2}:00Z,shop,{20 + minute * 7 % 31}");
            lines.Add($"2026-01-05T10:{minute:D2}:00Z,mail,{10 + minute * 3 % 17}");
        }
        return string.Join('\n', lines);
    }

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("da5b0a4d-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Create(int id, string type, string name, double x, double y, double width, double height, params (string Key, object? Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props
                .Concat([(PropertyKeys.X, (object?)x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height)])
                .ToDictionary(p => p.Item1, p => WorldValue.FromObject(p.Item2))));
        void Table(int id, string name, string csv) => world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.TextTable, name, Id: Id(id),
            InitialProperties: new Dictionary<string, WorldValue> { ["csv"] = WorldValue.Of(csv.ReplaceLineEndings("\n")) }));
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Behave(int on, string slot, string source) => world.ExecuteOrThrow(new BindBehaviorCommand(Id(on), slot, source.ReplaceLineEndings("\n")));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Dashboard sample")));
        Table(10, "Pods", Pods);
        Table(11, "Load", Load());

        Create(20, TypeKeys.TextBox, "Find", 20, 20, 200, 32, (PropertyKeys.Placeholder, "Filter pods"), (PropertyKeys.ChangeOn, TextChangeModes.Keystroke), (PropertyKeys.Tooltip, "Type to filter the grid"));
        Create(21, "grid.datagrid", "PodGrid", 20, 60, 440, 220, ("colorRules", "status = Failed -> red\nstatus = Pending -> orange"));
        Ref(21, 10);
        Bind(21, "filter", "{Find.text}");

        Create(30, TypeKeys.StatusLight, "Health", 480, 20, 460, 32);
        Bind(30, PropertyKeys.Text, """{PodGrid.row == null ? "Select a pod" : $"{PodGrid.row.name}: {PodGrid.row.status}"}""");
        Bind(30, PropertyKeys.Color, """{PodGrid.row == null ? "gray" : PodGrid.row.status == "Running" ? "green" : "red"}""");
        Create(31, TypeKeys.Button, "Restart", 480, 60, 140, 32, (PropertyKeys.Text, "Restart pod"), (PropertyKeys.Tooltip, "Select a pod first"));
        Bind(31, PropertyKeys.Enabled, "{PodGrid.row != null}");
        Behave(31, SlotNames.Click, """
            var pod = World.Find<StatusLightObject>("Health").Text;
            if (await Confirm($"Pretend to restart {pod}?", "Restart"))
            {
                World.Find<LogViewObject>("Activity").Append($"{DateTime.Now:HH:mm:ss} INFO restart requested for {pod}");
                Notify($"Restart requested for {pod}", "Dashboard");
            }
            """);
        Create(32, TypeKeys.Button, "Raise alert", 630, 60, 140, 32, (PropertyKeys.Text, "Raise alert"));
        Behave(32, SlotNames.Click, """
            Alerts.Raise(AlertSeverity.Critical, "mail-worker is failing", "6 restarts in the last hour", key: "mail");
            World.Find<LogViewObject>("Activity").Append($"{DateTime.Now:HH:mm:ss} ERROR mail-worker is failing");
            """);
        Create(33, TypeKeys.Button, "Resolve", 780, 60, 140, 32, (PropertyKeys.Text, "Resolve"));
        Behave(33, SlotNames.Click, """Alerts.Clear("mail");""");

        Create(40, TypeKeys.AlertList, "Problems", 480, 100, 460, 180);
        Behave(40, SlotNames.AlertSelected, """World.Find<TextBoxObject>("Find").Text = "mail";""");
        Create(41, "charts.chart", "Cpu", 20, 300, 440, 280, ("kind", "time"), ("seriesColumn", "service"), (PropertyKeys.Title, "CPU % by service"));
        Ref(41, 11);
        Create(42, TypeKeys.LogView, "Activity", 480, 300, 460, 280);
        Behave(1, SlotNames.Started, """
            var log = World.Find<LogViewObject>("Activity");
            log.Append("10:00:00 INFO dashboard opened");
            log.Append("10:00:01 WARN billing-job-1 is waiting for a node");
            """);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "dashboard.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/dashboard.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
}
