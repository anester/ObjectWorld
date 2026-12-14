namespace ObjectWorld.Extensions.GitHub;

/// <summary>Spec 25 §2: every change goes through <see cref="ChangeAsync"/>.</summary>
public sealed partial class GitHubObject
{
    /// <summary>
    /// The only way to change anything on GitHub: refused while read-only, confirmed by the user, and
    /// recorded whether it works or not.
    /// </summary>
    /// <returns>False if the user said no.</returns>
    private async Task<bool> ChangeAsync(string what, string repository, long run, string action, CancellationToken cancellationToken)
    {
        var name = GitHubJson.RepositoryName(repository);
        if (ReadOnly)
            throw new InvalidOperationException($"GitHub is read-only; turn its readOnly off to {what.ToLowerInvariant()} a run.");
        var api = Api;
        var target = $"run {run} of {name}";
        if (!await World.Alerts.ConfirmAsync($"{what} {target}?", "Change GitHub", cancellationToken).ConfigureAwait(false))
            return false;
        // Read-only, the token or trust may have changed while the question was open.
        if (ReadOnly || !ReferenceEquals(api, Api))
            throw new InvalidOperationException("The GitHub object changed while waiting; nothing was changed.");
        try
        {
            await api.PostAsync($"/repos/{name}/actions/runs/{run}/{action}", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            World.Activity.Record($"{what} {target}", "GitHub", false, ex.Message);
            throw;
        }
        World.Activity.Record($"{what} {target}", "GitHub", true);
        return true;
    }

    /// <summary>Runs all of a run's jobs again.</summary>
    public Task<bool> RerunAsync(string repository, long run, CancellationToken cancellationToken = default) =>
        ChangeAsync("Re-run", repository, run, "rerun", cancellationToken);

    /// <summary>Runs the failed jobs of a run again.</summary>
    public Task<bool> RerunFailedAsync(string repository, long run, CancellationToken cancellationToken = default) =>
        ChangeAsync("Re-run the failed jobs of", repository, run, "rerun-failed-jobs", cancellationToken);

    /// <summary>Cancels a run that hasn't ended.</summary>
    public Task<bool> CancelAsync(string repository, long run, CancellationToken cancellationToken = default) =>
        ChangeAsync("Cancel", repository, run, "cancel", cancellationToken);
}
