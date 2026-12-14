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
/// The Git sample (samples/git.oworld.json, Spec 24): the repositories under a folder typed in, the
/// selected one's history, changes and a diff. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class GitSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "git-sample", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Git", "objectworld.git"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
    });

    private static ObjectId Id(int n) => new(Guid.Parse($"0e17a000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("0e17a000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));
        void Bind(int on, string property, string template) => world.ExecuteOrThrow(new SetBindingCommand(Id(on), property, template));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Git sample")));
        Place(20, TypeKeys.TextBox, "Folder", 20, 20, 440, 32,
            (PropertyKeys.Placeholder, "A folder holding your repositories"), (PropertyKeys.Tooltip, "A full path; press Enter"));
        Add(11, "git.repositories", "Repositories");
        Bind(11, "folder", "{Folder.text}");
        Add(12, "git.history", "History");
        Add(13, "git.changes", "Changes");

        Place(21, TypeKeys.Button, "FetchAll", 470, 20, 110, 32, (PropertyKeys.Text, "Fetch all"));
        Place(22, TypeKeys.Button, "PullAll", 590, 20, 110, 32, (PropertyKeys.Text, "Pull all"));
        foreach (var (button, action) in new[] { (21, "Fetch"), (22, "Pull") })
        {
            world.ExecuteOrThrow(new BindBehaviorCommand(Id(button), "Click", $$"""
                var failed = await World.Find<RepositoriesObject>("Repositories").{{action}}AllAsync();
                Alerts.Notify(failed.Count == 0 ? "All done." : string.Join("\\n", failed), "{{action}} all");
                """.ReplaceLineEndings("\n")));
        }

        Place(30, "grid.datagrid", "RepositoryGrid", 20, 60, 680, 260,
            ("colorRules", "behind > 0 -> orange\nuncommitted > 0 -> yellow"), ("rowActions", "Fetch, Pull"));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), "RowAction", """
            var data = (MapValue)Event.Data!;
            var path = ((MapValue)data.Entries["row"]).Entries["path"].ToString()!;
            var repositories = World.Find<RepositoriesObject>("Repositories");
            if (data.Entries["action"].ToString() == "Pull")
                await repositories.PullAsync(path);
            else
                await repositories.FetchAsync(path);
            """.ReplaceLineEndings("\n")));
        Ref(30, 11);
        Bind(12, "repository", "{RepositoryGrid.row == null ? \"\" : RepositoryGrid.row.path}");
        Bind(13, "repository", "{RepositoryGrid.row == null ? \"\" : RepositoryGrid.row.path}");

        Place(31, "grid.datagrid", "HistoryGrid", 20, 340, 680, 260);
        Ref(31, 12);
        Place(32, "grid.datagrid", "ChangeGrid", 720, 60, 360, 260);
        Ref(32, 13);
        Bind(13, "file", "{ChangeGrid.row == null ? \"\" : ChangeGrid.row.file}");
        Place(33, TypeKeys.TextBox, "Diff", 720, 340, 360, 260,
            (PropertyKeys.Multiline, true), (PropertyKeys.ReadOnly, true), (PropertyKeys.Placeholder, "Select a changed file to see its diff"));
        Bind(33, PropertyKeys.Text, "{Changes.diff}");
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "git.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/git.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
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
