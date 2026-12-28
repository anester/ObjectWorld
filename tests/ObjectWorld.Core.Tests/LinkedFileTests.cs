using System.Text;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Tests;

namespace ObjectWorld.Core.Tests;

/// <summary>Objects that are links to files (Spec 41 §10): both sides stay the same, whoever changes which.</summary>
public class LinkedFileTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private sealed class Inline : Threading.IWorldDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
    }

    private readonly WorldRuntime _world = WorldRuntime.CreateNew(new Inline(), LinkedNote.Registry());

    private ObjectId Note(string name, string body = "", bool locked = false) =>
        _world.ExecuteOrThrow(new CreateObjectCommand(LinkedNote.Key, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["body"] = WorldValue.Of(body), ["locked"] = WorldValue.Of(locked),
        })).ObjectId!.Value;

    private string Body(ObjectId id) => _world.GetSnapshot(id).GetProperty("body").AsString();
    private string Status(ObjectId id) => _world.GetSnapshot(id).GetProperty("fileStatus").AsString();
    private void Set(ObjectId id, string key, object value) => _world.ExecuteOrThrow(new SetPropertyCommand(id, key, WorldValue.FromObject(value)));
    private FileEntry FileOf(ObjectId id) => _world.Files.Find(new FileId(id.Value))!;
    private string Stored(string path) => Encoding.UTF8.GetString(_world.Contents.ReadAll(_world.Files.At(path)!.Content!.Value));
    private void WriteFile(FileId id, string text) => _world.ExecuteOrThrow(new WriteFileCommand(id, _world.Contents.Add(Encoding.UTF8.GetBytes(text)), T0));

    [Fact]
    public void Creating_an_object_creates_its_file()
    {
        var a = Note("Plan", "one");
        var b = Note("Plan", "two", locked: true);
        var c = Note("a/b:c.txt");

        Assert.Equal("one", Stored("/Notes/Plan.txt"));
        Assert.Equal("two", Stored("/Notes/Plan (2).txt"));
        Assert.NotNull(_world.Files.At("/Notes/a_b_c.txt"));
        Assert.True(FileOf(b).ReadOnly);
        Assert.False(FileOf(a).ReadOnly);
        Assert.Equal("text", FileOf(a).TypeId);
        Assert.Equal("", Status(c));
    }

    [Fact]
    public void A_change_to_the_object_is_a_change_to_the_file()
    {
        var id = Note("Plan", "one");
        var changes = new List<WorldChange>();
        _world.Changed += (_, c) => changes.Add(c);

        Set(id, "body", "two");
        Set(id, "locked", true);

        Assert.Equal("two", Stored("/Notes/Plan.txt"));
        Assert.True(FileOf(id).ReadOnly);
        Assert.Equal([WorldChangeKind.PropertiesChanged, WorldChangeKind.FilesChanged, WorldChangeKind.PropertiesChanged, WorldChangeKind.FilesChanged], changes.Select(c => c.Kind));
        Assert.Equal(["body"], changes[0].ChangedKeys);
    }

    [Fact]
    public void A_change_to_the_file_is_a_change_to_every_object_that_links_to_it()
    {
        var a = Note("Plan", "one");
        var b = Note("Other", "other");
        Set(b, "file", new FileReference(FileOf(a).Id).ToString());
        Assert.Equal("one", Body(b));
        var changed = new List<ObjectId>();
        _world.Changed += (_, c) => { if (c.Kind == WorldChangeKind.PropertiesChanged && c.ChangedKeys.Contains("body")) changed.Add(c.ObjectId); };

        WriteFile(FileOf(a).Id, "two");
        Assert.Equal(("two", "two"), (Body(a), Body(b)));
        Set(b, "body", "three");
        Assert.Equal(("three", "three"), (Body(a), Body(b)));
        Assert.Equal(new[] { a, b, b, a }.Order(Comparer<ObjectId>.Create((x, y) => x.Value.CompareTo(y.Value))), changed.Order(Comparer<ObjectId>.Create((x, y) => x.Value.CompareTo(y.Value))));
        Assert.Equal("other", Stored("/Notes/Other.txt")); // what it linked to before stays as it was
    }

    [Fact]
    public void Renaming_or_moving_the_file_keeps_the_link()
    {
        var id = Note("Plan", "one");
        _world.ExecuteOrThrow(new RenameFileCommand(FileOf(id).Id, "Renamed.txt", "text", T0));
        _world.ExecuteOrThrow(new MoveFileCommand(FileOf(id).Id, null, T0));
        Set(id, "body", "two");
        Assert.Equal("two", Stored("/Renamed.txt"));
    }

    [Fact]
    public void A_missing_file_is_said_and_never_written_over()
    {
        var id = Note("Plan", "one");
        var reference = _world.GetSnapshot(id).GetProperty("file");
        _world.ExecuteOrThrow(new DeleteFileCommand(FileOf(id).Id, T0));

        Assert.Equal("", Body(id));
        Assert.Contains("recycle bin", Status(id));
        Assert.Contains("recycle bin", _world.Execute(new SetPropertyCommand(id, "body", WorldValue.Of("lost"))).Error);
        Assert.True(_world.Execute(new SetPropertyCommand(id, "color", WorldValue.Of("red"))).Succeeded);
        Assert.Equal(reference, _world.GetSnapshot(id).GetProperty("file"));

        _world.ExecuteOrThrow(new RestoreFileCommand(FileOf(id).Id, T0));
        Assert.Equal(("one", ""), (Body(id), Status(id)));

        _world.ExecuteOrThrow(new PurgeFilesCommand([FileOf(id).Id], T0));
        Assert.Equal("Its file is missing.", Status(id));
    }

    [Fact]
    public void A_file_it_cannot_show_is_said_and_never_written_over()
    {
        var id = Note("Plan", "one");
        _world.ExecuteOrThrow(new RenameFileCommand(FileOf(id).Id, "Plan.bin", null, T0));
        Assert.Equal(("", "Not a note."), (Body(id), Status(id)));
        Assert.False(_world.Execute(new SetPropertyCommand(id, "body", WorldValue.Of("x"))).Succeeded);

        _world.ExecuteOrThrow(new RenameFileCommand(FileOf(id).Id, "Plan.txt", "text", T0));
        Assert.Equal("one", Body(id));
        WriteFile(FileOf(id).Id, new string('x', 1001)); // over the property's own limit
        Assert.Contains("1000", Status(id));
        WriteFile(FileOf(id).Id, new string('x', 4001));
        Assert.Contains("too large", Status(id));
        Assert.Equal(4001, FileOf(id).Size);
    }

    [Fact]
    public void A_refused_write_changes_neither_side()
    {
        var id = Note("Plan", "one");
        var before = _world.CaptureSnapshot();
        Assert.Contains("No nulls", _world.Execute(new SetPropertyCommand(id, "body", WorldValue.Of("a\0b"))).Error);
        _world.FileLimits = _world.FileLimits with { MaxFileBytes = 5 };
        Assert.False(_world.Execute(new SetPropertyCommand(id, "body", WorldValue.Of("123456"))).Succeeded);
        Assert.False(_world.Execute(new CreateObjectCommand(LinkedNote.Key, "Big", InitialProperties: new Dictionary<string, WorldValue> { ["body"] = WorldValue.Of("123456") })).Succeeded);

        Assert.Equal(before.Revision, _world.Revision);
        Assert.Same(before.Files, _world.Files);
        Assert.Equal("one", Body(id));
        Set(id, "body", "12345");
    }

    [Fact]
    public void Choosing_a_file_and_changing_its_contents_are_two_steps()
    {
        var (a, b) = (Note("A", "a"), Note("B", "b"));
        var result = _world.Execute(new SetPropertiesCommand(b, new Dictionary<string, WorldValue> { ["file"] = _world.GetSnapshot(a).GetProperty("file"), ["body"] = WorldValue.Of("c") }));
        Assert.False(result.Succeeded);
        Assert.Equal(("a", "b"), (Body(a), Body(b)));
        Assert.False(_world.Execute(new SetPropertyCommand(b, "file", WorldValue.Of(new FileReference(FileOf(a).Id, OfWorld: true).ToString()))).Succeeded);

        Set(b, "file", ""); // back to a file of its own, with what it shows
        Assert.Equal("b", Stored("/Notes/B (2).txt"));
    }

    [Fact]
    public void Deleting_the_object_leaves_the_file_and_a_clone_has_its_own()
    {
        var id = Note("Plan", "one");
        var clone = _world.Clone(_world.Get(id)).Id;
        Set(clone, "body", "copy");
        Assert.Equal("one", Body(id));
        Assert.Equal("copy", Stored("/Notes/Plan 2.txt"));

        _world.Delete(id);
        Assert.Equal("one", Stored("/Notes/Plan.txt"));
    }

    [Fact]
    public void Restoring_a_deleted_object_shows_the_file_as_it_is_now()
    {
        var id = Note("Plan", "one");
        var snapshot = _world.GetSnapshot(id);
        _world.Delete(id);
        WriteFile(new FileId(id.Value), "two");
        _world.ExecuteOrThrow(new RestoreObjectsCommand([snapshot], 1));
        Assert.Equal("two", Body(id));
        Assert.Single(_world.Files.Entries.Values, e => !e.IsFolder);
    }

    [Fact]
    public void Contents_that_arrive_later_are_read_and_a_change_before_that_loses_nothing()
    {
        var id = Note("Plan", "one");
        var contents = _world.Contents;
        var saved = _world.CaptureSnapshot();
        var note = saved.Objects[id];
        // As it comes from a saved world: only what is the object's own.
        saved = saved with { Objects = saved.Objects.SetItem(id, note with { LoadedFile = null, Properties = note.Properties.SetItem("body", WorldValue.Of("")) }) };

        var world = WorldRuntime.Restore(saved, new Inline(), LinkedNote.Registry());
        Assert.False(world.Execute(new SetPropertyCommand(id, "body", WorldValue.Of("x"))).Succeeded); // the contents aren't here
        world.ExecuteOrThrow(new SetPropertyCommand(id, "color", WorldValue.Of("red")));
        var revision = world.PersistentRevision;
        world.Contents = contents;
        Assert.Equal("one", world.GetSnapshot(id).GetProperty("body").AsString());
        Assert.Equal("", world.GetSnapshot(id).GetProperty("fileStatus").AsString());
        Assert.Equal(revision, world.PersistentRevision);
    }
}
