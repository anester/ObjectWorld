namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>Spec 25.4 and 25.5: re-run and cancel, and alerts for failures on watched branches.</summary>
public sealed class ChangeAndAlertTests : IAsyncDisposable
{
    private readonly GitHubWorld _github = new();

    public ValueTask DisposeAsync() => _github.DisposeAsync();

    [Fact]
    public async Task ReadOnly_RefusesWithoutAsking()
    {
        _github.World.Alerts.Confirmer = (_, _, _) => throw new InvalidOperationException("Asked.");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _github.GitHub().CancelAsync("example/shop", 7));

        Assert.Contains("read-only", error.Message);
        Assert.Empty(_github.Fake.Requests);
    }

    [Fact]
    public async Task EachChange_IsConfirmed_AndRecorded()
    {
        var questions = new List<string>();
        var answer = true;
        _github.World.Alerts.Confirmer = (_, message, _) =>
        {
            questions.Add(message);
            return Task.FromResult(answer);
        };
        foreach (var action in (string[])["rerun", "rerun-failed-jobs", "cancel"])
            _github.Fake.Add($"/repos/example/shop/actions/runs/7/{action}", "{}", 201);
        var github = _github.GitHub();
        github.ReadOnly = false;

        Assert.True(await github.RerunAsync("example/shop", 7));
        Assert.True(await github.RerunFailedAsync("example/shop", 7));
        Assert.True(await github.CancelAsync("example/shop", 7));
        answer = false;
        Assert.False(await github.CancelAsync("example/shop", 7));

        Assert.Equal(["POST", "POST", "POST"], _github.Fake.Requests.Select(r => r.Method));
        Assert.Equal("Cancel run 7 of example/shop?", questions[^1]);
        Assert.Equal(3, _github.World.Activity.Entries.Count);
    }

    private static string Runs(string conclusion, int hour) => $$"""
        { "workflow_runs": [
          { "id": {{hour}}, "name": "Build", "head_branch": "main", "status": "completed", "conclusion": "{{conclusion}}", "run_started_at": "2026-01-01T{{hour}}:00:00Z" },
          { "id": 1, "name": "Build", "head_branch": "idea", "status": "completed", "conclusion": "failure", "run_started_at": "2026-01-01T09:00:00Z" } ] }
        """;

    [Fact]
    public void AFailureOnAWatchedBranch_Alerts_UntilALaterRunSucceeds()
    {
        const string Path = "/repos/example/shop/actions/runs?per_page=20";
        _github.Fake.Add(Path, Runs("failure", 10));
        _github.GitHub();
        var id = _github.Add(GitHubExtension.RunsType, "Runs", ("repositories", "example/shop"));
        var runtime = _github.World.GetRuntime<RunsRuntime>(id);

        runtime.Connect();
        Assert.True(_github.RunUntil(() => _github.World.Alerts.All.Count == 1));
        Assert.Equal("Build failed on main", _github.World.Alerts.All[0].Title);

        _github.Fake.Add(Path, Runs("success", 11));
        runtime.Connect();
        Assert.True(_github.RunUntil(() => _github.World.Alerts.All.Count == 0));
    }
}
