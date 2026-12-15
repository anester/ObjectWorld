using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence.Tests;

/// <summary>Spec 1b: the world library on disk.</summary>
public sealed class WorldLibraryTests : IDisposable
{
    private readonly string _root = TestSupport.TempDirectory();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private WorldLibrary Library() => new(_root, _time);

    private static WorldRuntime World(string title, string? behavior = null)
    {
        var world = TestSupport.NewWorld();
        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(title)));
        var button = world.Execute(new CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        if (behavior is not null)
            world.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, behavior));
        return world;
    }

    [Fact]
    public void Add_WritesTheWorldByIdAndIndexesIt()
    {
        var library = Library();
        var world = World("Orders");

        var entry = library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true);

        Assert.Equal("Orders", entry.Title);
        Assert.Equal(1, entry.ObjectCount);
        Assert.True(File.Exists(Path.Combine(_root, "Worlds", $"{world.WorldId:D}.oworld.json")));
        Assert.True(File.Exists(Path.Combine(_root, "library.json")));
        var reopened = Library();
        Assert.Equal(["Orders"], reopened.Worlds.Select(w => w.Title));
        Assert.True(reopened.IsTrusted(world.WorldId, reopened.Open(world.WorldId).Snapshot));
    }

    [Fact]
    public void Worlds_AreListedMostRecentlyOpenedFirst()
    {
        var library = Library();
        var a = World("A");
        var b = World("B");
        library.Add(a.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        _time.Advance(TimeSpan.FromMinutes(1));
        library.Add(b.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        Assert.Equal(["B", "A"], library.Worlds.Select(w => w.Title));

        _time.Advance(TimeSpan.FromMinutes(1));
        library.Open(a.WorldId);
        Assert.Equal(["A", "B"], library.Worlds.Select(w => w.Title));
    }

    [Fact]
    public void ChangingSharedCodeAsksForTrustAgain()
    {
        var library = Library();
        var world = World("Scripts", "Print(1);");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true);
        var before = WorldLibrary.BehaviorHash(world.CaptureSnapshot());

        world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("A", "public class A { }")]));
        var withCode = WorldLibrary.BehaviorHash(world.CaptureSnapshot());
        world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("A", "public class A { int x; }")]));

        Assert.NotEqual(before, withCode);
        Assert.NotEqual(withCode, WorldLibrary.BehaviorHash(world.CaptureSnapshot()));
        // Edited outside the app, the world is no longer what was trusted.
        var snapshot = world.CaptureSnapshot();
        Assert.False(library.IsTrusted(world.WorldId, snapshot));
    }

    [Fact]
    public void Trust_FollowsInAppEdits_ButNotOutsideOnes()
    {
        var library = Library();
        var world = World("Scripts", "Print(1);");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true);

        // Edited in the app and saved: still trusted.
        var button = world.CaptureSnapshot().Desktop.Children[0];
        world.ExecuteOrThrow(new BindBehaviorCommand(button, SlotNames.Click, "Print(2);"));
        library.Save(world.CaptureSnapshot(), WorldMetadata.Empty);
        Assert.True(library.IsTrusted(world.WorldId, Library().Open(world.WorldId).Snapshot));

        // Edited outside the app: the code is not what was trusted.
        var path = library.PathOf(world.WorldId);
        File.WriteAllText(path, File.ReadAllText(path).Replace("Print(2);", "Print(666);"));
        var reopened = Library();
        var snapshot = reopened.Open(world.WorldId).Snapshot;
        Assert.False(reopened.IsTrusted(world.WorldId, snapshot));
        Assert.Contains("changed outside", reopened.TrustLostReason(world.WorldId, snapshot));

        reopened.Trust(world.WorldId, snapshot);
        Assert.True(Library().IsTrusted(world.WorldId, snapshot));
    }

    [Fact]
    public void Import_IsUntrusted_AndGetsANewIdWhenAlreadyPresent()
    {
        var library = Library();
        var world = World("Shared", "Print(1);");
        var file = Path.Combine(TestSupport.TempDirectory(), "shared.oworld.json");
        File.WriteAllBytes(file, WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, _time.GetUtcNow()));

        var first = library.Import(file);
        var second = library.Import(file);

        Assert.Equal(world.WorldId, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("imported", first.Origin);
        Assert.False(library.IsTrusted(first.Id, library.Open(first.Id).Snapshot));
        Assert.Throws<WorldLoadException>(() => library.Import(Path.Combine(_root, "missing.oworld.json")));
    }

    [Fact]
    public void Export_WritesTheSavedFile_UnderATitleBasedName()
    {
        var library = Library();
        var world = World("Q4: Sales / Ops");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        var name = WorldLibrary.ExportFileName("Q4: Sales / Ops");
        Assert.Equal("Q4_ Sales _ Ops.oworld.json", name);

        var target = Path.Combine(TestSupport.TempDirectory(), name);
        library.Export(world.WorldId, target);
        Assert.Equal("Q4: Sales / Ops", WorldLibrary.TitleOf(WorldDocumentSerializer.Deserialize(File.ReadAllBytes(target)).Snapshot));
    }

    [Fact]
    public void Trash_RestoreAndPermanentDelete()
    {
        var library = Library();
        var keep = World("Keep");
        var bin = World("Bin");
        library.Add(keep.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        library.Add(bin.CaptureSnapshot(), WorldMetadata.Empty, "created", true);

        library.MoveToTrash(bin.WorldId);
        Assert.Equal(["Keep"], library.Worlds.Select(w => w.Title));
        Assert.Equal(["Bin"], library.Trash.Select(w => w.Title));
        Assert.True(File.Exists(Path.Combine(_root, "Trash", $"{bin.WorldId:D}.oworld.json")));

        library.Restore(bin.WorldId);
        Assert.Empty(library.Trash);
        Assert.True(library.Find(bin.WorldId)!.Trusted); // trust comes back with it

        library.MoveToTrash(bin.WorldId);
        library.EmptyTrash();
        Assert.Null(library.Find(bin.WorldId));
        Assert.False(File.Exists(Path.Combine(_root, "Trash", $"{bin.WorldId:D}.oworld.json")));
        Assert.Single(Library().Worlds);
    }

    [Fact]
    public void Saves_KeepAtMostTenVersions_SpacedFiveMinutesApart()
    {
        var library = Library();
        var world = World("Versions");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        var label = world.Execute(new CreateObjectCommand(TypeKeys.Label, "L")).ObjectId!.Value;

        for (var i = 0; i < 30; i++)
        {
            world.ExecuteOrThrow(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of($"v{i}")));
            library.Save(world.CaptureSnapshot(), WorldMetadata.Empty);
            _time.Advance(TimeSpan.FromMinutes(i % 2 == 0 ? 1 : 6)); // every other save is far enough apart
        }

        var versions = library.Versions(world.WorldId);
        Assert.Equal(WorldLibrary.MaxVersions, versions.Count);
        Assert.True(versions.Zip(versions.Skip(1)).All(p => p.First.SavedAt - p.Second.SavedAt >= WorldLibrary.VersionInterval));

        var older = versions[^1];
        var restored = library.RestoreVersion(world.WorldId, older);
        Assert.Equal(world.WorldId, restored.Snapshot.WorldId);
        Assert.NotEqual("v29", restored.Snapshot.Objects[label].GetProperty(PropertyKeys.Text).AsString());
    }

    [Fact]
    public void Duplicate_AndRename()
    {
        var library = Library();
        var world = World("Report", "Print(1);");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);

        var copy = library.Duplicate(world.WorldId);
        Assert.Equal("Report copy", copy.Title);
        Assert.NotEqual(world.WorldId, copy.Id);
        Assert.True(library.IsTrusted(copy.Id, library.Open(copy.Id).Snapshot));

        library.Rename(copy.Id, "Report draft");
        Assert.Equal("Report draft", library.Find(copy.Id)!.Title);
        Assert.Equal("Report draft", WorldLibrary.TitleOf(library.Open(copy.Id).Snapshot));
        Assert.True(library.IsTrusted(copy.Id, library.Open(copy.Id).Snapshot));
    }

    [Fact]
    public void UntitledNames_CountUp_AndSamplesAreFoundByKey()
    {
        var library = Library();
        Assert.Equal("Untitled world", library.NextUntitledTitle());
        library.Add(World("Untitled world").CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        Assert.Equal("Untitled world 2", library.NextUntitledTitle());

        var sample = World("Orders sample");
        library.Add(sample.CaptureSnapshot(), WorldMetadata.Empty, "sample:orders", true);
        Assert.Equal(sample.WorldId, library.FindSample("orders")!.Id);
        Assert.Null(library.FindSample("counter"));
    }

    [Theory]
    [InlineData("C:\\")]
    [InlineData("\\")]
    [InlineData(" ")]
    public void ADriveRootOrEmptyPath_IsRefused(string root) =>
        Assert.Throws<ArgumentException>(() => new WorldLibrary(root, _time));

    [Fact]
    public void ALostIndex_IsRebuiltFromTheFiles_WithEverythingUntrusted()
    {
        var library = Library();
        var world = World("Survivor");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        File.WriteAllText(Path.Combine(_root, "library.json"), "{ broken");

        var rebuilt = Library();
        var entry = Assert.Single(rebuilt.Worlds);
        Assert.Equal("Survivor", entry.Title);
        Assert.False(entry.Trusted);
        Assert.Contains("rebuilt", rebuilt.IndexWarning);
    }

    // ---- State (Spec 29 §1) ----

    private static void WriteState(WorldLibrary library, Guid id, string text)
    {
        Directory.CreateDirectory(library.StateFolder);
        File.WriteAllText(library.StatePath(id), text);
    }

    [Fact]
    public void State_FollowsTheWorld_DuplicateCopiesIt_TrashKeepsIt_DeleteForeverRemovesIt()
    {
        var library = Library();
        var world = World("Counter");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        Assert.False(Directory.Exists(library.StateFolder)); // the library never makes it by itself

        var plain = library.Duplicate(world.WorldId);
        Assert.False(File.Exists(library.StatePath(plain.Id))); // no state: the copy has none

        WriteState(library, world.WorldId, "state of the original");
        var flushed = new List<Guid>();
        library.StateAboutToBeCopied = flushed.Add;
        var copy = library.Duplicate(world.WorldId);
        Assert.Equal([world.WorldId], flushed);
        Assert.Equal("state of the original", File.ReadAllText(library.StatePath(copy.Id)));

        library.MoveToTrash(world.WorldId);
        Assert.True(File.Exists(library.StatePath(world.WorldId)));
        library.Restore(world.WorldId);
        Assert.True(File.Exists(library.StatePath(world.WorldId)));

        var released = new List<Guid>();
        library.StateAboutToBeDeleted = released.Add;
        library.MoveToTrash(world.WorldId);
        library.EmptyTrash();
        Assert.False(File.Exists(library.StatePath(world.WorldId)));
        Assert.Equal([world.WorldId], released);
        Assert.True(File.Exists(library.StatePath(copy.Id))); // the copy's own file is its own
    }

    [Fact]
    public void ImportedWorlds_StartWithNoState()
    {
        var library = Library();
        var world = World("Shared");
        library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", true);
        WriteState(library, world.WorldId, "x");
        var file = Path.Combine(_root, "export", "shared.oworld");
        library.Export(world.WorldId, file);

        var imported = library.Import(file); // same ID in the library: it gets a new one
        Assert.NotEqual(world.WorldId, imported.Id);
        Assert.False(File.Exists(library.StatePath(imported.Id)));
    }
}
