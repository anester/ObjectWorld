using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Files.Tests;

/// <summary>Spec 7 §8: watching, debounced, limited per world, and cleaned up.</summary>
public sealed class WatchTests : IDisposable
{
    private readonly FilesTestWorld _w = new();

    public void Dispose() => _w.Dispose();

    [Fact]
    public void Debouncer_FiresOnce_500msAfterTheLastEvent_WithTheLastEvent()
    {
        var time = new FakeTimeProvider();
        var fired = new List<(string, string)>();
        using var debouncer = new Debouncer(Debouncer.DefaultDelay, time, (p, c) => fired.Add((p, c)));

        debouncer.Signal("a", "created");
        time.Advance(TimeSpan.FromMilliseconds(300));
        debouncer.Signal("a", "changed");
        time.Advance(TimeSpan.FromMilliseconds(300));
        debouncer.Signal("b", "renamed");
        time.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Empty(fired);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([("b", "renamed")], fired);
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Single(fired);
    }

    [Fact]
    public void AtMost64WatchersPerWorld()
    {
        var watches = new List<PathWatch>();
        try
        {
            for (var i = 0; i < PathWatch.MaxPerWorld; i++)
            {
                watches.Add(PathWatch.TryStart(_w.World, _w.Folder, null, false, TimeProvider.System, (_, _) => { }, out var error)
                    ?? throw new InvalidOperationException(error));
            }
            Assert.Null(PathWatch.TryStart(_w.World, _w.Folder, null, false, TimeProvider.System, (_, _) => { }, out var limit));
            Assert.Equal(PathWatch.LimitMessage, limit);

            watches[0].Dispose();
            watches.Add(PathWatch.TryStart(_w.World, _w.Folder, null, false, TimeProvider.System, (_, _) => { }, out _)!);
            Assert.Equal(PathWatch.MaxPerWorld, PathWatch.CountFor(_w.World));
        }
        finally
        {
            foreach (var watch in watches)
                watch?.Dispose();
        }
        Assert.Equal(0, PathWatch.CountFor(_w.World));
    }

    [Fact]
    public void WatchedFile_RunsChanged_WithPathAndChange()
    {
        var path = _w.WriteFile("live.txt", "v1");
        var file = _w.NewFile(path);
        file.SetProperty("watch", true);
        var runtime = _w.World.GetRuntime<FileRuntime>(file.Id);
        _w.Until(() => runtime.IsWatching);

        File.WriteAllText(path, "version 2");
        _w.Until(() => _w.Events.Raised.Count > 0);
        var (target, slot, data) = _w.Events.Raised[0];
        Assert.Equal((file.Id, "Changed"), (target, slot));
        var map = Assert.IsType<MapValue>(data);
        Assert.Equal(path, map.Entries["path"].AsString());
        Assert.Contains(map.Entries["change"].AsString(), new[] { "changed", "created" });
        _w.Until(() => file.GetProperty("size").AsInt() == 9); // the status was refreshed first

        file.SetProperty("watch", false);
        _w.Until(() => !runtime.IsWatching);
        Assert.Equal(0, PathWatch.CountFor(_w.World));
    }

    [Fact]
    public void WatchedFolder_ListsAgain_AndRunsChanged()
    {
        _w.WriteFile("one.csv", "a");
        var folder = (FolderObject)_w.World.Create("files.folder", "Drop");
        folder.SetProperty("path", _w.Folder);
        folder.SetProperty("pattern", "*.csv");
        _w.Run(folder.RunAsync());
        folder.SetProperty("watch", true);
        var runtime = _w.World.GetRuntime<FolderRuntime>(folder.Id);
        _w.Until(() => runtime.IsWatching);

        _w.WriteFile("two.csv", "b");
        _w.Until(() => _w.Events.Raised.Any(e => e.Slot == "Changed") && folder.GetProperty("itemCount").AsInt() == 2);
        Assert.Equal(2, folder.Result!.RowCount);

        _w.World.Delete(folder.Id); // deleting the object disposes its runtime and watcher
        _w.Until(() => PathWatch.CountFor(_w.World) == 0);
    }

    [Fact]
    public void UntrustedWorld_DoesNotWatch_UntilTrusted()
    {
        var path = _w.WriteFile("later.txt", "x");
        _w.Trusted = false;
        var file = _w.NewFile(path);
        file.SetProperty("watch", true);
        var runtime = _w.World.GetRuntime<FileRuntime>(file.Id);
        _w.Dispatcher.RunUntil(() => false, TimeSpan.FromMilliseconds(300));
        Assert.False(runtime.IsWatching);

        _w.Trusted = true;
        _w.Services.RaiseTrustChanged();
        _w.Until(() => runtime.IsWatching);
    }
}
