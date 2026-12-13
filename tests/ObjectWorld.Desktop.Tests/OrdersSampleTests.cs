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
/// The orders sample (samples/orders.oworld.json): PostgreSQL connection, parameterised query, a
/// grid showing its results, a refresh button and a status filter. Generated deterministically here,
/// because it needs the PostgreSQL and data grid extensions loaded; regenerate with
/// OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class OrdersSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "orders", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Postgres", "objectworld.postgres"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0b1ec701-0000-4000-8000-{n:D12}"));

    private const string Workspace = """
        // Orders sample. Needs the PostgreSQL and Data grid extensions, a database created with
        // samples/orders-postgres.sql, and a secret named "orders-db" (Tools → Secrets).
        var orders = World.Find<SqlQueryObject>("Open orders");
        var result = await orders.RunAsync(CancellationToken);
        $"{result} — total {Enumerable.Range(0, result.RowCount).Sum(r => result.GetValue(r, "total").AsDouble()):N2}"
        """;

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0b1ec701-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Create(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id),
                InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Ref(int from, string name, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), name, Id(to)));
        void Behave(int on, string slot, string source) => world.ExecuteOrThrow(new BindBehaviorCommand(Id(on), slot, source.ReplaceLineEndings("\n")));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Orders sample")));
        Create(10, TypeKeys.Note, "Read me",
            (PropertyKeys.X, 20), (PropertyKeys.Y, 20), (PropertyKeys.Width, 300), (PropertyKeys.Height, 190),
            (PropertyKeys.Text,
                "Orders sample (PostgreSQL)\n\n" +
                "1. Create a database with samples/orders-postgres.sql.\n" +
                "2. Tools → Secrets: add 'orders-db' with its connection string.\n" +
                "3. Select 'Orders DB' and click Test connection.\n" +
                "4. Trust this world: the grid loads (the query has autoRun on).\n" +
                "5. In Interact mode, type a status (open, shipped, cancelled) to filter; Refresh reloads."));

        Create(20, "pg.connection", "Orders DB", ("connectionString", "orders-db"));
        Create(21, "pg.query", "Open orders",
            ("sql", "SELECT id, customer, total, status, created FROM orders WHERE status = @status ORDER BY created DESC"),
            ("parameters", new Dictionary<string, object?> { ["status"] = "open" }),
            ("autoRun", true));
        Ref(21, "connection", 20);

        Create(30, "grid.datagrid", "Orders grid", (PropertyKeys.X, 340), (PropertyKeys.Y, 20), (PropertyKeys.Width, 640), (PropertyKeys.Height, 300));
        Ref(30, "source", 21);

        Create(40, TypeKeys.Button, "Refresh", (PropertyKeys.X, 20), (PropertyKeys.Y, 230), (PropertyKeys.Text, "Refresh"));
        Ref(40, "query", 21);
        Behave(40, SlotNames.Click, """await World.Get<SqlQueryObject>(Self.GetReference("query")).RunAsync(CancellationToken);""");

        Create(41, TypeKeys.TextBox, "Status filter", (PropertyKeys.X, 130), (PropertyKeys.Y, 230), (PropertyKeys.Width, 190), (PropertyKeys.Text, "open"));
        Ref(41, "query", 21);
        // autoRun re-runs the query shortly after its parameters change; no explicit RunAsync needed.
        Behave(41, SlotNames.Changed, """World.Get<SqlQueryObject>(Self.GetReference("query")).SetParameter("status", Event.Text!.Trim());""");

        Create(42, TypeKeys.Label, "Status", (PropertyKeys.X, 20), (PropertyKeys.Y, 275), (PropertyKeys.Width, 300), (PropertyKeys.Text, "Not run yet."));
        Ref(21, "status", 42);
        Behave(21, "Completed", """World.Get<LabelObject>(Self.GetReference("status")).Text = $"{Event.Data!.ToString()}";""");
        Behave(21, "Failed", """World.Get<LabelObject>(Self.GetReference("status")).Text = "Failed: " + Event.Data!.ToString();""");
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(Workspace.ReplaceLineEndings("\n")), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "orders.oworld.json");

    [Fact]
    public void Generator_IsDeterministic() => Assert.Equal(Generate(), Generate());

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/orders.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_ListsItsExtensions_AndAllBehaviorsCompile()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);

        var requires = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(SamplePath()))!["requires"]!.AsArray()
            .Select(r => r!["extension"]!.GetValue<string>()).ToList();
        Assert.Equal(["objectworld.datagrid", "objectworld.postgres"], requires);

        var compiler = Environment.Value.CreateCompiler();
        foreach (var behavior in loaded.Snapshot.Objects.Values.SelectMany(o => o.Behaviors.Values))
            Assert.True(compiler.Compile<BehaviorGlobals>(behavior.Source).Succeeded, behavior.Source);
        Assert.True(compiler.Compile<WorkspaceGlobals>(loaded.Metadata.WorkspaceText).Succeeded);

        // Without the extensions the world still opens, explaining what it needs.
        var bare = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()));
        Assert.Contains(bare.Warnings, w => w.Contains("need extension 'objectworld.postgres' 1.0.0"));
        Assert.Contains(bare.Warnings, w => w.Contains("need extension 'objectworld.datagrid' 1.1.0"));
    }
}
