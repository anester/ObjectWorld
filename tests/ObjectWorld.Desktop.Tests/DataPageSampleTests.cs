using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.Samples;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The data page sample (samples/data-page.oworld.json, Spec 44.15); regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.</summary>
public class DataPageSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "data-page", Guid.NewGuid().ToString("N"));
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
            Load("ObjectWorld.Extensions.Postgres", "objectworld.postgres"), Load("ObjectWorld.Extensions.MsSql", "objectworld.mssql"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"), Load("ObjectWorld.Extensions.SqlTools", "objectworld.sqltools"),
        ]));
    });

    private static byte[] Generate()
    {
        var world = DataPageSample.Create(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(),
            new WorldMetadata(DataPageSample.Workspace.ReplaceLineEndings("\n")), DateTimeOffset.UnixEpoch, world.Types, world.Contents);
    }

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var path = Path.Combine(SampleWorldTests.RepoRoot(), "samples", DataPageSample.FileName);
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.Equal(generated, File.ReadAllBytes(path));
    }

    [Fact]
    public void Sample_LoadsWithoutWarnings_AndItsMapAndWorkspaceAreRight()
    {
        var loaded = WorldDocumentSerializer.Deserialize(Generate(), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);
        Assert.Null(DataPageSample.Map.Check());
        Assert.True(Environment.Value.CreateCompiler().Compile<WorkspaceGlobals>(DataPageSample.Workspace).Succeeded);
    }
}
