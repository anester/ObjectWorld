using System.Text;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Tests;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Older worlds and apps, whose documents become files when they are opened (Spec 41 §10): the original is kept first, and nothing is lost.</summary>
public sealed class FileConversionTests : IDisposable
{
    private readonly string _root = TestSupport.TempDirectory();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private WorldLibrary Library(bool old = false) => new(Path.Combine(_root, "library"), _time, old ? LinkedNote.OldRegistry : LinkedNote.Registry);

    private static ObjectId Note(WorldRuntime world, string? name, string body, bool locked = false) =>
        world.ExecuteOrThrow(new CreateObjectCommand(LinkedNote.Key, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["body"] = WorldValue.Of(body), ["locked"] = WorldValue.Of(locked), ["color"] = WorldValue.Of("red"),
        })).ObjectId!.Value;

    private static WorldRuntime OldWorld() => WorldRuntime.CreateNew(new InlineDispatcher(), LinkedNote.OldRegistry());

    /// <summary>A world as an older version saved it: two notes with one name, a behavior, a binding and an app with a note of its own.</summary>
    private (Guid World, ObjectId A, ObjectId B, ObjectId App, byte[] Bytes) SaveOld(string? hash = null)
    {
        var world = OldWorld();
        var a = Note(world, "Plan", "line one\r\nline two\n\u65e5\u672c", locked: true);
        var b = Note(world, "Plan", "");
        var button = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        world.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, "Print(1);"));
        var inner = OldWorld();
        Note(inner, "Inside", "in the app");
        var app = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Tool")).ObjectId!.Value;
        world.ExecuteOrThrow(new SetAppDocumentCommand(app, new AppDocument(inner.CaptureSnapshot(), "app text")));
        if (hash is not null)
            world.ExecuteOrThrow(new SetPropertyCommand(app, PropertyKeys.LibraryHash, WorldValue.Of(hash == "same" ? AppFiles.ContentHash(world.GetSnapshot(app), LinkedNote.OldRegistry()) : hash)));
        var library = Library(old: true);
        library.Add(world.CaptureSnapshot(), new WorldMetadata("workspace"), "created", trusted: true, world.Types);
        return (world.WorldId, a, b, app, File.ReadAllBytes(library.PathOf(world.WorldId)));
    }

    private static string Text(WorldLibrary library, Guid id, FileTree files, string path) =>
        Encoding.UTF8.GetString(library.Contents(id).ReadAll(files.At(path)!.Content!.Value));

    private static string Get(WorldSnapshot world, ObjectId id, string key) => world.Objects[id].GetProperty(key).AsString();

    private static WorldRuntime Run(WorldLibrary library, LoadedWorld loaded)
    {
        var world = WorldRuntime.Restore(loaded.Snapshot, new InlineDispatcher(), loaded.Registry);
        world.Contents = library.Contents(world.WorldId);
        return world;
    }

    [Fact]
    public void Opening_an_older_world_turns_its_documents_into_files_and_keeps_the_original()
    {
        var old = SaveOld();
        var library = Library();
        var loaded = library.Open(old.World);

        var files = loaded.Snapshot.Files;
        Assert.Equal(2, files.Entries.Values.Count(e => !e.IsFolder));
        var names = new[] { old.A, old.B }.Select(i => files.PathOf(new FileId(i.Value))).Order(StringComparer.Ordinal);
        Assert.Equal(["/Notes/Plan (2).txt", "/Notes/Plan.txt"], names);
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Text(library, old.World, files, files.PathOf(new FileId(old.A.Value))));
        Assert.True(files.Find(new FileId(old.A.Value))!.ReadOnly);
        Assert.Equal("red", Get(loaded.Snapshot, old.A, "color"));
        Assert.True(library.IsTrusted(old.World, loaded.Snapshot));
        Assert.Equal("workspace", loaded.Metadata.WorkspaceText);
        Assert.Empty(loaded.Warnings);

        var app = loaded.Snapshot.Objects[old.App].App!;
        Assert.Equal("in the app", Text(library, old.World, app.World.Files, "/Notes/Inside.txt"));
        Assert.Equal("app text", app.WorkspaceText);

        var original = Assert.Single(library.Originals(old.World));
        Assert.True(original.IsOriginal);
        Assert.Equal(old.Bytes, File.ReadAllBytes(original.Path));
        Assert.Empty(library.Versions(old.World));
    }

    [Fact]
    public void The_converted_world_is_saved_without_the_contents_and_converts_only_once()
    {
        var old = SaveOld();
        var first = Library().Open(old.World).Snapshot;
        var library = Library();
        var json = File.ReadAllText(library.PathOf(old.World));
        Assert.DoesNotContain("line one", json);
        Assert.DoesNotContain("in the app", json);

        var again = library.Open(old.World);
        Assert.Equal(first.Files.Entries.ToDictionary(), again.Snapshot.Files.Entries.ToDictionary());
        Assert.Single(library.Originals(old.World));
        var world = Run(library, again);
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Get(world.CaptureSnapshot(), old.A, "body"));
        Assert.True(world.GetSnapshot(old.A).GetProperty("locked").AsBool());
        Assert.Equal("", Get(world.CaptureSnapshot(), old.B, "body"));
    }

    [Fact]
    public void The_original_can_be_restored_and_stays()
    {
        var old = SaveOld();
        var library = Library();
        var world = Run(library, library.Open(old.World));
        world.ExecuteOrThrow(new SetPropertyCommand(old.A, "body", WorldValue.Of("changed")));
        for (var i = 0; i < WorldLibrary.MaxVersions + 3; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(6));
            world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of($"v{i}")));
            library.Save(world.CaptureSnapshot(), WorldMetadata.Empty, world.Types);
        }
        Assert.Equal(WorldLibrary.MaxVersions, library.Versions(old.World).Count);

        var back = Run(library, library.RestoreVersion(old.World, library.Originals(old.World).Single()));
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Get(back.CaptureSnapshot(), old.A, "body"));
        Assert.Equal(old.World, back.WorldId);
        Assert.Equal(old.Bytes, File.ReadAllBytes(library.Originals(old.World).Single().Path));
        // What it replaced is in the history, with its text.
        var replaced = Run(library, library.RestoreVersion(old.World, library.Versions(old.World)[0]));
        Assert.Equal("changed", Get(replaced.CaptureSnapshot(), old.A, "body"));
    }

    [Fact]
    public void Without_a_kept_original_nothing_is_converted_and_the_world_does_not_open()
    {
        var old = SaveOld();
        var library = Library();
        var history = Path.Combine(_root, "library", "History");
        Directory.CreateDirectory(history);
        File.WriteAllText(Path.Combine(history, old.World.ToString("D")), "in the way"); // so no folder can be made

        var error = Assert.Throws<WorldLoadException>(() => library.Open(old.World));

        Assert.Contains("could not be kept", error.Message);
        Assert.Equal(old.Bytes, File.ReadAllBytes(library.PathOf(old.World)));
        Assert.Empty(library.Contents(old.World).List());
    }

    [Theory]
    [InlineData("original")]
    [InlineData("converting")]
    [InlineData("contents")]
    [InlineData("converted world")]
    public void Stopping_at_any_step_leaves_the_old_world_and_the_next_open_converts_it(string step)
    {
        var old = SaveOld();
        var library = Library();
        library.BeforeStep = s => { if (s == step) throw new InvalidOperationException("stopped"); };
        Assert.Throws<InvalidOperationException>(() => library.Open(old.World));
        Assert.Equal(old.Bytes, File.ReadAllBytes(library.PathOf(old.World)));

        var again = Library();
        var world = Run(again, again.Open(old.World));
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Get(world.CaptureSnapshot(), old.A, "body"));
        Assert.Equal(old.Bytes, File.ReadAllBytes(Assert.Single(again.Originals(old.World)).Path));
    }

    [Fact]
    public async Task Clean_up_keeps_what_the_converted_world_names()
    {
        var old = SaveOld();
        var library = Library();
        library.Open(old.World);
        _time.Advance(TimeSpan.FromDays(3));
        var result = await library.CleanUpAsync(old.World, []);
        Assert.Null(result.Stopped);
        var world = Run(library, library.Open(old.World));
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Get(world.CaptureSnapshot(), old.A, "body"));
        Assert.Empty(WorldLibrary.CheckFiles(world.CaptureSnapshot(), world.Contents));
    }

    [Fact]
    public void An_object_that_would_not_come_back_the_same_keeps_its_contents_and_it_is_said()
    {
        var world = OldWorld();
        var bad = Note(world, "Bad", "a\0b");
        var good = Note(world, "Good", "fine");
        Library(old: true).Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true, world.Types);

        var library = Library();
        var loaded = library.Open(world.WorldId);
        Assert.Contains("'Bad'", Assert.Single(loaded.Warnings));
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal("a\0b", Get(library.Open(world.WorldId).Snapshot, bad, "body"));
            Assert.Equal("fine", Text(library, world.WorldId, library.Open(world.WorldId).Snapshot.Files, "/Notes/Good.txt"));
        }
        Assert.NotEqual("", Get(loaded.Snapshot, good, "file"));
        Assert.Single(library.Originals(world.WorldId)); // opening it again doesn't start over
    }

    [Fact]
    public void An_older_file_that_is_imported_converts_when_it_is_opened()
    {
        var old = SaveOld();
        var file = Path.Combine(_root, "old.oworld.json");
        File.WriteAllBytes(file, old.Bytes);
        var library = Library();
        var entry = library.Import(file);
        Assert.False(entry.Trusted);
        var world = Run(library, library.Open(entry.Id));
        Assert.Equal("line one\r\nline two\n\u65e5\u672c", Get(world.CaptureSnapshot(), old.A, "body"));
        Assert.False(library.IsTrusted(entry.Id, world.CaptureSnapshot()));
        Assert.Single(library.Originals(entry.Id));
    }

    [Theory]
    [InlineData("same", false)]
    [InlineData("other", true)]
    public void A_copy_of_a_library_app_counts_as_edited_only_when_it_was(string hash, bool edited)
    {
        var old = SaveOld(hash);
        var app = Library().Open(old.World).Snapshot.Objects[old.App];
        Assert.Equal(edited, Get(Library().Open(old.World).Snapshot, old.App, PropertyKeys.LibraryHash) != AppFiles.ContentHash(app, LinkedNote.Registry()));
        // Also when it isn't converted, e.g. because its extension was missing at the time.
        Assert.Equal(AppFiles.ContentHash(app with { App = app.App! }, LinkedNote.Registry()), AppFiles.ContentHash(app, LinkedNote.Registry()));
    }

    [Fact]
    public void An_older_app_file_converts_when_it_is_added()
    {
        var old = SaveOld();
        var types = LinkedNote.OldRegistry();
        var snapshot = WorldDocumentSerializer.Deserialize(old.Bytes, LinkedNote.OldRegistry).Snapshot;
        var id = Guid.NewGuid();
        var apps = new AppLibrary(Path.Combine(_root, "library"));
        apps.Save(id, AppFiles.Write(snapshot.Objects[old.App], [], types, id, 1, DateTimeOffset.UnixEpoch));

        var contents = new InMemoryContentStore();
        var file = apps.Open(id, LinkedNote.Registry, contents);
        var files = file.App.App!.World.Files;
        Assert.Equal("in the app", Encoding.UTF8.GetString(contents.ReadAll(files.At("/Notes/Inside.txt")!.Content!.Value)));
        Assert.Equal(AppFiles.ContentHash(file.App, file.Registry), file.App.GetProperty(PropertyKeys.LibraryHash).AsString());
    }

    [Fact]
    public void A_document_can_carry_small_files_itself()
    {
        var world = WorldRuntime.CreateNew(new InlineDispatcher(), LinkedNote.Registry());
        var note = Note(world, "Plan", "carried\r\ntext");
        var big = world.Contents.Add(new byte[300_000]);
        var binary = world.Contents.Add(new byte[] { 0, 255, 1 });
        world.ExecuteOrThrow(new CreateFileCommand(null, "b.bin", binary, null, _time.GetUtcNow()));
        var bytes = WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types, world.Contents);
        Assert.Contains("\"text\": \"carried\\r\\ntext\"", Encoding.UTF8.GetString(bytes));
        Assert.Equal(300_000, big.Size);

        var file = Path.Combine(_root, "sample.oworld.json");
        File.WriteAllBytes(file, bytes);
        var library = Library();
        var opened = Run(library, library.Open(library.Import(file).Id));
        Assert.Equal("carried\r\ntext", Get(opened.CaptureSnapshot(), note, "body"));
        Assert.Equal([0, 255, 1], opened.Contents.ReadAll(opened.Files.At("/b.bin")!.Content!.Value));
        Assert.Equal(_time.GetUtcNow(), opened.Files.At("/b.bin")!.Created);
        Assert.Empty(library.Originals(opened.WorldId));
    }
}
