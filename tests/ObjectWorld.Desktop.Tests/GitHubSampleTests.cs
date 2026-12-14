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
/// The GitHub sample (samples/github.oworld.json, Spec 25): runs of the repositories typed in, the
/// selected run's jobs and a job's log, alerts. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class GitHubSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "github-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.GitHub", "objectworld.github"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0917b000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0917b000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("GitHub sample")));
        // Set tokenSecret to a secret of your own for private repositories, logs and higher limits.
        Add(10, "github.connection", "GitHub");
        Place(20, TypeKeys.TextBox, "Repositories", 20, 20, 560, 32,
            (PropertyKeys.Placeholder, "owner/name, owner/name"), (PropertyKeys.Tooltip, "The repositories to watch; press Enter"));
        Add(11, "github.runs", "Runs");
        Bind(11, "repositories", "{Repositories.text}");
        Add(12, "github.jobs", "Jobs");
        Add(13, "github.joblog", "JobLog");

        Place(30, "grid.datagrid", "RunGrid", 20, 60, 760, 260,
            ("colorRules", "result = failure -> red\nresult = in_progress -> orange\nresult = success -> green"), ("rowActions", "Re-run failed, Re-run all, Cancel"));
        // Refused, and says why, until the GitHub object's readOnly is turned off; asks before each change.
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), "RowAction", """
            var data = (MapValue)Event.Data!;
            var row = (MapValue)data.Entries["row"];
            var repository = row.Entries["repository"].ToString()!;
            var run = long.Parse(row.Entries["id"].ToString()!);
            var github = World.Find<GitHubObject>("GitHub");
            switch (data.Entries["action"].ToString())
            {
                case "Re-run failed": await github.RerunFailedAsync(repository, run); break;
                case "Re-run all": await github.RerunAsync(repository, run); break;
                case "Cancel": await github.CancelAsync(repository, run); break;
            }
            """.ReplaceLineEndings("\n")));
        Ref(30, 11);
        Bind(12, "repository", "{RunGrid.row == null ? \"\" : RunGrid.row.repository}");
        Bind(12, "run", "{RunGrid.row == null ? \"\" : RunGrid.row.id}");
        Place(31, "grid.datagrid", "JobGrid", 20, 340, 560, 260, ("colorRules", "result = failure -> red"));
        Ref(31, 12);
        Bind(13, "repository", "{RunGrid.row == null ? \"\" : RunGrid.row.repository}");
        Bind(13, "job", "{JobGrid.row == null ? \"\" : JobGrid.row.jobId}");

        Place(32, TypeKeys.Label, "Limit", 600, 20, 400, 32);
        Bind(32, PropertyKeys.Text, "{Runs.rateLimit}");
        Place(33, TypeKeys.AlertList, "Problems", 800, 60, 300, 260);
        Place(34, TypeKeys.LogView, "Log", 600, 340, 500, 260);
        Ref(34, 13);
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "github.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/github.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
