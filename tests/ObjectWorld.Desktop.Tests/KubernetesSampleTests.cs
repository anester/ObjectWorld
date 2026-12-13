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
/// The Kubernetes sample (samples/kubernetes.oworld.json, Spec 18): pods of a made-up namespace in a
/// grid, the selected pod's logs and YAML, health and alerts. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class KubernetesSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "k8s-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Kubernetes", "objectworld.kubernetes"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0b8e5000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0b8e5000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));
        const string row = "PodGrid.row == null ? \"\" : PodGrid.row.name";

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Kubernetes sample")));
        Add(10, "k8s.cluster", "Cluster", ("title", "TEST"), ("color", "green"));
        Place(20, TypeKeys.TextBox, "Namespace", 20, 20, 200, 32, (PropertyKeys.Text, "demo"), (PropertyKeys.Tooltip, "The namespace to watch; press Enter"));
        // Each also stores the namespace, so nothing looks at every namespace before its binding applies.
        Add(11, "k8s.resources", "Pods", ("namespace", "demo"));
        Bind(11, "namespace", "{Namespace.text}");
        Add(12, "k8s.logs", "Logs", ("namespace", "demo"));
        Bind(12, "namespace", "{Namespace.text}");
        Add(13, "k8s.details", "Details", ("namespace", "demo"));
        Bind(13, "namespace", "{Namespace.text}");
        Add(14, "k8s.health", "Health", ("namespace", "demo"));
        Bind(14, "namespace", "{Namespace.text}");

        Place(30, "grid.datagrid", "PodGrid", 20, 60, 560, 260, ("colorRules", "status = CrashLoopBackOff -> red\nstatus = Pending -> orange"), ("rowActions", "Delete pod"));
        // Refused, and says why, until the cluster's readOnly is turned off; asks before deleting.
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), "RowAction", """
            var data = (MapValue)Event.Data!;
            var row = (MapValue)data.Entries["row"];
            var ns = World.Find<TextBoxObject>("Namespace").Text;
            await World.Find<ClusterObject>("Cluster").DeleteAsync("pods", ns, row.Entries["name"].ToString()!);
            """.ReplaceLineEndings("\n")));
        Ref(30, 11);
        Bind(12, "pod", "{" + row + "}");
        Bind(13, "objectName", "{" + row + "}");

        Place(31, TypeKeys.StatusLight, "Light", 600, 20, 400, 32);
        Bind(31, PropertyKeys.Color, "{Health.color}");
        Bind(31, PropertyKeys.Text, "{Health.reasons}");
        Place(32, TypeKeys.AlertList, "Problems", 600, 60, 400, 260);
        Place(33, TypeKeys.LogView, "Log", 20, 340, 560, 260);
        Ref(33, 12);
        Place(34, TypeKeys.TextBox, "Yaml", 600, 340, 400, 260, (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true), (PropertyKeys.Placeholder, "Select a pod to see its YAML"));
        Bind(34, PropertyKeys.Text, "{Details.yaml}");
        Place(35, "k8s.secretform", "Secret", 20, 620, 560, 260);
        // Set its folder to a folder of your own PowerShell scripts.
        Place(36, TypeKeys.ScriptRunner, "Scripts", 600, 620, 400, 260);
        Place(37, TypeKeys.LogView, "ScriptOutput", 1020, 620, 420, 260);
        Ref(37, 36);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "kubernetes.oworld.json");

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
