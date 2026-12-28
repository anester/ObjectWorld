using ObjectWorld.Core.Mounts;

namespace ObjectWorld.Core.Tests.Mounts;

/// <summary>Spec 42.6: what code sees of a folder while its author tests it.</summary>
public sealed class TestMountsTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "test-mounts", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public TestMountsTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "Albums", "Old"));
        foreach (var (path, text) in new[] { ("one.mp3", "1"), ("two.mp3", "2"), ("cover.png", "p"), ("Albums/three.mp3", "3"), ("Albums/Old/four.mp3", "4") })
            File.WriteAllText(Path.Combine(_folder, path), text);
        for (var i = 0; i < 20; i++)
            File.WriteAllText(Path.Combine(_folder, "Albums", $"more {i}.mp3"), $"m{i}");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private IMountSource Source(TestMountKind kind, bool folder = true, string types = "mp3") =>
        TestMounts.Create(kind, folder ? new FolderMountSource(_folder, types) : null, types);

    private static async Task<List<MountEntry>> All(IAsyncEnumerable<IReadOnlyList<MountEntry>> pages)
    {
        var all = new List<MountEntry>();
        await foreach (var page in pages)
            all.AddRange(page);
        return all;
    }

    private static string? Read(IMountSource source, string path)
    {
        if (!source.TryOpenRead(path, out var stream))
            return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Missing_is_not_there_and_empty_has_nothing(bool folder)
    {
        using var missing = Source(TestMountKind.Missing, folder);
        Assert.False(missing.IsAvailable || await missing.CheckAsync(Ct));
        await Assert.ThrowsAsync<MountException>(() => All(missing.ListAsync("", Ct)));
        await Assert.ThrowsAsync<MountException>(() => All(missing.SearchAsync("", Ct)));
        using var empty = Source(TestMountKind.Empty, folder);
        Assert.True(empty.IsAvailable && await empty.CheckAsync(Ct));
        Assert.Empty(await All(empty.ListAsync("", Ct)));
        Assert.Empty(await All(empty.SearchAsync("", Ct)));
        Assert.Null(await empty.FindAsync("one.mp3", Ct));
    }

    [Fact]
    public async Task Scrambled_has_the_real_contents_under_other_names_in_another_order()
    {
        using var source = Source(TestMountKind.Scrambled);
        Assert.True(await source.CheckAsync(Ct));
        var files = await All(source.SearchAsync("", Ct));
        Assert.Equal(24, files.Count);
        Assert.All(files, f => Assert.EndsWith(".mp3", f.Name));
        Assert.All(files, f => Assert.True(MountPath.TryParse(f.Path, out _)));
        Assert.Contains("4", files.Select(f => Read(source, f.Path)));
        Assert.Equal(24, files.Select(f => Read(source, f.Path)).Distinct().Count());

        // Neither the names nor the folders of the real one are seen, or lead anywhere.
        string[] real = ["one", "two", "three", "four", "more ", "Albums", "Old"];
        Assert.DoesNotContain(files, f => real.Any(r => f.Path.Split('/').Any(n => n.StartsWith(r, StringComparison.Ordinal))));
        Assert.Null(Read(source, "one.mp3"));
        Assert.Null(await source.FindAsync("Albums", Ct));
        await Assert.ThrowsAsync<MountException>(() => All(source.ListAsync("Albums", Ct)));

        // The same names while it lasts, so that a reference works, but not in the same order.
        var album = (await All(source.ListAsync("", Ct))).Single(e => e.IsFolder);
        var first = await All(source.ListAsync(album.Path, Ct));
        Assert.Equal(first[3], await source.FindAsync(first[3].Path, Ct));
        var orders = new HashSet<string> { string.Join('|', first.Select(e => e.Name)) };
        for (var i = 0; i < 5; i++)
        {
            var again = await All(source.ListAsync(album.Path, Ct));
            Assert.Equal(first.OrderBy(e => e.Path), again.OrderBy(e => e.Path));
            orders.Add(string.Join('|', again.Select(e => e.Name)));
        }
        Assert.True(orders.Count > 1);
        Assert.Equal(first[3].Path, Assert.Single(await All(source.SearchAsync(first[3].Name, Ct))).Path);
        Assert.Equal(26, Directory.GetFileSystemEntries(_folder, "*", SearchOption.AllDirectories).Length - 1); // nothing was made or changed
    }

    [Theory]
    [InlineData("", ".txt")]
    [InlineData("*.ogg", ".ogg")]
    public async Task Without_a_folder_there_are_small_made_up_text_files(string types, string extension)
    {
        using var source = Source(TestMountKind.Scrambled, folder: false, types);
        Assert.True(source.IsAvailable);
        var files = await All(source.SearchAsync("", Ct));
        Assert.True(files.Count > 3);
        Assert.All(files, f => Assert.EndsWith(extension, f.Name));
        Assert.All(files, f => Assert.Equal(f.Size, Read(source, f.Path)!.Length));
        Assert.Contains(await All(source.ListAsync("", Ct)), e => e.IsFolder);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Vanishing_lists_files_that_do_not_open(bool folder)
    {
        using var source = Source(TestMountKind.Vanishing, folder);
        Assert.True(await source.CheckAsync(Ct));
        var files = await All(source.SearchAsync("", Ct));
        Assert.True(files.Count > 3);
        Assert.All(files, f => Assert.Null(Read(source, f.Path)));
        Assert.NotNull(await source.FindAsync(files[0].Path, Ct));
    }
}
