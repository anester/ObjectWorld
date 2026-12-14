namespace ObjectWorld.Extensions.Git;

/// <summary>
/// Spec 24 §2: fetch, and pull by fast-forward only. Nothing is merged, rebased or thrown away. A
/// repository's hooks can run, so only a trusted world may do it.
/// </summary>
public sealed partial class RepositoriesObject
{
    private static readonly TimeSpan NetworkLimit = TimeSpan.FromMinutes(2);

    /// <summary>Fetches one repository, given by its <c>name</c> or <c>path</c> in the table.</summary>
    public Task FetchAsync(string repository, CancellationToken cancellationToken = default) =>
        ChangeAsync("Fetch", Path(repository), FetchOneAsync, cancellationToken);

    /// <summary>
    /// Fetches and fast-forwards one repository. Refused with uncommitted changes, when the branches
    /// have diverged, or without an upstream.
    /// </summary>
    public Task PullAsync(string repository, CancellationToken cancellationToken = default) =>
        ChangeAsync("Pull", Path(repository), PullOneAsync, cancellationToken);

    /// <summary>Fetches every repository; returns one line for each that failed.</summary>
    public Task<IReadOnlyList<string>> FetchAllAsync(CancellationToken cancellationToken = default) =>
        AllAsync("Fetch", FetchOneAsync, cancellationToken);

    /// <summary>Pulls every repository that can be; returns one line for each that couldn't.</summary>
    public Task<IReadOnlyList<string>> PullAllAsync(CancellationToken cancellationToken = default) =>
        AllAsync("Pull", PullOneAsync, cancellationToken);

    private RepositoriesRuntime Runtime => World.GetRuntime<RepositoriesRuntime>(Id);

    private IReadOnlyList<string> All()
    {
        if (!Runtime.IsTrusted)
            throw new InvalidOperationException("The world isn't trusted, so it doesn't run git.");
        return RepositoriesRuntime.Find(Folder.Trim());
    }

    // Only what the table lists can be changed.
    private string Path(string repository)
    {
        var folder = System.IO.Path.GetFullPath(Folder.Trim());
        return All().FirstOrDefault(p => string.Equals(p, repository, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(RepositoriesRuntime.Name(folder, p), repository, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"There is no repository {repository} under the folder.");
    }

    private static async Task RunAsync(string path, CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await GitCommand.TryRunAsync(path, NetworkLimit, cancellationToken, arguments).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException(GitCommand.Problem(result));
    }

    private static Task FetchOneAsync(string path, CancellationToken cancellationToken) => RunAsync(path, cancellationToken, "fetch");

    private static async Task PullOneAsync(string path, CancellationToken cancellationToken)
    {
        async Task<RepositoryStatus> CleanAsync()
        {
            var status = await RepositoryStatus.ReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (status.Changes.Count > 0)
                throw new InvalidOperationException("Not pulled: there are uncommitted changes.");
            return status.Upstream.Length > 0 ? status : throw new InvalidOperationException("Not pulled: the branch follows nothing.");
        }

        await CleanAsync().ConfigureAwait(false);
        await FetchOneAsync(path, cancellationToken).ConfigureAwait(false);
        var fetched = await CleanAsync().ConfigureAwait(false);
        if (fetched.Ahead > 0 && fetched.Behind > 0)
            throw new InvalidOperationException("Not pulled: the branches have diverged.");
        await RunAsync(path, cancellationToken, "merge", "--ff-only", "@{upstream}").ConfigureAwait(false);
    }

    private async Task ChangeAsync(string what, string path, Func<string, CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        try
        {
            await change(path, cancellationToken).ConfigureAwait(false);
            World.Activity.Record(what, path, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            World.Activity.Record(what, path, false, ex.Message);
            throw;
        }
        finally
        {
            Runtime.Refresh();
        }
    }

    private async Task<IReadOnlyList<string>> AllAsync(string what, Func<string, CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        var folder = System.IO.Path.GetFullPath(Folder.Trim());
        var failed = new List<string>();
        foreach (var path in All())
        {
            try
            {
                await ChangeAsync(what, path, change, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                failed.Add($"{RepositoriesRuntime.Name(folder, path)}: {ex.Message}");
            }
        }
        return failed;
    }
}
