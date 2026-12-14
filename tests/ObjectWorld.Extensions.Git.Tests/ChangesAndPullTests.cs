namespace ObjectWorld.Extensions.Git.Tests;

/// <summary>Spec 24.2 and 24.3: history, changes and diffs; fetch and fast-forward pull.</summary>
public sealed class ChangesAndPullTests : IAsyncDisposable
{
    private readonly TestRepositories _files = new();
    private readonly GitWorld _git = new();
    private readonly string _work;

    public ChangesAndPullTests() => _work = Directory.CreateDirectory(Path.Combine(_files.Root, "work")).FullName;

    public async ValueTask DisposeAsync()
    {
        await _git.DisposeAsync();
        _files.Dispose();
    }

    private RepositoriesObject Repositories() => new(_git.World, _git.Add(GitExtension.RepositoriesType, "Repositories", ("folder", _work)));

    private static void Publish(string other, string file)
    {
        TestRepositories.Commit(other, file, "theirs", "Theirs");
        TestRepositories.Git(other, "push");
    }

    [Fact]
    public void History_ListsCommits_NewestFirst()
    {
        var shop = _files.Create("shop", _work);
        TestRepositories.Commit(shop, "till.txt", "1", "Add the till");
        var id = _git.Add(GitExtension.HistoryType, "History", ("repository", shop));
        var history = new HistoryObject(_git.World, id);

        _git.World.GetRuntime<HistoryRuntime>(id).Connect();

        Assert.True(_git.RunUntil(() => history.Result is { RowCount: 2 }));
        Assert.Equal("Add the till", history.Result!.GetValue(0, 3).AsString());
        Assert.Equal("Test", history.Result.GetValue(0, 2).AsString());
    }

    [Fact]
    public async Task Changes_AreListed_WithTheirDiffs()
    {
        var shop = _files.Create("shop", _work);
        File.WriteAllText(Path.Combine(shop, "readme.txt"), "goodbye\n");
        File.WriteAllText(Path.Combine(shop, "new file.txt"), "one\ntwo\n");
        // The world is changed only before the first await, while still on the test's own thread.
        var id = _git.Add(GitExtension.ChangesType, "Changes", ("repository", shop));
        var changes = new ChangesObject(_git.World, id);
        _git.World.GetRuntime<ChangesRuntime>(id).Connect();
        Assert.True(_git.RunUntil(() => changes.Result is { RowCount: 2 }));
        changes.File = "readme.txt";
        Assert.True(_git.RunUntil(() => changes.Diff.Contains("+goodbye", StringComparison.Ordinal)));


        Assert.Contains("-hello\n+goodbye", await ChangesRuntime.DiffAsync(shop, "readme.txt", CancellationToken.None));
        Assert.Equal("(new file)\n+one\n+two", await ChangesRuntime.DiffAsync(shop, "new file.txt", CancellationToken.None));
        // Only what git lists: nothing else can be read this way.
        Assert.Equal("", await ChangesRuntime.DiffAsync(shop, "../../secret.txt", CancellationToken.None));
    }

    [Fact]
    public async Task Pull_FastForwards_AndIsRecorded()
    {
        var (shop, other) = _files.CreateWithRemote(_work);
        Publish(other, "new.txt");
        var repositories = Repositories();

        await repositories.PullAsync("shop");

        Assert.True(File.Exists(Path.Combine(shop, "new.txt")));
        var entry = Assert.Single(_git.World.Activity.Entries);
        Assert.Equal("Pull", entry.What);
    }

    [Fact]
    public async Task Pull_IsRefused_WithUncommittedChanges_OrWhenDiverged()
    {
        var (shop, other) = _files.CreateWithRemote(_work);
        Publish(other, "new.txt");
        var repositories = Repositories();

        File.WriteAllText(Path.Combine(shop, "draft.txt"), "x");
        var dirty = await Assert.ThrowsAsync<InvalidOperationException>(() => repositories.PullAsync("shop"));
        Assert.Contains("uncommitted", dirty.Message);
        File.Delete(Path.Combine(shop, "draft.txt"));

        TestRepositories.Commit(shop, "mine.txt", "x", "Mine");
        var failed = Assert.Single(await repositories.PullAllAsync());
        Assert.Equal("shop: Not pulled: the branches have diverged.", failed);
        Assert.False(File.Exists(Path.Combine(shop, "new.txt")));
        Assert.Empty(await repositories.FetchAllAsync());
    }

    [Fact]
    public async Task OnlyListedRepositories_OfATrustedWorld_AreChanged()
    {
        _files.Create("outside");
        _files.Create("shop", _work);
        var repositories = Repositories();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repositories.FetchAsync("../outside"));
        _git.Trusted = false;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => repositories.FetchAsync("shop"));
        Assert.Contains("trusted", error.Message);
        Assert.Empty(_git.World.Activity.Entries);
    }
}
