using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Core.Tests;

/// <summary>The file tree in the world and its commands (Spec 41 §2).</summary>
public class FileTreeTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly WorldRuntime _world = TestWorld.Create();

    private static ContentRef Text(string text) => ContentRef.Of(System.Text.Encoding.UTF8.GetBytes(text));

    private FileId Do(FileCommand command)
    {
        var result = _world.Execute(command);
        Assert.True(result.Succeeded, result.Error);
        // Whatever a command leaves behind must also load again.
        Assert.NotNull(FileTree.TryCreate([.. _world.Files.Entries.Values], out var errors));
        Assert.Empty(errors);
        return result.FileId ?? default;
    }

    private string Refused(FileCommand command)
    {
        var before = _world.CaptureSnapshot();
        var result = _world.Execute(command);
        Assert.False(result.Succeeded);
        Assert.Same(before.Files, _world.Files);
        Assert.Equal(before.Revision, _world.Revision);
        return result.Error!;
    }

    private FileId Folder(string name, FileId? parent = null) => Do(new CreateFolderCommand(parent, name, T0));

    private FileId File(string name, string text = "text", FileId? parent = null) => Do(new CreateFileCommand(parent, name, Text(text), null, T0));

    private string[] Paths() => [.. _world.Files.Entries.Values.Where(e => !_world.Files.IsDeleted(e.Id)).Select(e => _world.Files.PathOf(e.Id)).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a\tb")]
    [InlineData("a\0b")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("C:")]
    [InlineData("a\"b")]
    [InlineData("a|b")]
    [InlineData("a?")]
    [InlineData("a*")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("Com1")]
    [InlineData("LPT9.txt")]
    [InlineData("aux.tar.gz")]
    [InlineData("con .txt")]
    public void A_name_that_cant_exist_in_Windows_is_refused(string name)
    {
        Assert.NotNull(WorldPath.ValidateName(name));
        Refused(new CreateFolderCommand(null, name, T0));
        Refused(new CreateFileCommand(null, name, Text("x"), null, T0));
        var file = File("ok.txt");
        Refused(new RenameFileCommand(file, name, null, T0));
        Refused(new CopyFileCommand(file, null, name, T0));
        Refused(new MoveFileCommand(file, null, T0, name));
        Assert.Null(FileTree.TryCreate([new FileEntry(FileId.New(), null, name, null)], out _));
    }

    [Fact]
    public void Names_that_are_fine()
    {
        foreach (var name in new[] { "a", ".gitignore", "a.b.c", "console.txt", "com10", "naïve 日本 😀.md", "a b", new string('x', 255) })
            Assert.Null(WorldPath.ValidateName(name));
        Assert.NotNull(WorldPath.ValidateName(new string('x', 256)));
        Assert.NotNull(WorldPath.ValidateName("half\ud800"));
    }

    [Fact]
    public void Paths_find_entries_without_regard_to_case()
    {
        var notes = Folder("Notes");
        var todo = File("Todo.md", parent: notes);

        Assert.Equal(todo, _world.Files.At("/notes/TODO.MD")!.Id);
        Assert.Equal(notes, _world.Files.At("/Notes/")!.Id);
        Assert.Equal("/Notes/Todo.md", _world.Files.PathOf(todo));
        Assert.Null(_world.Files.At("/"));
        Assert.Null(_world.Files.At("/Notes/Todo.md/x"));
        Assert.Null(_world.Files.At("/other"));
        foreach (var bad in new[] { "", "Notes", "\\Notes", "/Notes//Todo.md", "/../x", "/Notes/." })
            Assert.Throws<WorldFileException>(() => _world.Files.At(bad));
        Assert.Contains("already a file", Refused(new CreateFileCommand(notes, "TODO.md", Text("x"), null, T0)));
    }

    [Fact]
    public void Rename_and_move_keep_the_id_and_can_change_only_the_case()
    {
        var a = Folder("A");
        var b = Folder("B");
        var file = File("f.txt", parent: a);

        Do(new RenameFileCommand(file, "F.txt", null, T0));
        Do(new MoveFileCommand(a, b, T0));

        Assert.Equal(["/B", "/B/A", "/B/A/F.txt"], Paths());
        Assert.Equal("/B/A/F.txt", _world.Files.PathOf(file));
        Assert.Contains("into itself", Refused(new MoveFileCommand(b, a, T0)));
        Assert.Contains("into itself", Refused(new MoveFileCommand(b, b, T0)));
        Assert.Contains("is a file", Refused(new MoveFileCommand(b, File("top.txt"), T0)));
        Assert.Contains("no longer exists", Refused(new MoveFileCommand(file, FileId.New(), T0)));
    }

    [Fact]
    public void Copying_a_folder_copies_what_is_in_it_under_new_ids_and_stores_nothing_twice()
    {
        var a = Folder("A");
        var inner = Folder("Inner", a);
        var file = File("f.txt", "contents", inner);
        var size = _world.Files.TotalBytes;

        var copy = Do(new CopyFileCommand(a, null, "A (2)", T0));

        Assert.Equal(["/A", "/A (2)", "/A (2)/Inner", "/A (2)/Inner/f.txt", "/A/Inner", "/A/Inner/f.txt"], Paths());
        Assert.NotEqual(a, copy);
        Assert.NotEqual(file, _world.Files.At("/A (2)/Inner/f.txt")!.Id);
        Assert.Equal(size, _world.Files.TotalBytes);

        Do(new WriteFileCommand(file, Text("changed"), T0.AddHours(1)));
        Assert.Equal(Text("contents"), _world.Files.At("/A (2)/Inner/f.txt")!.Content);
        Assert.Equal(T0.AddHours(1), _world.Files.Find(file)!.Modified);
        Assert.Equal(T0, _world.Files.Find(file)!.Created);
    }

    [Fact]
    public void Folders_go_32_deep_and_no_deeper()
    {
        FileId? parent = null;
        for (var i = 0; i < WorldPath.MaxDepth; i++)
            parent = Folder("d", parent);
        File("deepest.txt", parent: parent);
        Assert.Contains("32 deep", Refused(new CreateFolderCommand(parent, "more", T0)));

        var two = Folder("two");
        Folder("inside", two);
        var above = _world.Files.Find(parent!.Value)!.ParentId!.Value;
        Assert.Contains("32 deep", Refused(new MoveFileCommand(two, above, T0)));
        Assert.Contains("32 deep", Refused(new CopyFileCommand(two, above, "copy", T0)));
        Do(new MoveFileCommand(Folder("one"), above, T0));
    }

    [Fact]
    public void Deleting_and_restoring()
    {
        var notes = Folder("Notes");
        var file = File("a.md", parent: notes);
        Do(new DeleteFileCommand(file, T0));
        var second = File("a.md", "second", notes);

        Assert.Equal(["/Notes", "/Notes/a.md"], Paths());
        Assert.Contains("already a file", Refused(new RestoreFileCommand(file, T0)));
        Do(new RestoreFileCommand(file, T0, "a (2).md"));
        Assert.Equal(["/Notes", "/Notes/a (2).md", "/Notes/a.md"], Paths());

        // A folder goes with what is in it, and comes back with it; what was deleted before stays deleted.
        Do(new DeleteFileCommand(second, T0));
        Do(new DeleteFileCommand(notes, T0));
        Assert.Empty(Paths());
        Assert.Contains("recycle bin", Refused(new WriteFileCommand(file, Text("no"), T0)));
        Assert.Equal(2, _world.Files.RecycleBin.Count());
        Do(new RestoreFileCommand(notes, T0));
        Assert.Equal(["/Notes", "/Notes/a (2).md"], Paths());

        // Its folder is gone for good, so it comes back at the top.
        Do(new PurgeFilesCommand([notes], T0));
        Do(new RestoreFileCommand(second, T0));
        Assert.Equal(["/a.md"], Paths());
        Assert.Equal(Text("second").Size, _world.Files.TotalBytes);
    }

    [Fact]
    public void Something_deleted_from_a_folder_that_then_moves_deeper_still_loads()
    {
        var folder = Folder("F");
        var inner = Folder("G", folder);
        for (FileId? p = inner, i = null; _world.Files.DepthOf(p) < 30; i = p)
            p = Folder("x", p);
        Do(new DeleteFileCommand(inner, T0));

        Do(new MoveFileCommand(folder, Folder("Outer", Folder("Outermost")), T0));

        Assert.Contains("32 deep", Refused(new RestoreFileCommand(inner, T0)));
    }

    [Fact]
    public void Limits_refuse_growth_only()
    {
        _world.FileLimits = new WorldFileLimits { MaxFileBytes = 10, MaxWorldBytes = 20, MaxEntries = 4 };
        var a = File("a", "1234567890");
        Assert.Contains("a file can be at most 10 bytes", Refused(new CreateFileCommand(null, "b", Text("12345678901"), null, T0)));
        Assert.Contains("a file can be at most", Refused(new WriteFileCommand(a, Text("12345678901"), T0)));
        var b = File("b", "abcdefghij");
        Assert.Contains("together", Refused(new CreateFileCommand(null, "c", Text("x"), null, T0)));
        File("same contents, no more space", "1234567890");
        Folder("folder");
        Assert.Contains("at most 4 files", Refused(new CreateFolderCommand(null, "one too many", T0)));

        // Deleting frees nothing until the bin is emptied, and a world over its limits can be tidied up.
        _world.FileLimits = new WorldFileLimits { MaxFileBytes = 1, MaxWorldBytes = 1, MaxEntries = 1 };
        Do(new RenameFileCommand(a, "renamed", null, T0));
        Do(new DeleteFileCommand(b, T0));
        Assert.Equal(20, _world.Files.TotalBytes);
        Do(new PurgeFilesCommand([b], T0));
        Assert.Equal(10, _world.Files.TotalBytes);
    }

    [Fact]
    public void A_change_marks_the_world_unsaved_and_says_what_happened()
    {
        var changes = _world.RecordChanges();
        var saved = _world.PersistentRevision;
        var notes = Folder("Notes");
        Assert.True(_world.PersistentRevision > saved);
        var file = File("a.md", "one", notes);
        Do(new WriteFileCommand(file, Text("two"), T0));
        Do(new RenameFileCommand(notes, "Texts", null, T0));

        Assert.All(changes, c => Assert.Equal((WorldChangeKind.FilesChanged, _world.RootId), (c.Kind, c.ObjectId)));
        Assert.Equal(
            [(FileChangeKind.Created, "/Notes", null), (FileChangeKind.Created, "/Notes/a.md", null), (FileChangeKind.Written, "/Notes/a.md", null), (FileChangeKind.Renamed, "/Texts", "/Notes")],
            changes.SelectMany(c => c.Files).Select(f => (f.Kind, f.Path, f.OldPath)));

        // Writing the same contents again changes nothing.
        var revision = _world.Revision;
        Do(new WriteFileCommand(file, Text("two"), T0.AddDays(1)));
        Do(new SetFileReadOnlyCommand(file, false, T0));
        Assert.Equal(revision, _world.Revision);
    }

    [Fact]
    public void Entries_put_directly_are_checked_as_a_whole()
    {
        var a = Folder("A");
        var x = new FileEntry(FileId.New(), a, "x", null);
        var y = new FileEntry(FileId.New(), x.Id, "y", Text("y"));
        Do(new SetFileEntriesCommand([y, x], [], T0));
        Assert.Equal(["/A", "/A/x", "/A/x/y"], Paths());

        Refused(new SetFileEntriesCommand([], [a], T0)); // what is in it would be left behind
        Refused(new SetFileEntriesCommand([x with { ParentId = x.Id }], [], T0));
        Refused(new SetFileEntriesCommand([x with { Id = FileId.New() }], [], T0)); // the name is taken
        Refused(new SetFileEntriesCommand([y with { Content = new ContentRef("../../secret", 1) }], [], T0));
        Do(new SetFileEntriesCommand([], [a, x.Id, y.Id], T0));
        Assert.True(_world.Files.IsEmpty);
        Assert.Equal(0, _world.Files.TotalBytes);
    }

    [Fact]
    public void A_property_holds_a_file_by_id()
    {
        var id = FileId.New();
        var property = new Schema.PropertyDefinition("file", Values.ValueKind.String, Values.WorldValue.Of("")) { WorldFile = true };

        Assert.Equal($"file:{id}", new FileReference(id).ToString());
        Assert.True(FileReference.TryParse($"file:{id}", out var own));
        Assert.Equal(new FileReference(id), own);
        Assert.True(FileReference.TryParse(new FileReference(id, OfWorld: true).ToString(), out var world));
        Assert.True(world.OfWorld);
        Assert.Null(property.Validate(Values.WorldValue.Of($"file:{id}"), out _));
        Assert.Null(property.Validate(Values.WorldValue.Of(""), out _));
        foreach (var bad in new[] { "/Notes/a.md", "file:", "file:nope", "C:/a.txt" })
            Assert.NotNull(property.Validate(Values.WorldValue.Of(bad), out _));
        Assert.Throws<ArgumentException>(() => new Schema.PropertyDefinition("n", Values.ValueKind.Int, Values.WorldValue.Of(1)) { WorldFile = true });
    }

    [Fact]
    public void Free_names()
    {
        var taken = new HashSet<string>(["a.txt", "a (2).txt", ".env"], WorldPath.Comparer);
        Assert.Equal("A (3).txt", WorldPath.FreeName("A.txt", taken.Contains));
        Assert.Equal("b.txt", WorldPath.FreeName("b.txt", taken.Contains));
        Assert.Equal(".env (2)", WorldPath.FreeName(".env", taken.Contains));
        var longest = new string('x', 251) + ".txt";
        var free = WorldPath.FreeName(longest, n => n == longest);
        Assert.Null(WorldPath.ValidateName(free));
        Assert.EndsWith(" (2).txt", free);

        Assert.Equal("Q1_Q2 plan_", WorldPath.MakeName(" Q1/Q2 plan? ", "x"));
        Assert.Equal("_CON", WorldPath.MakeName("CON", "x"));
        Assert.Equal("x", WorldPath.MakeName("...", "x"));
    }

    [Fact]
    public void A_world_with_20000_files_stays_quick_to_change()
    {
        var entries = Enumerable.Range(0, 19_900).Select(i => new FileEntry(FileId.New(), null, $"file {i}.txt", Text($"{i}"))).ToList();
        Do(new SetFileEntriesCommand(entries, [], T0));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
            Assert.True(_world.Execute(new WriteFileCommand(entries[i].Id, Text($"new {i}"), T0)).Succeeded);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed}");
    }
}
