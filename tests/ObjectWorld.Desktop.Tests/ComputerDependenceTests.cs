using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 42.7: what stays on this computer is said in the inspector and before an export, which is never blocked.</summary>
public sealed class ComputerDependenceTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "depends", Guid.NewGuid().ToString("N"))).FullName;
    private readonly FakeDialogs _dialogs = new();
    private readonly WorldEnvironment _environment = new(new ManualDispatcher(), ExtensionCatalog.Build([BuiltInTypesExtension.Source, FilesTypes.Value]));
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly DocumentViewModel _document;

    private static readonly Lazy<ExtensionSource> FilesTypes = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "depends-extension", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Files"), root, "objectworld.files");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    public ComputerDependenceTests()
    {
        _shell = new ShellViewModel(() => _environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _document = new DocumentViewModel(_shell, _scripting, new WorldLibrary(Path.Combine(_root, "library"), registryFactory: _environment.Catalog.CreateTypeRegistry), _dialogs, environment: _environment);
        Assert.True(_document.New());
    }

    public void Dispose()
    {
        _document.Dispose();
        _scripting.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private ObjectId Create(string type, string name, string? path)
    {
        var id = _shell.World.ExecuteOrThrow(new CreateObjectCommand(type, name)).ObjectId!.Value;
        if (path is not null)
            _shell.World.ExecuteOrThrow(new SetPropertyCommand(id, PropertyKeys.Path, WorldValue.Of(path)));
        return id;
    }

    private async Task<string?> ExportAsync(bool goOn = true)
    {
        _dialogs.Asked.Clear();
        var file = Path.Combine(_root, $"{Guid.NewGuid():N}.oworld.json");
        if (goOn)
            _dialogs.SavePaths.Enqueue(file);
        _dialogs.Confirms.Clear();
        _dialogs.Confirms.Enqueue(goOn);
        Assert.Equal(goOn, await _document.ExportAsync());
        Assert.Equal(goOn, File.Exists(file));
        return _dialogs.Asked.SingleOrDefault();
    }

    [Fact]
    public async Task Export_lists_the_objects_and_the_folders_asked_for_and_goes_on()
    {
        Create(TypeKeys.Image, "Empty picture", null);
        Assert.Null(await ExportAsync());

        Create(TypeKeys.Image, "Logo", @"C:\Pictures\logo.png");
        Create("files.file", "Orders", @"C:\Data\orders.csv");
        var app = _shell.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(app, PropertyKeys.Title, WorldValue.Of("Player")));
        Assert.True(_shell.EditApp(app));
        Create("files.folder", "Covers", @"%USERPROFILE%\Covers");
        _shell.CloseAppEditor();
        foreach (var (on, mount) in new[] { (_shell.World.RootId, new MountDeclaration { Name = "Pictures" }), (app, new MountDeclaration { Name = "Music", Purpose = "Songs to play", Required = true }) })
            _shell.World.ExecuteOrThrow(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write([mount]))));

        var said = (await ExportAsync())!;
        Assert.Contains("3 objects use files or folders on this computer that won't travel", said);
        Assert.Contains("Logo (Image)", said);
        Assert.Contains("Orders (File)", said);
        Assert.Contains("Covers (Folder) in the app 'Player'", said);
        Assert.DoesNotContain("Empty picture", said);
        Assert.Contains("• Pictures", said);
        Assert.Contains("Music (required) in the app 'Player': Songs to play", said);
        Assert.Equal(said, await ExportAsync(goOn: false)); // it is a question, so Cancel cancels
    }

    [Fact]
    public void The_inspector_says_it_under_the_path_until_a_file_of_the_world_is_used()
    {
        var image = Create(TypeKeys.Image, "Logo", null);
        _shell.SelectedId = image;
        string? Note() => _shell.Inspector.Properties.Single(p => p.Key == PropertyKeys.Path).Note;
        Assert.Null(Note());
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(image, PropertyKeys.Path, WorldValue.Of(@"C:\Pictures\logo.png")));
        Assert.Equal(InspectorViewModel.DependsNote, Note());
        var file = _shell.World.ExecuteOrThrow(new Core.Files.CreateFileCommand(null, "logo.png", _shell.World.Contents.Add(new MemoryStream([1])), "picture", DateTimeOffset.UnixEpoch)).FileId!.Value;
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(image, PropertyKeys.WorldFile, WorldValue.Of(new Core.Files.FileReference(file).ToString())));
        Assert.Null(Note());

        _shell.SelectedId = Create("files.folder", "Covers", @"C:\Covers");
        Assert.Equal(InspectorViewModel.DependsNote, Note());
    }
}
