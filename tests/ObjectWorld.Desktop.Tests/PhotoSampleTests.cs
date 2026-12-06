using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.Samples;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 7 §10: the Photo folder sample, with the Files extension loaded from its build output.</summary>
public sealed class PhotoSampleTests : IDisposable
{
    private const string OnePixelPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "photo-sample", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        // The loaded extension stays locked until the test process exits; delete what can be deleted.
        try { Directory.Delete(Path.Combine(_root, "photos"), recursive: true); } catch (IOException) { }
        try { Directory.Delete(_root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private WorldEnvironment Environment()
    {
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Files"), Path.Combine(_root, "extensions"), "objectworld.files");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version),
        ]));
    }

    [Fact]
    public void Sample_Builds_AndItsScriptsCompile()
    {
        var environment = Environment();
        var world = PhotoFolderSample.Create(environment);
        Assert.Equal(PhotoFolderSample.DefaultFolder, world.Find("Photos").GetProperty("path").AsString());
        Assert.True(world.Find("Photos").GetProperty("autoRun").AsBool()); // lists itself when the trusted sample opens
        var compiler = environment.CreateCompiler();
        foreach (var behavior in world.CaptureSnapshot().Objects.Values.SelectMany(o => o.Behaviors.Values))
            Assert.True(compiler.Compile<BehaviorGlobals>(behavior.Source).Succeeded, behavior.Source);
        Assert.True(compiler.Compile<WorkspaceGlobals>(PhotoFolderSample.Workspace).Succeeded);
    }

    [Fact]
    public void SelectingAFile_ShowsItInTheImage()
    {
        var photos = Directory.CreateDirectory(Path.Combine(_root, "photos")).FullName;
        File.WriteAllBytes(Path.Combine(photos, "one.png"), Convert.FromBase64String(OnePixelPng));
        File.WriteAllBytes(Path.Combine(photos, "two.png"), Convert.FromBase64String(OnePixelPng));
        File.WriteAllText(Path.Combine(photos, "notes.txt"), "not a photo");

        var environment = Environment();
        var shell = new ShellViewModel(() => PhotoFolderSample.Create(environment));
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        scripting.TrustWorld();
        var folder = shell.World.Find("Photos");
        folder.SetProperty("path", photos); // never the user's own Pictures in tests

        var list = shell.World.Find<ListObject>("Photo list");
        var image = shell.World.Find<ImageObject>("Photo");
        var run = shell.World.GetRuntime<Extensibility.Data.IRefreshable>(folder.Id).RefreshAsync(CancellationToken.None);
        shell.PumpUntil(() => run.IsCompleted);
        Assert.Equal(2, shell.World.GetRuntime<Extensibility.Data.IDataSource>(folder.Id).Current!.RowCount);

        list.Selected = "two.png";
        shell.RaiseObjectEvent(list.Id, SlotNames.SelectionChanged);
        shell.PumpUntil(() => image.Path.Length > 0);
        Assert.Equal(Path.Combine(photos, "two.png"), image.Path);
    }

    [Fact]
    public void Sample_IsOfferedOnlyWithTheFilesExtension()
    {
        Assert.Contains(DocumentViewModel.Samples, s => s.Key == PhotoFolderSample.Key);
        Assert.Equal(["files.folder"], PhotoFolderSample.RequiredTypes);
    }
}
