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
/// The cluster dashboard sample (samples/k8s-dashboard.oworld.json): watches whatever cluster
/// kubectl's current context points at, with nothing to fill in. Regenerate with
/// OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class KubernetesDashboardSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "k8s-dashboard", Guid.NewGuid().ToString("N"));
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

    private static ObjectId Id(int n) => new(Guid.Parse($"c1d5b0a4-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("c1d5b0a4-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Set(ObjectId id, string key, object value) => world.ExecuteOrThrow(new SetPropertyCommand(id, key, WorldValue.FromObject(value)));
        void Add(int id, string type, string name, int parent, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, parent == 0 ? null : Id(parent), Id(id),
                props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, int parent, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, parent, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        // A docked object takes its width (left, right) or height (top, bottom) from here.
        void Dock(int id, string type, string name, int parent, string dock, double size, params (string Key, object Value)[] props) =>
            Place(id, type, name, parent, 0, 0, size, size, [(PropertyKeys.Dock, dock), .. props]);
        void Source(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));
        const string bad = "status = CrashLoopBackOff -> red\nstatus = ImagePullBackOff -> red\nstatus = ErrImagePull -> red\nstatus = Error -> red\nstatus = Pending -> orange";

        Set(world.RootId, PropertyKeys.Title, "Cluster dashboard");
        Set(world.RootId, PropertyKeys.DesktopSize, DesktopSizes.Stretch);

        // ---- The cluster and what is watched. An empty context is kubectl's current one. ----
        Add(10, "k8s.cluster", "Cluster", 0, ("title", "Cluster"));
        string[] kinds = ["namespaces", "pods", "deployments", "events", "nodes"];
        string[] names = ["Namespaces", "Pods", "Deployments", "Events", "Nodes"];
        for (var i = 0; i < kinds.Length; i++)
        {
            Add(11 + i, "k8s.resources", names[i], 0, ("kind", kinds[i]));
            if (kinds[i] is "pods" or "deployments" or "events")
                Bind(11 + i, "namespace", "{Namespace.selected}");
        }
        Add(16, "k8s.health", "Health", 0);
        Bind(16, "namespace", "{Namespace.selected}");
        Add(17, "k8s.logs", "Logs", 0);
        Add(18, "k8s.details", "Details", 0);
        Bind(17, "namespace", "{PodGrid.row == null ? \"\" : PodGrid.row.@namespace}");
        Bind(17, "pod", "{PodGrid.row == null ? \"\" : PodGrid.row.name}");
        Bind(18, "namespace", "{PodGrid.row == null ? \"\" : PodGrid.row.@namespace}");
        Bind(18, "objectName", "{PodGrid.row == null ? \"\" : PodGrid.row.name}");

        // ---- The bar along the top: namespace and health. ----
        Dock(20, TypeKeys.Panel, "Bar", 2, DockModes.Top, 84, (PropertyKeys.Title, "Namespace and health"));
        Place(21, TypeKeys.Dropdown, "Namespace", 20, 12, 12, 260, 32, (PropertyKeys.Placeholder, "All namespaces"));
        Bind(21, PropertyKeys.Items, "{Namespaces.name}");
        Place(22, TypeKeys.Button, "AllNamespaces", 20, 284, 10, 130, 36, (PropertyKeys.Text, "All namespaces"));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(22), SlotNames.Click, "World.Find<DropdownObject>(\"Namespace\").Selected = \"\";"));
        Place(23, TypeKeys.StatusLight, "Light", 20, 440, 14, 360, 28);
        Bind(23, PropertyKeys.Color, "{Health.color}");
        Bind(23, PropertyKeys.Text, "{Health.color == \"green\" ? \"All well\" : Health.color == \"red\" ? \"Problems: see Alerts\" : Health.color == \"orange\" ? \"Warnings: see Alerts\" : \"Checking…\"}");

        // ---- Four pages filling the rest. ----
        Dock(30, TypeKeys.Tabs, "Views", 2, DockModes.Fill, 400,
            (PropertyKeys.TabTitles, WorldValue.List(WorldValue.Of("Overview"), WorldValue.Of("Pods"), WorldValue.Of("Events"), WorldValue.Of("Nodes"))));

        Dock(31, TypeKeys.Panel, "Totals", 30, DockModes.Top, 148, (PropertyKeys.Title, "Totals"));
        void Tile(int id, string name, string label, int source, double x, string aggregate, string column = "")
        {
            Place(id, TypeKeys.StatTile, name, 31, x, 12, 180, 96, (PropertyKeys.Label, label), (PropertyKeys.Aggregate, aggregate), (PropertyKeys.Column, column));
            Source(id, source);
        }
        Tile(32, "PodCount", "Pods", 12, 12, StatAggregates.Count);
        Tile(33, "RestartCount", "Restarts", 12, 204, StatAggregates.Sum, "restarts");
        Tile(34, "DeploymentCount", "Deployments", 13, 396, StatAggregates.Count);
        Tile(35, "NodeCount", "Nodes", 15, 588, StatAggregates.Count);
        Dock(36, TypeKeys.AlertList, "Problems", 30, DockModes.Left, 480);
        Dock(37, "grid.datagrid", "DeploymentGrid", 30, DockModes.Fill, 300, ("colorRules", "ready = false -> red"));
        Source(37, 13);

        Dock(40, "grid.datagrid", "PodGrid", 30, DockModes.Top, 320, ("colorRules", bad), ("keyColumn", "name"), (PropertyKeys.Tab, 1));
        Source(40, 12);
        Dock(41, TypeKeys.LogView, "Log", 30, DockModes.Left, 720, (PropertyKeys.Tab, 1));
        Source(41, 17);
        Dock(42, TypeKeys.TextBox, "PodEvents", 30, DockModes.Top, 110, (PropertyKeys.Tab, 1),
            (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true), (PropertyKeys.Placeholder, "The selected pod's events"));
        Bind(42, PropertyKeys.Text, "{Details.events}");
        Dock(43, TypeKeys.TextBox, "Yaml", 30, DockModes.Fill, 300, (PropertyKeys.Tab, 1),
            (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true), (PropertyKeys.Placeholder, "Select a pod to see its YAML and logs"));
        Bind(43, PropertyKeys.Text, "{Details.yaml}");

        Dock(50, "grid.datagrid", "EventGrid", 30, DockModes.Fill, 300, ("colorRules", "type = Warning -> orange"), (PropertyKeys.Tab, 2));
        Source(50, 14);
        Dock(60, "grid.datagrid", "NodeGrid", 30, DockModes.Fill, 300, ("colorRules", "ready = false -> red"), (PropertyKeys.Tab, 3));
        Source(60, 15);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "k8s-dashboard.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/k8s-dashboard.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
