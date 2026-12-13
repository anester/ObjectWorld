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
/// The observability sample (samples/observability.oworld.json, Spec 20): made-up queues, a rate
/// chart, logs and alerts from servers on this computer. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class ObservabilitySampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "obs-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Observability", "objectworld.observability"),
            Load("ObjectWorld.Extensions.Charts", "objectworld.charts"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0b5e7000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0b5e7000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Observability sample")));
        Add(10, "obs.rabbitmq", "Queues", ("address", "http://127.0.0.1:15672"), ("authSecret", "rabbitmq"), ("thresholds", "orders > 1000 for 5"));
        Add(11, "obs.prometheus", "Rate", ("address", "http://127.0.0.1:9090"), ("query", "sum by (job) (rate(http_requests_total[5m]))"), ("mode", "range"));
        Add(12, "obs.promalerts", "ServerAlerts", ("address", "http://127.0.0.1:9090"));
        Add(13, "obs.loki", "ShopLog", ("address", "http://127.0.0.1:3100"), ("query", "{app=\"shop\"}"));
        Place(20, "grid.datagrid", "QueueGrid", 20, 20, 600, 240);
        Ref(20, 10);
        Place(21, "chart.chart", "RateChart", 640, 20, 480, 240, ("kind", "time"), ("seriesColumn", "series"));
        Ref(21, 11);
        Place(22, TypeKeys.LogView, "Log", 20, 280, 600, 280);
        Ref(22, 13);
        Place(23, TypeKeys.AlertList, "Problems", 640, 280, 480, 280);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "observability.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/observability.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
