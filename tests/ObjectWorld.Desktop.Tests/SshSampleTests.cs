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
/// The SSH sample (samples/ssh.oworld.json, Spec 26): a server's disks, services, log and health, and a
/// saved command. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class SshSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "ssh-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Ssh", "objectworld.ssh"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"055b0000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("055b0000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("SSH sample")));
        void Host(int on) => world.ExecuteOrThrow(new SetReferenceCommand(Id(on), "host", Id(10)));
        Place(20, TypeKeys.TextBox, "Address", 20, 20, 320, 32,
            (PropertyKeys.Placeholder, "A name from your SSH config, or user@host"), (PropertyKeys.Tooltip, "The server; press Enter"));
        Add(10, "ssh.host", "Server");
        Bind(10, "host", "{Address.text}");
        Add(11, "ssh.status", "Disks");
        Add(12, "ssh.status", "Services", ("kind", "services"));
        Add(13, "ssh.log", "Journal");
        Add(14, "ssh.health", "Health");
        Add(15, "ssh.command", "DiskUse", ("command", "du -sh -- \"$folder\""));
        foreach (var on in new[] { 11, 12, 13, 14, 15 })
            Host(on);

        Place(30, "grid.datagrid", "DiskGrid", 20, 60, 480, 200, ("colorRules", "percent >= 90 -> red"));
        Ref(30, 11);
        Place(31, "grid.datagrid", "ServiceGrid", 20, 280, 480, 320, ("colorRules", "active = failed -> red"), ("rowActions", "Restart"));
        // Refused, and says why, until the host's readOnly is turned off; asks before restarting.
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(31), "RowAction", """
            var data = (MapValue)Event.Data!;
            var unit = ((MapValue)data.Entries["row"]).Entries["unit"].ToString()!;
            await World.Find<SshHostObject>("Server").RestartServiceAsync(unit);
            """.ReplaceLineEndings("\n")));
        Ref(31, 12);
        Bind(13, "service", "{ServiceGrid.row == null ? \"\" : ServiceGrid.row.unit}");

        Place(32, TypeKeys.StatusLight, "Light", 360, 20, 500, 32);
        Bind(32, PropertyKeys.Color, "{Health.color}");
        Bind(32, PropertyKeys.Text, "{Health.reasons}");
        Place(33, TypeKeys.AlertList, "Problems", 520, 60, 360, 200);
        Place(34, TypeKeys.LogView, "Log", 520, 280, 560, 320);
        Ref(34, 13);

        Place(40, TypeKeys.TextBox, "Folder", 20, 620, 320, 32, (PropertyKeys.Text, "/var/log"));
        Place(41, TypeKeys.Button, "Measure", 360, 620, 140, 32, (PropertyKeys.Text, "Measure folder"));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(41), "Click", """
            var folder = World.Find<TextBoxObject>("Folder").Text;
            await World.Find<CommandObject>("DiskUse").RunAsync(new Dictionary<string, string> { ["folder"] = folder });
            """.ReplaceLineEndings("\n")));
        Place(42, TypeKeys.TextBox, "Result", 520, 620, 560, 120, (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true));
        Bind(42, PropertyKeys.Text, "{DiskUse.output}");
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "ssh.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/ssh.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
