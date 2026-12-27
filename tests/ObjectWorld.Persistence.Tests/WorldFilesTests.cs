using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Worlds with files in the library (Spec 41 §3): saving, history, Duplicate, trash, recovery and clean-up.</summary>
public sealed class WorldFilesTests : IDisposable
{
    private readonly string _root = TestSupport.TempDirectory();

    // Real time: the age of stored contents comes from the file system.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private WorldLibrary Library() => new(Path.Combine(_root, "library"), _time);

    private static WorldRuntime NewWorld(WorldLibrary library, string title = "Notes")
    {
        var world = TestSupport.NewWorld();
        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(title)));
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true);
        world.Contents = library.Contents(world.WorldId);
        return world;
    }

    private WorldRuntime Reopen(WorldLibrary library, Guid id)
    {
        var world = WorldRuntime.Restore(library.Open(id).Snapshot, new InlineDispatcher(), BuiltInTypes.CreateRegistry());
        world.Contents = library.Contents(id);
        return world;
    }

    private FileId Write(WorldRuntime world, string name, string text, FileId? folder = null)
    {
        var content = world.Contents.Add(Encoding.UTF8.GetBytes(text));
        return world.Files.Child(folder, name) is { } known
            ? world.ExecuteOrThrow(new WriteFileCommand(known.Id, content, _time.GetUtcNow())).FileId!.Value
            : world.ExecuteOrThrow(new CreateFileCommand(folder, name, content, "text", _time.GetUtcNow())).FileId!.Value;
    }

    private static string Text(WorldRuntime world, string path) => Encoding.UTF8.GetString(world.Contents.ReadAll(world.Files.At(path)!.Content!.Value));

    private static void Save(WorldLibrary library, WorldRuntime world) => library.Save(world.CaptureSnapshot(), WorldMetadata.Empty, world.Types);

    private static Dictionary<FileId, FileEntry> Entries(WorldSnapshot s) => s.Files.Entries.ToDictionary();

    private WorldRuntime WithEverything(WorldLibrary library)
    {
        var world = NewWorld(library);
        var folder = world.ExecuteOrThrow(new CreateFolderCommand(null, "Notes 日本", _time.GetUtcNow())).FileId!.Value;
        Write(world, "a.md", "line one\r\nline two\n", folder);
        Write(world, "empty.txt", "");
        var locked = Write(world, "locked.txt", "locked");
        world.ExecuteOrThrow(new SetFileReadOnlyCommand(locked, true, _time.GetUtcNow()));
        world.ExecuteOrThrow(new DeleteFileCommand(Write(world, "old.txt", "deleted", folder), _time.GetUtcNow()));
        world.ExecuteOrThrow(new DeleteFileCommand(world.ExecuteOrThrow(new CreateFolderCommand(null, "Gone", _time.GetUtcNow())).FileId!.Value, _time.GetUtcNow()));
        return world;
    }

    [Fact]
    public void Files_survive_saving_and_reopening()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);

        var again = Reopen(Library(), world.WorldId);

        Assert.Equal(Entries(world.CaptureSnapshot()), Entries(again.CaptureSnapshot()));
        Assert.Equal("line one\r\nline two\n", Text(again, "/Notes 日本/a.md"));
        Assert.Equal("", Text(again, "/empty.txt"));
        Assert.Empty(WorldLibrary.CheckFiles(again.CaptureSnapshot(), again.Contents));
        // The same world gives the same bytes, whatever order the files were made in.
        byte[] Bytes(WorldRuntime w) => WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch);
        Assert.Equal(Bytes(world), Bytes(again));
    }

    [Fact]
    public void An_app_document_keeps_its_own_files()
    {
        var library = Library();
        var world = NewWorld(library);
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Mini")).ObjectId!.Value;
        var content = world.Contents.Add("in the app"u8.ToArray());
        var document = world.GetSnapshot(app).App!;
        var files = FileTree.TryCreate([new FileEntry(FileId.New(), null, "own.txt", content)], out _)!;
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = document.World with { Files = files } }));
        Save(library, world);

        var again = Reopen(Library(), world.WorldId);

        Assert.Equal(content, again.GetSnapshot(app).App!.World.Files.At("/own.txt")!.Content);
        Assert.True(again.Files.IsEmpty);
        Assert.Contains(content, WorldLibrary.NamedContents(again.CaptureSnapshot()));
    }

    [Fact]
    public void A_world_that_names_contents_that_were_never_stored_isnt_saved()
    {
        var library = Library();
        var world = NewWorld(library);
        world.ExecuteOrThrow(new CreateFileCommand(null, "ghost.txt", ContentRef.Of("never stored"u8), null, _time.GetUtcNow()));

        Assert.Throws<IOException>(() => Save(library, world));

        Assert.True(Reopen(Library(), world.WorldId).Files.IsEmpty);
    }

    [Fact]
    public void Contents_that_went_missing_dont_stop_the_world_from_opening_or_saving()
    {
        var library = Library();
        var world = NewWorld(library);
        var file = Write(world, "a.txt", "text");
        Save(library, world);
        world.Contents.Delete(world.Files.Find(file)!.Content!.Value.Hash);

        library = Library();
        world = Reopen(library, world.WorldId);
        world.Create<Core.Handles.LabelObject>("Added");
        Save(library, world);

        Assert.Contains("/a.txt", Assert.Single(WorldLibrary.CheckFiles(world.CaptureSnapshot(), world.Contents)));
        Assert.Equal(1, library.Find(world.WorldId)!.ObjectCount);
        Assert.Equal(1, library.Duplicate(world.WorldId).ObjectCount);
    }

    [Theory]
    [InlineData("history", "old")]
    [InlineData("world", "old")]
    [InlineData("library index", "new")]
    [InlineData("files index", "new")]
    public void Stopping_a_save_at_any_step_leaves_a_whole_version(string step, string expected)
    {
        var library = Library();
        var world = NewWorld(library);
        Write(world, "a.txt", "old");
        Save(library, world);
        _time.Advance(TimeSpan.FromMinutes(10));
        Write(world, "a.txt", "new");
        library.BeforeStep = s =>
        {
            if (s == step)
                throw new InvalidOperationException("stopped");
        };

        Assert.Throws<InvalidOperationException>(() => Save(library, world));

        library = Library();
        var again = Reopen(library, world.WorldId);
        Assert.Equal(expected, Text(again, "/a.txt"));
        Assert.True(library.IsTrusted(world.WorldId, again.CaptureSnapshot()));
        // And it goes on from there.
        Write(again, "a.txt", "newer");
        Save(library, again);
        Assert.Equal("newer", Text(Reopen(Library(), world.WorldId), "/a.txt"));
    }

    [Fact]
    public void Restoring_a_version_brings_its_files_back()
    {
        var library = Library();
        var world = NewWorld(library);
        Write(world, "a.txt", "first");
        Save(library, world);
        _time.Advance(TimeSpan.FromMinutes(10));
        Write(world, "a.txt", "second");
        world.ExecuteOrThrow(new DeleteFileCommand(world.Files.At("/a.txt")!.Id, _time.GetUtcNow()));
        world.ExecuteOrThrow(new PurgeFilesCommand([.. world.Files.RecycleBin.Select(e => e.Id)], _time.GetUtcNow()));
        Save(library, world);

        library.RestoreVersion(world.WorldId, library.Versions(world.WorldId)[0]);

        Assert.Equal("first", Text(Reopen(library, world.WorldId), "/a.txt"));
    }

    [Fact]
    public void A_duplicate_has_its_own_contents()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);
        var steps = new List<double>();

        var copy = library.FinishDuplicate(library.PrepareDuplicate(world.WorldId, new Recorder(steps)));
        library.MoveToTrash(world.WorldId);
        library.DeletePermanently(world.WorldId);

        Assert.False(Directory.Exists(Path.Combine(library.Root, "Files", world.WorldId.ToString("D"))));
        var again = Reopen(Library(), copy.Id);
        Assert.Equal(Entries(world.CaptureSnapshot()), Entries(again.CaptureSnapshot()));
        Assert.Equal("line one\r\nline two\n", Text(again, "/Notes 日本/a.md"));
        Assert.Empty(WorldLibrary.CheckFiles(again.CaptureSnapshot(), again.Contents));
        Assert.Equal(1.0, steps[^1]);
    }

    [Fact]
    public void A_cancelled_duplicate_leaves_nothing()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);

        Assert.ThrowsAny<OperationCanceledException>(() => library.PrepareDuplicate(world.WorldId, cancellationToken: new CancellationToken(canceled: true)));

        Assert.Single(Directory.GetDirectories(Path.Combine(library.Root, "Files")));
        Assert.Single(library.Worlds);
    }

    [Fact]
    public void The_trash_keeps_contents_until_the_world_is_deleted_for_good()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);

        library.MoveToTrash(world.WorldId);
        library = Library();
        library.Restore(world.WorldId);
        Assert.Equal("locked", Text(Reopen(library, world.WorldId), "/locked.txt"));

        library.MoveToTrash(world.WorldId);
        library.EmptyTrash();
        Assert.Empty(Directory.GetDirectories(Path.Combine(library.Root, "Files")));
    }

    [Fact]
    public void Files_can_be_recovered_without_the_world_file()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);
        File.Delete(library.PathOf(world.WorldId));

        library = Library();
        Assert.Empty(library.Worlds);
        var found = Assert.Single(library.Recoverable());
        Assert.Equal((world.WorldId, "Notes", 4, false), (found.WorldId, found.Title, found.FileCount, found.InLibrary));
        var target = Path.Combine(_root, "out");
        var (folder, result) = library.RecoverFiles(world.WorldId, target);

        Assert.Equal((4, 0), (result.Written, result.Problems.Count));
        Assert.Equal(Path.Combine(target, "Notes"), folder);
        Assert.Equal("line one\r\nline two\n", File.ReadAllText(Path.Combine(folder, "Notes 日本", "a.md")));
        Assert.Equal("deleted", File.ReadAllText(Path.Combine(folder, "Recycle bin", "old.txt")));
        Assert.Equal(Path.Combine(target, "Notes (2)"), library.RecoverFiles(world.WorldId, target).Folder);
    }

    [Fact]
    public void A_tampered_list_of_names_cant_write_outside_the_folder()
    {
        var library = Library();
        var world = WithEverything(library);
        Save(library, world);
        var index = Path.Combine(library.Root, "Files", world.WorldId.ToString("D"), "index.json");
        File.WriteAllText(index, File.ReadAllText(index).Replace("locked.txt", "../../evil.txt"));

        Assert.Empty(library.Recoverable());
        Assert.Throws<WorldLoadException>(() => library.RecoverFiles(world.WorldId, Path.Combine(_root, "out")));
    }

    [Fact]
    public void Exporting_never_overwrites_unasked()
    {
        var library = Library();
        var world = WithEverything(library);
        var folder = Path.Combine(_root, "export");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "locked.txt"), "mine");
        FileExportResult Export(Func<string, ExistingFile>? existing) =>
            WorldFileExport.Export(world.Files, world.Contents, [world.Files.At("/locked.txt")!.Id], folder, existing);

        Assert.Equal(0, Export(_ => ExistingFile.Skip).Written);
        Export(null);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(folder, "locked.txt")));
        Assert.Equal("locked", File.ReadAllText(Path.Combine(folder, "locked (2).txt")));
        Export(_ => ExistingFile.Replace);
        Assert.Equal("locked", File.ReadAllText(Path.Combine(folder, "locked.txt")));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    }

    // ---- Clean-up ----

    /// <summary>A world whose only file had these contents over time, each saved, with no version kept of any.</summary>
    private (WorldLibrary Library, WorldRuntime World, ContentRef[] Contents) Edited(params string[] texts)
    {
        var library = Library();
        var world = NewWorld(library);
        var contents = new List<ContentRef>();
        foreach (var text in texts)
        {
            Write(world, "a.txt", text);
            contents.Add(world.Files.At("/a.txt")!.Content!.Value);
        }
        Save(library, world);
        return (library, world, [.. contents]);
    }

    private async Task<string[]> Kept(WorldLibrary library, WorldRuntime world, params ContentRef[] alsoNamed)
    {
        var result = await library.CleanUpAsync(world.WorldId, alsoNamed);
        Assert.Null(result.Stopped);
        return [.. world.Contents.List().Select(c => c.Hash).Order(StringComparer.Ordinal)];
    }

    private static string[] Hashes(params ContentRef[] contents) => [.. contents.Select(c => c.Hash).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task Clean_up_deletes_what_nothing_names_after_a_day()
    {
        var (library, world, c) = Edited("one", "two", "three");

        Assert.Equal(Hashes(c), await Kept(library, world)); // too young
        _time.Advance(TimeSpan.FromHours(25));
        Assert.Equal(Hashes(c[1], c[2]), await Kept(library, world, c[1])); // still in undo
        world.Contents.Add("two"u8.ToArray()); // about to be named again
        Assert.Equal(Hashes(c[1], c[2]), await Kept(library, world));
        _time.Advance(TimeSpan.FromHours(25));
        Assert.Equal(Hashes(c[2]), await Kept(library, world));
        Assert.Equal("three", Text(world, "/a.txt"));
    }

    [Fact]
    public async Task Clean_up_keeps_what_the_recycle_bin_an_app_a_version_or_an_original_names()
    {
        var (library, world, c) = Edited("in a version", "in the bin");
        _time.Advance(TimeSpan.FromMinutes(10));
        world.ExecuteOrThrow(new WriteFileCommand(world.Files.At("/a.txt")!.Id, c[0], _time.GetUtcNow()));
        Save(library, world);
        _time.Advance(TimeSpan.FromMinutes(10));
        world.ExecuteOrThrow(new WriteFileCommand(world.Files.At("/a.txt")!.Id, c[1], _time.GetUtcNow()));
        world.ExecuteOrThrow(new DeleteFileCommand(world.Files.At("/a.txt")!.Id, _time.GetUtcNow()));
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Mini")).ObjectId!.Value;
        var inApp = world.Contents.Add("in an app"u8.ToArray());
        var document = world.GetSnapshot(app).App!;
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = document.World with { Files = FileTree.TryCreate([new FileEntry(FileId.New(), null, "x", inApp)], out _)! } }));
        Save(library, world);
        var inOriginal = world.Contents.Add("in the original"u8.ToArray());
        var original = Directory.CreateDirectory(Path.Combine(library.Root, "History", world.WorldId.ToString("D"), "original")).FullName;
        File.WriteAllText(Path.Combine(original, "kept.oworld.json"), $$"""{"format":"objectworld","formatVersion":6,"objects":[],"files":[{"hash":"{{inOriginal.Hash}}"}]}""");
        world.Contents.Add("nobody"u8.ToArray());
        _time.Advance(TimeSpan.FromDays(30));

        Assert.Equal(Hashes(c[0], c[1], inApp, inOriginal), await Kept(library, world));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"format\": \"objectworld\", \"formatVersion\": 6, \"objects\": [ {")]
    [InlineData("{ \"format\": \"objectworld\", \"formatVersion\": 6 }")]
    [InlineData("{ \"format\": \"objectworld\", \"formatVersion\": 999, \"objects\": [] }")]
    [InlineData("not json")]
    public async Task A_version_that_cant_be_read_stops_clean_up(string damaged)
    {
        var (library, world, c) = Edited("one", "two");
        var history = Directory.CreateDirectory(Path.Combine(library.Root, "History", world.WorldId.ToString("D"))).FullName;
        File.WriteAllText(Path.Combine(history, "20260101T000000000.oworld.json"), damaged);
        _time.Advance(TimeSpan.FromDays(2));

        var result = await library.CleanUpAsync(world.WorldId, []);

        Assert.Contains("20260101T000000000", result.Stopped);
        Assert.Equal(0, result.Deleted);
        Assert.Equal(Hashes(c), world.Contents.List().Select(x => x.Hash).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_damaged_or_missing_world_stops_clean_up()
    {
        var (library, world, c) = Edited("one", "two");
        _time.Advance(TimeSpan.FromDays(2));
        File.WriteAllText(library.PathOf(world.WorldId), "{");
        Assert.NotNull((await library.CleanUpAsync(world.WorldId, [])).Stopped);
        File.Delete(library.PathOf(world.WorldId));
        Assert.NotNull((await library.CleanUpAsync(world.WorldId, [])).Stopped);
        Assert.Equal(2, world.Contents.List().Count);
        Assert.Equal(2, c.Length);
    }

    // ---- Format ----

    [Fact]
    public void A_file_can_carry_its_contents_in_the_world_file()
    {
        var world = TestSupport.NewWorld();
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!;
        json["files"] = new JsonArray(
            new JsonObject { ["id"] = Guid.NewGuid(), ["name"] = "a.md", ["text"] = "héllo\n" },
            new JsonObject { ["id"] = Guid.NewGuid(), ["name"] = "b.bin", ["base64"] = "AAEC" });
        var file = Path.Combine(_root, "inline.oworld.json");
        File.WriteAllText(file, json.ToJsonString());
        var library = Library();

        var entry = library.Import(file);

        var opened = Reopen(library, entry.Id);
        Assert.Equal("héllo\n", Text(opened, "/a.md"));
        Assert.Equal([0, 1, 2], opened.Contents.ReadAll(opened.Files.At("/b.bin")!.Content!.Value));
        Assert.DoesNotContain("héllo", File.ReadAllText(library.PathOf(entry.Id)));

        json["files"]![0]!["text"] = new string('x', 256 * 1024 + 1);
        File.WriteAllText(file, json.ToJsonString());
        Assert.Throws<WorldLoadException>(() => library.Import(file));
    }

    [Theory]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":"../x","folder":true}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":"x","hash":"../../x","size":1}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":"x"}""")]
    [InlineData("""{"id":"nope","name":"x","folder":true}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":"x","folder":true,"parentId":"00000000-0000-0000-0000-000000000001"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":"x","base64":"%%"}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000001","name":7,"folder":true}""")]
    [InlineData("7")]
    public void A_world_with_a_bad_file_entry_is_refused(string entry)
    {
        var json = JsonNode.Parse(WorldDocumentSerializer.Serialize(TestSupport.NewWorld().CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch))!;
        json["files"] = new JsonArray(JsonNode.Parse(entry));
        Assert.Throws<WorldLoadException>(() => WorldDocumentSerializer.Deserialize(Encoding.UTF8.GetBytes(json.ToJsonString())));
    }

    private sealed class Recorder(List<double> steps) : IProgress<double>
    {
        public void Report(double value) => steps.Add(value);
    }
}
