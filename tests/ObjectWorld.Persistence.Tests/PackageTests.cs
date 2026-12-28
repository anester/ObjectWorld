using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Exporting and importing worlds and apps with files (Spec 41 §4).</summary>
public sealed class PackageTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly string _root = TestSupport.TempDirectory();

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private WorldLibrary Library(string name) => new(Path.Combine(_root, name));

    private static readonly byte[] Photo = [.. Enumerable.Range(0, 5000).Select(i => (byte)(i * 31 >> 3))];

    /// <summary>A saved world with files, something in its bin, and an app with a file of its own.</summary>
    private static (WorldRuntime World, ObjectId App) Make(WorldLibrary library)
    {
        var world = TestSupport.NewWorld();
        world.Contents = library.Contents(world.WorldId);
        FileId File(string name, byte[] bytes, FileId? folder = null) =>
            world.ExecuteOrThrow(new CreateFileCommand(folder, name, world.Contents.Add(bytes), null, T0)).FileId!.Value;
        var folder = world.ExecuteOrThrow(new CreateFolderCommand(null, "Pictures", T0)).FileId!.Value;
        File("photo.jpg", Photo, folder);
        File("same photo.jpg", Photo);
        File("notes.md", "# Notes\r\n"u8.ToArray());
        world.ExecuteOrThrow(new DeleteFileCommand(File("secret.txt", "thrown away"u8.ToArray()), T0));
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Mini")).ObjectId!.Value;
        var document = world.GetSnapshot(app).App!;
        var files = FileTree.TryCreate(
        [
            new FileEntry(FileId.New(), null, "own.txt", world.Contents.Add("own"u8.ToArray())),
            new FileEntry(FileId.New(), null, "binned.txt", world.Contents.Add("binned"u8.ToArray())) { DeletedAt = T0 },
        ], out _)!;
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = document.World with { Files = files } }));
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true, world.Types);
        return (world, app);
    }

    private string Exported(out WorldRuntime world)
    {
        var library = Library("from");
        (world, _) = Make(library);
        var file = Path.Combine(_root, "out", "world.oworld.zip");
        library.Export(world.WorldId, file);
        return file;
    }

    private static void Edit(string zip, Action<ZipArchive> change)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Update);
        change(archive);
    }

    private static void Put(ZipArchive zip, string name, byte[] bytes)
    {
        zip.GetEntry(name)?.Delete();
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(bytes);
    }

    private void AssertRefused(string file, string because, WorldFileLimits? limits = null)
    {
        var library = Library("to");
        library.FileLimits = limits ?? WorldFileLimits.Default;
        var error = Assert.Throws<WorldLoadException>(() => library.Import(file));
        Assert.Contains(because, error.Message);
        Assert.Empty(library.Worlds);
        Assert.DoesNotContain(Directory.GetFiles(library.Root, "*", SearchOption.AllDirectories), f => Path.GetFileName(f) != "library.json");
    }

    [Fact]
    public void A_world_travels_with_its_files_but_not_its_recycle_bin()
    {
        var file = Exported(out var world);
        using (var zip = ZipFile.OpenRead(file))
        {
            Assert.Equal(4, zip.Entries.Count); // the document, one photo, the notes and the app's file
            Assert.Equal(Photo.Length, zip.GetEntry($"files/{ContentRef.Of(Photo).Hash}")!.Length);
        }
        var library = Library("to");

        var entry = library.Import(file);
        var again = library.Import(file);

        Assert.False(entry.Trusted);
        Assert.NotEqual(entry.Id, again.Id);
        foreach (var id in new[] { entry.Id, again.Id })
        {
            var opened = library.Open(id).Snapshot;
            Assert.Empty(WorldLibrary.CheckFiles(opened, library.Contents(id)));
            Assert.Equal(Photo, library.Contents(id).ReadAll(opened.Files.At("/Pictures/photo.jpg")!.Content!.Value));
            Assert.Equal(world.Files.At("/notes.md"), opened.Files.At("/notes.md"));
            Assert.Empty(opened.Files.RecycleBin);
            var app = opened.Objects.Values.Single(o => o.App is not null).App!;
            Assert.Equal("own.txt", Assert.Single(app.World.Files.Entries.Values).Name);
        }
    }

    [Fact]
    public void A_world_without_files_is_still_a_plain_document()
    {
        var library = Library("from");
        var world = TestSupport.NewWorld();
        world.Contents = library.Contents(world.WorldId);
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true);
        Assert.False(library.ExportsAsZip(world.WorldId));

        // Only something in the bin: that stays behind, so it is a plain document too.
        world.ExecuteOrThrow(new DeleteFileCommand(world.ExecuteOrThrow(new CreateFileCommand(null, "x", world.Contents.Add([1]), null, T0)).FileId!.Value, T0));
        library.Save(world.CaptureSnapshot(), WorldMetadata.Empty);
        Assert.False(library.ExportsAsZip(world.WorldId));
        var file = Path.Combine(_root, "plain.oworld.json");
        library.Export(world.WorldId, file);
        var other = Library("to");
        Assert.True(other.Open(other.Import(file).Id).Snapshot.Files.IsEmpty);
    }

    [Fact]
    public void A_document_that_only_names_contents_is_refused()
    {
        var library = Library("from");
        var (world, _) = Make(library);
        AssertRefused(library.PathOf(world.WorldId), "only their names");
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("files/../../evil.txt")]
    [InlineData("files\\x")]
    [InlineData("files/ABC")]
    [InlineData("readme.txt")]
    [InlineData("World.json")]
    public void An_unexpected_entry_is_refused(string name)
    {
        var file = Exported(out _);
        Edit(file, zip => Put(zip, name, [1]));
        AssertRefused(file, "unexpected");
        Assert.False(File.Exists(Path.Combine(_root, "evil.txt")));
    }

    [Fact]
    public void Wrong_missing_extra_or_repeated_contents_are_refused()
    {
        var photo = $"files/{ContentRef.Of(Photo).Hash}";
        var file = Exported(out _);
        Edit(file, zip => Put(zip, photo, new byte[Photo.Length]));
        AssertRefused(file, "damaged");

        file = Exported(out _);
        Edit(file, zip => Put(zip, photo, [1, 2, 3]));
        AssertRefused(file, "missing");

        file = Exported(out _);
        Edit(file, zip => zip.GetEntry(photo)!.Delete());
        AssertRefused(file, "missing");

        file = Exported(out _);
        Edit(file, zip => Put(zip, $"files/{ContentRef.Of([7]).Hash}", [7]));
        AssertRefused(file, "none of its files use");

        file = Exported(out _);
        Edit(file, zip => zip.CreateEntry(photo));
        AssertRefused(file, "unexpected");

        file = Exported(out _);
        Edit(file, zip => zip.GetEntry("world.json")!.Delete());
        AssertRefused(file, "world.json");
    }

    [Fact]
    public void A_truncated_or_other_file_is_refused()
    {
        var file = Exported(out _);
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
        AssertRefused(file, "could not be read");
        File.WriteAllBytes(file, []);
        AssertRefused(file, "");
        AssertRefused(Path.Combine(_root, "nowhere.oworld.zip"), "not found");
    }

    [Fact]
    public void Limits_say_which_setting_to_raise()
    {
        var file = Exported(out _);
        AssertRefused(file, "\"One file\" in Settings", new WorldFileLimits { MaxFileBytes = Photo.Length - 1 });
        AssertRefused(file, "\"One world\" in Settings", new WorldFileLimits { MaxWorldBytes = Photo.Length });
        AssertRefused(file, "Settings, World files", new WorldFileLimits { MaxEntries = 2 });
    }

    [Fact]
    public void Contents_that_are_larger_than_declared_stop_at_the_declared_size()
    {
        // The document's sizes agree with a list of entries that lies about how much is in them.
        var file = Exported(out _);
        var bytes = File.ReadAllBytes(file);
        var real = BitConverter.GetBytes(Photo.Length);
        var lie = BitConverter.GetBytes(Photo.Length - 100);
        for (var i = 0; i + 4 <= bytes.Length; i++)
            if (bytes.AsSpan(i, 4).SequenceEqual(real))
                lie.CopyTo(bytes, i);
        File.WriteAllBytes(file, bytes);
        AssertRefused(file, "");
    }

    [Fact]
    public void Cancelling_an_import_adds_nothing()
    {
        var file = Exported(out _);
        var library = Library("to");
        Assert.ThrowsAny<OperationCanceledException>(() => library.PrepareImport(file, cancellationToken: new CancellationToken(canceled: true)));
        Assert.Empty(Directory.GetFiles(library.Root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void An_app_with_files_is_a_zip_in_the_app_library_and_travels_with_them()
    {
        var library = Library("from");
        var (world, appId) = Make(library);
        var id = Guid.NewGuid();
        byte[] Bytes(int version) => AppFiles.Write(world.GetSnapshot(appId), [], world.Types, id, version, T0);
        var apps = new AppLibrary(library.Root);

        var entry = apps.Save(id, Bytes(1), world.Contents);

        Assert.EndsWith(".oapp.zip", entry.Path);
        Assert.Equal(1, Assert.Single(apps.List()).Version);
        var sent = Path.Combine(_root, "mini.oapp.zip");
        apps.Export(id, sent);
        var other = new AppLibrary(Path.Combine(_root, "to"));
        other.Import(sent);
        var store = new InMemoryContentStore();
        var file = other.Open(id, null, store);
        var own = Assert.Single(file.App.App!.World.Files.Entries.Values);
        Assert.Equal("own"u8.ToArray(), store.ReadAll(own.Content!.Value));
        Assert.Equal(AppFiles.ContentHash(world.GetSnapshot(appId), BuiltInTypes.CreateRegistry()), AppFiles.ContentHash(file.App, BuiltInTypes.CreateRegistry()));

        // Without files it is a plain file again, and only one of the two is left.
        var document = world.GetSnapshot(appId).App!;
        world.ExecuteOrThrow(new SetAppDocumentCommand(appId, document with { World = document.World with { Files = FileTree.Empty } }));
        Assert.EndsWith(".oapp.json", apps.Save(id, Bytes(2), world.Contents).Path);
        Assert.Equal(2, Assert.Single(apps.List()).Version);
        apps.Delete(id);
        Assert.Empty(apps.List());
    }

    [Fact]
    public void A_bad_app_zip_is_refused_and_leaves_the_library_as_it_was()
    {
        var library = Library("from");
        var (world, appId) = Make(library);
        var id = Guid.NewGuid();
        var apps = new AppLibrary(library.Root);
        apps.Save(id, AppFiles.Write(world.GetSnapshot(appId), [], world.Types, id, 1, T0), world.Contents);
        var sent = Path.Combine(_root, "mini.oapp.zip");
        apps.Export(id, sent);
        Edit(sent, zip => Put(zip, $"files/{ContentRef.Of("own"u8).Hash}", "bad"u8.ToArray()));

        var other = new AppLibrary(Path.Combine(_root, "to"));
        Assert.Throws<WorldLoadException>(() => other.Import(sent));
        Assert.Empty(other.List());

        var plain = Path.Combine(_root, "names only.oapp.json");
        File.WriteAllBytes(plain, AppFiles.Write(world.GetSnapshot(appId), [], world.Types, id, 1, T0));
        Assert.Throws<WorldLoadException>(() => other.Import(plain));
        var json = JsonNode.Parse(File.ReadAllBytes(plain))!;
        Assert.Equal(AppFiles.CurrentVersion, json["formatVersion"]!.GetValue<int>());
        Assert.DoesNotContain("binned", Encoding.UTF8.GetString(File.ReadAllBytes(plain)));
    }
}
