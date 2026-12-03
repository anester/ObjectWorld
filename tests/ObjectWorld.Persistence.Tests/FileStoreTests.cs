using ObjectWorld.Core.Handles;
using static ObjectWorld.Persistence.Tests.TestSupport;

namespace ObjectWorld.Persistence.Tests;

public sealed class FileStoreTests : IDisposable
{
    private readonly string _dir = TempDirectory();
    private readonly WorldFileStore _store = new();

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_dir))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_dir, recursive: true);
    }

    private string PathFor(string name) => Path.Combine(_dir, name + WorldFormat.FileExtension);

    [Fact]
    public async Task SaveThenLoad_RoundTrips()
    {
        var world = NewWorld();
        world.Create<CounterObject>("Count").Value = 3;
        var path = PathFor("counter");

        Assert.Equal(SaveOutcome.Saved, await _store.SaveAsync(path, world.CaptureSnapshot(), new WorldMetadata("ws")));
        var loaded = await _store.LoadAsync(path);

        AssertGraphEqual(world.CaptureSnapshot(), loaded.Snapshot);
        Assert.Equal("ws", loaded.Metadata.WorkspaceText);
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp"));
    }

    [Fact]
    public async Task Overwrite_KeepsPreviousVersionAsBackup()
    {
        var world = NewWorld();
        var count = world.Create<CounterObject>("Count");
        var path = PathFor("w");

        count.Value = 1;
        await _store.SaveAsync(path, world.CaptureSnapshot(), WorldMetadata.Empty);
        count.Value = 2;
        await _store.SaveAsync(path, world.CaptureSnapshot(), WorldMetadata.Empty);

        var current = await _store.LoadAsync(path);
        var backup = await _store.LoadAsync(WorldFileStore.BackupPathFor(path));
        Assert.Equal(2, current.Snapshot.Objects[count.Id].GetProperty("value").AsInt());
        Assert.Equal(1, backup.Snapshot.Objects[count.Id].GetProperty("value").AsInt());
    }

    [Fact]
    public async Task FailedSave_LeavesExistingFileIntact() // A16
    {
        var world = NewWorld();
        var count = world.Create<CounterObject>("Count");
        var path = PathFor("locked");
        count.Value = 1;
        await _store.SaveAsync(path, world.CaptureSnapshot(), WorldMetadata.Empty);
        var original = await File.ReadAllBytesAsync(path);

        File.SetAttributes(path, FileAttributes.ReadOnly);
        count.Value = 2;
        await Assert.ThrowsAnyAsync<Exception>(() => _store.SaveAsync(path, world.CaptureSnapshot(), WorldMetadata.Empty));

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.EnumerateFiles(_dir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task OlderSnapshot_NeverOverwritesNewer() // A16 (ordering)
    {
        var world = NewWorld();
        var count = world.Create<CounterObject>("Count");
        var path = PathFor("ordered");
        count.Value = 1;
        var older = world.CaptureSnapshot();
        count.Value = 2;
        var newer = world.CaptureSnapshot();

        Assert.Equal(SaveOutcome.Saved, await _store.SaveAsync(path, newer, WorldMetadata.Empty));
        Assert.Equal(SaveOutcome.Superseded, await _store.SaveAsync(path, older, WorldMetadata.Empty));

        var loaded = await _store.LoadAsync(path);
        Assert.Equal(2, loaded.Snapshot.Objects[count.Id].GetProperty("value").AsInt());
    }

    [Fact]
    public async Task ConcurrentSaves_AreSerialized()
    {
        var world = NewWorld();
        var count = world.Create<CounterObject>("Count");
        var snapshots = new List<Core.Runtime.WorldSnapshot>();
        for (var i = 0; i < 10; i++)
        {
            count.Value = i;
            snapshots.Add(world.CaptureSnapshot());
        }
        var path = PathFor("concurrent");

        await Task.WhenAll(snapshots.Select(s => _store.SaveAsync(path, s, WorldMetadata.Empty)));

        var loaded = await _store.LoadAsync(path);
        Assert.Equal(9, loaded.Snapshot.Objects[count.Id].GetProperty("value").AsInt());
    }

    [Fact]
    public async Task CorruptFile_IsRejected_AndNotModified() // A13
    {
        var path = PathFor("corrupt");
        await File.WriteAllTextAsync(path, "{ \"formatVersion\": 1, \"objects\": [ { \"id\": ");
        var before = await File.ReadAllBytesAsync(path);

        await Assert.ThrowsAsync<WorldLoadException>(() => _store.LoadAsync(path));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task MissingFile_IsAWorldLoadException() =>
        await Assert.ThrowsAsync<WorldLoadException>(() => _store.LoadAsync(PathFor("nope")));
}
