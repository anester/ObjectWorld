namespace ObjectWorld.Extensions.Git.Tests;

/// <summary>Spec 24.1: the table of repositories under a folder.</summary>
public sealed class RepositoriesTests : IAsyncDisposable
{
    private readonly TestRepositories _files = new();
    private readonly GitWorld _git = new();

    public async ValueTask DisposeAsync()
    {
        await _git.DisposeAsync();
        _files.Dispose();
    }

    [Fact]
    public void Status_IsParsed_RenamesAndSpacesIncluded()
    {
        var status = RepositoryStatus.Parse(string.Join('\0',
            "# branch.oid 1111", "# branch.head main", "# branch.upstream origin/main", "# branch.ab +2 -3",
            "1 .M N... 100644 100644 100644 aaa bbb my file.txt",
            "2 R. N... 100644 100644 100644 aaa bbb R100 new.txt", "old.txt",
            "? notes.txt", ""));

        Assert.Equal(("main", "origin/main", 2, 3), (status.Branch, status.Upstream, status.Ahead, status.Behind));
        Assert.Equal([new(" M", "my file.txt"), new("R ", "new.txt"), new("??", "notes.txt")], status.Changes);
    }

    [Fact]
    public void TheTable_ListsWhatIsUncommittedAheadAndBehind()
    {
        var work = Path.Combine(_files.Root, "work");
        Directory.CreateDirectory(work);
        var (shop, other) = _files.CreateWithRemote(work);
        TestRepositories.Commit(other, "new.txt", "x", "Theirs");
        TestRepositories.Git(other, "push");
        TestRepositories.Git(shop, "fetch");
        TestRepositories.Commit(shop, "mine.txt", "x", "Mine");
        var mail = _files.Create("mail", Path.Combine(work, "group"));
        File.WriteAllText(Path.Combine(mail, "draft.txt"), "x");
        File.WriteAllText(Path.Combine(mail, "readme.txt"), "changed");

        var id = _git.Add(GitExtension.RepositoriesType, "Repositories", ("folder", work));
        var table = new RepositoriesObject(_git.World, id);
        _git.World.GetRuntime<RepositoriesRuntime>(id).Connect();

        Assert.True(_git.RunUntil(() => table.Result is { RowCount: 2 }));
        string Cell(int row, string column) => table.Result!.GetValue(row, table.Result.Columns.ToList().FindIndex(c => c.Name == column)).ToString()!;
        Assert.Equal(["group/mail", "main", "2", "0", "0", ""], [Cell(0, "name"), Cell(0, "branch"), Cell(0, "uncommitted"), Cell(0, "ahead"), Cell(0, "behind"), Cell(0, "upstream")]);
        Assert.Equal(["shop", "main", "0", "1", "1", "origin/main"], [Cell(1, "name"), Cell(1, "branch"), Cell(1, "uncommitted"), Cell(1, "ahead"), Cell(1, "behind"), Cell(1, "upstream")]);
    }

    [Fact]
    public void Finding_StopsAtARepository_AndNeedsAFullPath()
    {
        var outer = _files.Create("outer");
        _files.Create("inner", outer);

        Assert.Equal([outer], RepositoriesRuntime.Find(_files.Root));
        Assert.Throws<InvalidOperationException>(() => RepositoriesRuntime.Find("relative"));
        Assert.Throws<InvalidOperationException>(() => RepositoriesRuntime.Find(Path.Combine(_files.Root, "nowhere")));
    }

    [Fact]
    public void AnUntrustedWorld_RunsNothing()
    {
        _files.Create("shop");
        _git.Trusted = false;
        var id = _git.Add(GitExtension.RepositoriesType, "Repositories", ("folder", _files.Root));
        var runtime = _git.World.GetRuntime<RepositoriesRuntime>(id);

        runtime.Connect();

        Assert.Equal(ObjectWorld.Extensibility.Data.LiveState.Off, runtime.State);
    }
}
