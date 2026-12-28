using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Files that open together in one window of the app (Spec 43 §6), with a view that only writes down what it is given.</summary>
public sealed class FileSetTests : IDisposable
{
    private sealed class Reel : IFileSetView
    {
        public List<IFileItem> Files { get; } = [];
        public int Shows { get; private set; }
        public bool Disposed { get; private set; }
        public Control Control { get; } = new TextBlock { Text = "reel" };

        public void Show(IReadOnlyList<IFileItem> files)
        {
            if (files.Any(f => f.Name == "break.ree"))
                throw new InvalidOperationException("torn");
            Files.Clear();
            Files.AddRange(files);
            Shows++;
        }

        public string Names => string.Join(",", Files.Select(f => f.Name));
        public void Dispose() => Disposed = true;
    }

    private sealed class Extension(List<Reel> made) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => builder
            .AddFileType(new FileTypeDefinition("demo.reel", "Reel", ["ree"]))
            .AddFileSetView(new FileSetViewDefinition("reel", "Projector", "Project", ["demo.reel"], () =>
            {
                made.Add(new Reel());
                return made[^1];
            }));
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "file-sets", Guid.NewGuid().ToString("N"));
    private readonly List<Reel> _made = [];
    private readonly ShellViewModel _shell;
    private readonly MainWindow _window;

    public FileSetTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("demo", new Extension(_made))]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        var scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _window = new MainWindow(_shell, scripting, environment.CreateRenderers(), TestApp.CreateDocument(_shell, scripting, environment), environment);
        _window.Show();
    }

    public void Dispose()
    {
        _window.CloseAndFlush();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private FilesViewModel Files => _window.FilesModel;

    private FileId Create(string name, FileId? parent = null, string text = "x") =>
        _shell.World.ExecuteOrThrow(new CreateFileCommand(parent, name, _shell.World.Contents.Add(Encoding.UTF8.GetBytes(text)), name.EndsWith(".ree", StringComparison.Ordinal) ? "demo.reel" : "text", DateTimeOffset.UtcNow)).FileId!.Value;

    private FileId Folder(string name) => _shell.World.ExecuteOrThrow(new CreateFolderCommand(null, name, DateTimeOffset.UtcNow)).FileId!.Value;

    private static string Read(IFileItem file)
    {
        Assert.True(file.TryOpenRead(out var stream));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [AvaloniaFact]
    public void Files_of_the_world_open_in_one_window_that_is_used_again()
    {
        var a = Create("a.ree", text: "first");
        var b = Create("b.ree");
        var other = Create("c.txt");
        var folder = Folder("Reels");
        Create("z.ree", folder);
        Create("y.ree", folder);
        Create("note.txt", folder);

        Files.Open(a);
        var window = Assert.Single(_window.FileWindows.SetWindows);
        Assert.Equal("Projector", window.Title);
        var reel = Assert.Single(_made);
        Assert.Equal("a.ree", reel.Names);
        Assert.Equal("first", Read(reel.Files[0]));

        var view = Assert.Single(Files.Sets!.All);
        Files.Select([folder, b, other, a]);
        Assert.Equal(4, Files.SelectedFor(view).Count);
        Files.OpenTogether(view);
        Assert.Equal("y.ree,z.ree,a.ree,b.ree", reel.Names); // as the list has them
        Assert.Same(window, Assert.Single(_window.FileWindows.SetWindows));

        Files.Select([b, a, other]);
        Files.OpenSelection(); // Enter
        Assert.Equal(("a.ree,b.ree", 3), (reel.Names, reel.Shows));
        Assert.Single(_window.FileWindows.Open); // the text has its own

        Files.Select([other]);
        Assert.Empty(Files.SelectedFor(view));
        window.Close();
        Assert.True(reel.Disposed);
        Files.Open(a);
        Assert.Equal(2, _made.Count);
        _window.Document.New();
        Dispatcher.UIThread.RunJobs();
        Assert.True(_made[1].Disposed); // with its world
        Assert.Empty(_window.FileWindows.SetWindows);
    }

    [AvaloniaFact]
    public void A_view_that_fails_says_so_in_its_window()
    {
        Files.Open(Create("break.ree"));
        Assert.Contains("torn", Assert.IsType<TextBlock>(Assert.Single(_window.FileWindows.SetWindows).Content).Text);
    }

    [AvaloniaFact]
    public async Task Files_of_the_users_own_folders_open_without_any_world_knowing()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Mine", "More"));
        File.WriteAllText(Path.Combine(_root, "Mine", "one.ree"), "one");
        File.WriteAllText(Path.Combine(_root, "Mine", "More", "3.ree"), "three");
        File.WriteAllText(Path.Combine(_root, "Mine", "More", "2.ree"), "two");
        File.WriteAllText(Path.Combine(_root, "Mine", "More", "x.txt"), "no");
        var changes = 0;
        _shell.World.Changed += (_, _) => changes++;
        var logged = _shell.World.Diagnostics.Entries.Count;
        var mounts = _window.PersonalMounts;
        mounts.Choose(new PersonalMount("Mine", Path.Combine(_root, "Mine")));
        await mounts.Loading;

        mounts.Selection = [.. mounts.Rows.Where(r => r.Name == "one.ree")];
        await mounts.OpenAsync();
        var reel = Assert.Single(_made);
        Assert.Equal(("one.ree", "one"), (reel.Names, Read(reel.Files[0])));
        Assert.All(reel.Files, f => Assert.True(f.IsMounted));
        Assert.DoesNotContain("one", reel.Files[0].Reference);
        Assert.Null(_shell.World.FindFile(reel.Files[0].Reference));
        var old = reel.Files[0];

        mounts.Selection = [.. mounts.Rows];
        var view = Assert.Single(mounts.Sets!.All);
        Assert.True(mounts.CanOpenTogether(view));
        await mounts.OpenTogetherAsync(view);
        Assert.Equal("2.ree,3.ree,one.ree", reel.Names);
        Assert.Equal((0, logged), (changes, _shell.World.Diagnostics.Entries.Count));

        // It is the app's window: another folder or another world doesn't touch it.
        mounts.Choose(null);
        _window.Document.New();
        Dispatcher.UIThread.RunJobs();
        Assert.False(reel.Disposed);
        Assert.Equal("two", Read(reel.Files[0]));
        Assert.Single(_window.FileWindows.SetWindows).Close();
        Assert.True(reel.Disposed);
    }

    [AvaloniaFact]
    public void A_File_browser_opens_them_in_interact_mode_only_and_no_more_than_it_may()
    {
        var a = Create("a.ree");
        _shell.CreateFromPalette(TypeKeys.FileBrowser);
        var browser = (FileBrowserObject)_shell.World.Get(_shell.SelectedId!.Value);
        Dispatcher.UIThread.RunJobs();
        var model = ((FileBrowserView)_window.ViewHost.Views[browser.Id]).Model!;
        model.Open(a);
        Assert.Empty(_made);
        var events = new List<string>();
        _shell.ObjectEventRaised += (_, e) => events.Add(e.Slot);
        _shell.Mode = CanvasMode.Interact;
        model.Open(a);
        Assert.Equal("a.ree", Assert.Single(_made).Names);
        Assert.Equal([SlotNames.FileOpened], events);
        browser.FileTypes = "txt";
        model.Select([a]);
        Assert.Empty(model.SelectedFor(Assert.Single(model.Sets!.All)));
    }

    [AvaloniaFact]
    public void Only_types_of_the_same_extension_are_taken()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("demo", new Extension(_made)), new ExtensionSource("other", new Thief())]);
        var views = FileViewRegistry.FromCatalog(catalog);
        Assert.Equal("demo.reel", Assert.Single(Assert.Single(views.SetViews).TypeIds));
        Assert.Equal(2, views.Problems.Count);
    }

    private sealed class Thief : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => builder.AddFileSetView(new FileSetViewDefinition("mine", "Mine", "Take", ["demo.reel", "image"], () => new Reel()));
    }
}
