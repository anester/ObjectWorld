using System.Diagnostics;
using ObjectWorld.Core.Mounts;

namespace ObjectWorld.Core.Tests.Mounts;

/// <summary>Spec 42.1: nothing outside a mounted folder can be reached, and nothing says where it is. Everything is in a folder under %TEMP%.</summary>
public sealed class FolderMountSourceTests : IDisposable
{
    private readonly string _all = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "mounts", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _root;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public FolderMountSourceTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_all, "Real place")).FullName;
        Write("Real place/Song.mp3", "la");
        Write("Real place/Notes.txt", "note");
        Write("Real place/Albums/First/One.mp3", "one");
        Write("Outside/Secret.txt", "secret");
        Write("Real place 2/Secret.txt", "secret"); // begins with the same text as the mount
    }

    public void Dispose()
    {
        foreach (var junction in Directory.EnumerateDirectories(_all, "*", SearchOption.TopDirectoryOnly).SelectMany(d => Directory.EnumerateDirectories(d)).Where(d => File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)).ToList())
            Directory.Delete(junction); // the link only, never what it leads to
        Directory.Delete(_all, recursive: true);
    }

    private string Write(string path, string text)
    {
        var full = Path.Combine(_all, path.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static async Task<List<MountEntry>> All(IAsyncEnumerable<IReadOnlyList<MountEntry>> pages)
    {
        var all = new List<MountEntry>();
        await foreach (var page in pages)
            all.AddRange(page);
        return all;
    }

    private static string? Text(IMountSource source, string path)
    {
        if (!source.TryOpenRead(path, out var stream))
            return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task ListsSearchesFindsAndOpens()
    {
        using var source = new FolderMountSource(_root);
        Assert.False(source.IsAvailable); // nobody has looked yet
        Assert.True(await source.CheckAsync(Ct));
        Assert.True(source.IsAvailable);
        Assert.Equal(["Albums", "Notes.txt", "Song.mp3"], (await All(source.ListAsync("", Ct))).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Albums/First/One.mp3"], (await All(source.ListAsync("Albums/First", Ct))).Select(e => e.Path));
        Assert.Equal(["Albums/First/One.mp3", "Song.mp3"], (await All(source.SearchAsync("O", Ct))).Select(e => e.Path).Where(p => p.EndsWith("mp3", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal("one", Text(source, "Albums/First/One.mp3"));
        Assert.Equal(4, (await source.FindAsync("Notes.txt", Ct))!.Size);
        Assert.Null(await source.FindAsync("Nothing.txt", Ct));
    }

    [Fact]
    public async Task OtherFileTypes_AreNeitherListedNorOpened()
    {
        using var source = new FolderMountSource(_root, "*.mp3; ogg");
        Assert.Equal(["Albums", "Song.mp3"], (await All(source.ListAsync("", Ct))).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Null(Text(source, "Notes.txt"));
        Assert.Null(await source.FindAsync("Notes.txt", Ct));
        Assert.Equal("la", Text(source, "Song.mp3"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../Outside/Secret.txt")]
    [InlineData("Albums/../../Outside/Secret.txt")]
    [InlineData("Albums/../Notes.txt")]
    [InlineData(@"..\Outside\Secret.txt")]
    [InlineData(@"Albums\First\One.mp3")]
    [InlineData("/Notes.txt")]
    [InlineData("//localhost/c$/Windows/win.ini")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("C:")]
    [InlineData("./Notes.txt")]
    [InlineData("Albums//First")]
    [InlineData("Notes.txt/")]
    [InlineData("Notes.txt:hidden")]
    [InlineData("Notes.txt::$DATA")]
    [InlineData("Notes.txt.")]
    [InlineData("Notes.txt ")]
    [InlineData(".. /Outside")]
    [InlineData("NUL")]
    [InlineData("con.txt")]
    [InlineData("COM1 .txt")]
    [InlineData("Albums/lpt²")]
    [InlineData("Notes.txt\0.mp3")]
    [InlineData("?")]
    public async Task APathThatIsNotPlainlyInside_LeadsNowhere(string path)
    {
        using var source = new FolderMountSource(_root);
        Assert.False(source.TryOpenRead(path, out _));
        Assert.Null(await source.FindAsync(path, Ct));
        await Assert.ThrowsAsync<MountException>(() => All(source.ListAsync(path, Ct)));
    }

    [Fact]
    public async Task AFullPath_LeadsNowhere_AlsoWhenItIsInside()
    {
        using var source = new FolderMountSource(_root);
        foreach (var path in new[] { Path.Combine(_root, "Notes.txt"), Path.Combine(_all, "Outside", "Secret.txt"), Path.Combine(_all, "Real place 2", "Secret.txt") })
        {
            Assert.False(source.TryOpenRead(path, out _));
            Assert.False(source.TryOpenRead(path.Replace('\\', '/'), out _));
            Assert.Null(await source.FindAsync(path, Ct));
        }
    }

    [Fact]
    public async Task Junctions_HiddenAndSystemFiles_AreNotThere()
    {
        Junction(Path.Combine(_root, "Way out"), Path.Combine(_all, "Outside"));
        File.SetAttributes(Write("Real place/Hidden.txt", "h"), FileAttributes.Hidden);
        File.SetAttributes(Write("Real place/System.txt", "s"), FileAttributes.System);
        using var source = new FolderMountSource(_root);
        Assert.Equal(["Albums", "Notes.txt", "Song.mp3"], (await All(source.ListAsync("", Ct))).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Empty(await All(source.SearchAsync("Secret", Ct)));
        foreach (var path in new[] { "Way out/Secret.txt", "Hidden.txt", "System.txt" })
        {
            Assert.Null(Text(source, path));
            Assert.Null(await source.FindAsync(path, Ct));
        }
        await Assert.ThrowsAsync<MountException>(() => All(source.ListAsync("Way out", Ct)));
        File.SetAttributes(Path.Combine(_root, "Hidden.txt"), FileAttributes.Normal);
        File.SetAttributes(Path.Combine(_root, "System.txt"), FileAttributes.Normal);
    }

    [Fact]
    public async Task AMountThatIsReachedOverALink_Works()
    {
        var link = Path.Combine(_all, "Outside", "Link to the mount");
        Junction(link, _root);
        using var source = new FolderMountSource(link);
        Assert.Equal("one", Text(source, "Albums/First/One.mp3"));
        Assert.Single(await All(source.ListAsync("Albums", Ct)));
    }

    [Fact]
    public void AnOpenFile_CanStillBeWrittenRenamedAndDeleted_AndSaysNothingOfItsPlace()
    {
        using var source = new FolderMountSource(_root);
        Assert.True(source.TryOpenRead("Notes.txt", out var stream));
        using (stream)
        {
            Assert.IsNotType<FileStream>(stream);
            Assert.DoesNotContain(stream.GetType().GetProperties(), p => p.Name is "Name" or "SafeFileHandle");
            Assert.False(stream.CanWrite);
            var file = Path.Combine(_root, "Notes.txt");
            File.AppendAllText(file, "!");
            File.Move(file, file + "2");
            File.Delete(file + "2");
        }
        Assert.Null(Text(source, "Notes.txt"));
    }

    [Fact]
    public async Task AFolderThatGoes_AndComesBack_IsSaidSo_WithoutItsPlace()
    {
        using var source = new FolderMountSource(_root);
        await source.CheckAsync(Ct);
        source.Dispose(); // lets go of the folder, so that it can be renamed
        using var again = new FolderMountSource(_root);
        Directory.Move(_root, _root + " away");
        Assert.False(await again.CheckAsync(Ct));
        var error = await Assert.ThrowsAsync<MountException>(() => All(again.ListAsync("", Ct)));
        Assert.DoesNotContain("Real place", error.ToString());
        Assert.Null(error.InnerException);
        Assert.False(again.TryOpenRead("Notes.txt", out _));
        Directory.Move(_root + " away", _root);
        Assert.True(await again.CheckAsync(Ct));
        Assert.Equal("note", Text(again, "Notes.txt"));
    }

    [Fact]
    public async Task Changes_AreTold()
    {
        using var source = new FolderMountSource(_root);
        await source.CheckAsync(Ct);
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Changed += () => told.TrySetResult();
        Write("Real place/New.txt", "new");
        await told.Task.WaitAsync(TimeSpan.FromMinutes(2), Ct);
    }

    [Fact]
    public async Task ALargeFolder_ComesInPages_AndCanBeCancelled()
    {
        var many = Directory.CreateDirectory(Path.Combine(_root, "Many")).FullName;
        const int count = 50_000;
        Parallel.For(0, count, i => File.Create(Path.Combine(many, $"{i}.txt")).Dispose());
        using var source = new FolderMountSource(_root);
        var (pages, entries) = (0, 0);
        await foreach (var page in source.ListAsync("Many", Ct))
        {
            pages++;
            entries += page.Count;
        }
        Assert.Equal((count / FolderMountSource.PageSize, count), (pages, entries));

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in source.ListAsync("Many", cancel.Token))
                await cancel.CancelAsync();
        });
    }

    // What can't be mounted

    [Fact]
    public void ObjectWorldsOwnFolders_WhatIsInThem_AndWhatContainsThem_AreRefused()
    {
        var own = Directory.CreateDirectory(Path.Combine(_root, "Library")).FullName;
        var inside = Directory.CreateDirectory(Path.Combine(own, "Worlds")).FullName;
        Assert.NotNull(MountRules.Refuse(own, [own]));
        Assert.NotNull(MountRules.Refuse(own.ToUpperInvariant() + "\\", [own]));
        Assert.NotNull(MountRules.Refuse(inside, [own]));
        Assert.NotNull(MountRules.Refuse(_root, [own]));
        Assert.NotNull(MountRules.Refuse(_all, [own]));
        Assert.NotNull(MountRules.Refuse(Path.GetPathRoot(_all)!, [own]));
        Assert.Null(MountRules.Refuse(Path.Combine(_root, "Albums"), [own]));
        Assert.Null(MountRules.Refuse(Path.Combine(_all, "Outside"), [own]));

        // Over a link, in both directions.
        var link = Path.Combine(_all, "Outside", "Link");
        Junction(link, own);
        Assert.NotNull(MountRules.Refuse(link, [own]));
        Assert.NotNull(MountRules.Refuse(Path.Combine(link, "Worlds"), [own]));
        Assert.NotNull(MountRules.Refuse(_root, [link]));
        // Not made yet.
        Assert.NotNull(MountRules.Refuse(_root, [Path.Combine(_root, "Later", "Data")]));
        Assert.NotNull(MountRules.Refuse("Relative", [own]));
        Assert.NotNull(MountRules.Refuse(Path.Combine(_all, "Nowhere"), [own]));
    }

    [Fact]
    public void AWholeDrive_OrAProfile_IsWarnedAbout()
    {
        Assert.NotNull(MountRules.Warn(Path.GetPathRoot(_all)!, ""));
        Assert.NotNull(MountRules.Warn(_root, _root));
        Assert.NotNull(MountRules.Warn(_all, _root));
        Assert.Null(MountRules.Warn(Path.Combine(_root, "Albums"), _root));
    }
}
