using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>File types from an extension, and showing files with them (Spec 41 §6).</summary>
public sealed class FileTypeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    private sealed class Extension(Action<IExtensionBuilder> register) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => register(builder);
    }

    private sealed class BadLayout : Control
    {
        protected override Size MeasureOverride(Size availableSize) => throw new InvalidOperationException("no layout");
    }

    private sealed class Viewer(IFileContext file) : TextBlock, IDisposable
    {
        public IFileContext File { get; } = file;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private static ExtensionSource Source(string id, Action<IExtensionBuilder> register, bool builtIn = false) => new(id, new Extension(register), IsBuiltIn: builtIn) { Version = "1.2.0" };

    private static FileTypeDefinition Type(string id, params string[] extensions) => new(id, id.ToUpperInvariant(), extensions);

    private static WorldEnvironment Environment(params ExtensionSource[] sources) =>
        new(new Core.Threading.ManualDispatcher(), ExtensionCatalog.Build([BuiltInTypesExtension.Source, .. sources]));

    private static FileId Create(WorldRuntime world, string name, string? typeId, string text = "text") =>
        world.ExecuteOrThrow(new CreateFileCommand(null, name, world.Contents.Add(Encoding.UTF8.GetBytes(text)), typeId, T0)).FileId!.Value;

    private static FileView Open(WorldEnvironment environment, WorldRuntime world, FileId id)
    {
        var file = new WorldFileContext(world, id, c => world.Execute(c));
        return new FileView(environment.CreateFileViews(), file, file.TypeId, world.Types);
    }

    private static readonly ExtensionSource Demo = Source("demo", b => b
        .AddFileType(Type("demo.list", "lst"))
        .AddFileViewer("demo.list", f => new Viewer(f))
        .AddFileType(Type("demo.made", "mad"))
        .AddFileViewer("demo.made", _ => throw new InvalidOperationException("no viewer today"))
        .AddFileThumbnail("demo.made", (_, _, _) => throw new InvalidOperationException("no picture"))
        .AddFileType(Type("demo.layout", "lay"))
        .AddFileViewer("demo.layout", _ => new BadLayout())
        .AddFileType(Type("demo.event", "evt"))
        .AddFileViewer("demo.event", _ =>
        {
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("late failure"));
            return new Viewer(_);
        }));

    [AvaloniaFact]
    public void A_viewer_reads_saves_and_follows_its_file()
    {
        var environment = Environment(Demo);
        var world = environment.CreateWorld();
        var id = Create(world, "a.lst", "demo.list");
        var view = Open(environment, world, id);
        var viewer = Assert.IsType<Viewer>(view.Child);
        var changes = 0;
        viewer.File.Changed += (_, _) => changes++;

        using (var stream = viewer.File.OpenRead())
            Assert.Equal("text", new StreamReader(stream).ReadToEnd());
        Assert.True(viewer.File.Save("new text"u8.ToArray(), out var error), error);
        Assert.Equal((8L, 1), (viewer.File.Size, changes));
        world.ExecuteOrThrow(new RenameFileCommand(id, "b.lst", "demo.list", T0));
        Assert.Equal("b.lst", viewer.File.Name);

        world.ExecuteOrThrow(new SetFileReadOnlyCommand(id, true, T0));
        Assert.False(viewer.File.Save("x"u8.ToArray(), out error));
        Assert.Contains("read-only", error);
        world.ExecuteOrThrow(new SetFileReadOnlyCommand(id, false, T0));
        world.ExecuteOrThrow(new DeleteFileCommand(id, T0));
        Assert.True(viewer.File.IsReadOnly);
        Assert.False(viewer.File.Save("x"u8.ToArray(), out error));
        Assert.Equal(8, world.Files.Find(id)!.Size);

        view.Dispose();
        Assert.True(viewer.Disposed);
    }

    [AvaloniaTheory]
    [InlineData("demo.made", "no viewer today")]
    [InlineData("demo.layout", "no layout")]
    [InlineData("demo.event", "late failure")]
    public void A_viewer_that_throws_shows_an_error_in_its_place(string typeId, string message)
    {
        var environment = Environment(Demo);
        var world = environment.CreateWorld();
        var view = Open(environment, world, Create(world, "a.x", typeId));
        var window = new Window { Content = view, Width = 200, Height = 200 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(message, view.Message);
        Assert.Contains(message, Assert.IsType<TextBlock>(view.Child).Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_thumbnail_that_fails_gives_none()
    {
        var environment = Environment(Demo);
        var world = environment.CreateWorld();
        var id = Create(world, "a.mad", "demo.made");
        var entry = world.Files.Find(id)!;
        Assert.Null(await environment.CreateFileViews().ThumbnailAsync(new FileSnapshotContext(entry, world.Contents), 64, TestContext.Current.CancellationToken));
    }

    [AvaloniaFact]
    public void A_built_in_type_wins_an_extension_then_the_first_by_ID_and_open_with_can_be_remembered()
    {
        var environment = Environment(
            Source("zed", b => b.AddFileType(Type("zed.a", "txt", "odd")).AddFileViewer("zed.a", f => new Viewer(f))),
            Source("abc", b => b.AddFileType(Type("abc.a", "txt", "odd")).AddFileViewer("abc.a", f => new Viewer(f))),
            Source("own", b => b.AddFileType(Type("plain", "txt")).AddFileViewer("plain", f => new Viewer(f)), builtIn: true));
        var types = environment.Catalog.FileTypes;
        Assert.Equal("plain", types.TypeIdFor("Notes.TXT"));
        Assert.Equal("abc.a", types.TypeIdFor("x.odd"));
        Assert.Null(types.TypeIdFor("x.unknown"));
        Assert.Null(types.TypeIdFor("noextension"));

        var views = environment.CreateFileViews();
        Assert.Equal(["plain", "abc.a", "zed.a"], views.Choices("n.txt", "plain").Select(t => t.Id));
        var settings = new UserSettingsStore(null, []);
        settings.SetOpenWith("txt", "zed.a");
        Assert.Equal("zed.a", views.OpenAs("n.txt", "plain", settings.OpenWith));
        settings.SetOpenWith("txt", "gone.type");
        Assert.Equal("plain", views.OpenAs("n.txt", "plain", settings.OpenWith));
        settings.SetOpenWith("txt", null);
        Assert.Empty(settings.OpenWith);
    }

    [AvaloniaFact]
    public void A_view_for_someone_elses_type_is_left_out()
    {
        var environment = Environment(Demo, Source("other", b => b.AddFileEditor("demo.list", f => new Viewer(f))));
        var views = environment.CreateFileViews();
        Assert.Contains("'other'", Assert.Single(views.Problems));
        Assert.Same(views.Factory("demo.list", readOnly: true), views.Factory("demo.list", readOnly: false));
    }

    [AvaloniaFact]
    public void Without_its_extension_a_file_is_kept_unchanged_and_says_what_it_needs()
    {
        var with = Environment(Demo);
        var world = with.CreateWorld();
        Create(world, "a.lst", "demo.list");
        var bytes = WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, T0, world.Types);
        Assert.Contains("\"demo.list\": \"DEMO.LIST\"", Encoding.UTF8.GetString(bytes));

        var without = Environment();
        var loaded = WorldDocumentSerializer.Deserialize(bytes, without.Catalog.CreateTypeRegistry);
        Assert.Contains(loaded.Warnings, w => w.Contains("'DEMO.LIST'") && w.Contains("'demo' 1.2.0"));
        var restored = without.Restore(loaded);
        restored.Contents = world.Contents;
        var file = restored.Files.At("/a.lst")!;
        Assert.Contains("needs the extension 'demo' 1.2.0", Open(without, restored, file.Id).Message);

        // Renaming keeps the type while the extension stays, and saving keeps what the file needs.
        restored.ExecuteOrThrow(new RenameFileCommand(file.Id, "b.lst", without.Catalog.FileTypes.TypeIdAfterRename(file, "b.lst"), T0));
        var again = WorldDocumentSerializer.Serialize(restored.CaptureSnapshot(), WorldMetadata.Empty, T0, restored.Types);
        var back = with.Restore(WorldDocumentSerializer.Deserialize(again, with.Catalog.CreateTypeRegistry));
        Assert.Equal("demo.list", back.Files.At("/b.lst")!.TypeId);
        Assert.Equal("demo", back.Types.FileType("demo.list")!.Owner!.ExtensionId);
    }
}
