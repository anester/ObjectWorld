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
/// The Docker sample (samples/docker.oworld.json, Spec 23): containers and images in grids, the selected
/// container's logs and details, health and alerts. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class DockerSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "docker-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Docker", "objectworld.docker"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0d0c4e50-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0d0c4e50-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));
        const string row = "ContainerGrid.row == null ? \"\" : ContainerGrid.row.name";

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Docker sample")));
        Add(10, "docker.engine", "Docker");
        Place(20, TypeKeys.TextBox, "Label", 20, 20, 300, 32,
            (PropertyKeys.Placeholder, "Only this label, e.g. app=shop"), (PropertyKeys.Tooltip, "Empty for every container; press Enter"));
        Add(11, "docker.containers", "Containers");
        Bind(11, "labels", "{Label.text}");
        Add(12, "docker.logs", "Logs");
        Add(13, "docker.details", "Details");
        Add(14, "docker.health", "Health");
        Bind(14, "labels", "{Label.text}");
        Add(15, "docker.containers", "Images", ("kind", "images"));

        Place(30, "grid.datagrid", "ContainerGrid", 20, 60, 560, 260,
            ("colorRules", "health = unhealthy -> red\nstate = restarting -> red\nstate = exited -> gray"), ("rowActions", "Start, Stop, Restart, Remove"));
        // Refused, and says why, until the Docker object's readOnly is turned off; asks before each change.
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), "RowAction", """
            var data = (MapValue)Event.Data!;
            var name = ((MapValue)data.Entries["row"]).Entries["name"].ToString()!;
            var docker = World.Find<DockerObject>("Docker");
            switch (data.Entries["action"].ToString())
            {
                case "Start": await docker.StartAsync(name); break;
                case "Stop": await docker.StopAsync(name); break;
                case "Restart": await docker.RestartAsync(name); break;
                case "Remove": await docker.RemoveAsync(name); break;
            }
            """.ReplaceLineEndings("\n")));
        Ref(30, 11);
        Bind(12, "container", "{" + row + "}");
        Bind(13, "container", "{" + row + "}");

        Place(31, TypeKeys.StatusLight, "Light", 600, 20, 400, 32);
        Bind(31, PropertyKeys.Color, "{Health.color}");
        Bind(31, PropertyKeys.Text, "{Health.reasons}");
        Place(32, TypeKeys.AlertList, "Problems", 600, 60, 400, 260);
        Place(33, TypeKeys.LogView, "Log", 20, 340, 560, 260);
        Ref(33, 12);
        Place(34, TypeKeys.TextBox, "Inspect", 600, 340, 400, 260,
            (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true), (PropertyKeys.Placeholder, "Select a container to see its details"));
        Bind(34, PropertyKeys.Text, "{Details.details}");
        Place(35, TypeKeys.Label, "Usage", 600, 610, 400, 32);
        Bind(35, PropertyKeys.Text, "CPU {Details.cpu}%, memory {Details.memory} MB");
        Place(36, "grid.datagrid", "ImageGrid", 20, 620, 560, 220);
        Ref(36, 15);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "docker.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/docker.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
