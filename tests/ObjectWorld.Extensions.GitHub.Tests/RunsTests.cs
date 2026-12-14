using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>Spec 25.2: runs across repositories, jobs and steps, and the pace of polling.</summary>
public sealed class RunsTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly GitHubWorld _github = new();

    public ValueTask DisposeAsync() => _github.DisposeAsync();

    private static string[] Column(DataResult result, string name)
    {
        var column = result.Columns.ToList().FindIndex(c => c.Name == name);
        return [.. Enumerable.Range(0, result.RowCount).Select(r => result.GetValue(r, column).ToString()!)];
    }

    [Fact]
    public void Runs_OfAllRepositories_NewestFirst()
    {
        _github.Fake.Add("/repos/example/shop/actions/runs?per_page=20", """
            { "workflow_runs": [ { "id": 1, "name": "Build", "head_branch": "main", "status": "completed", "conclusion": "failure",
                "display_title": "Fix the till", "event": "push", "run_started_at": "2026-01-01T10:00:00Z", "updated_at": "2026-01-01T10:01:30Z" } ] }
            """);
        _github.Fake.Add("/repos/example/mail/actions/runs?per_page=20", """
            { "workflow_runs": [ { "id": 2, "name": "Test", "head_branch": "dev", "status": "in_progress", "conclusion": null, "run_started_at": "2026-01-01T11:00:00Z" } ] }
            """);
        _github.GitHub();
        var id = _github.Add(GitHubExtension.RunsType, "Runs", ("repositories", "example/shop, example/mail"));
        var runs = new RunsObject(_github.World, id);

        _github.World.GetRuntime<RunsRuntime>(id).Connect();

        Assert.True(_github.RunUntil(() => runs.Result is { RowCount: 2 }));
        Assert.Equal(["example/mail", "example/shop"], Column(runs.Result!, "repository"));
        Assert.Equal(["in_progress", "failure"], Column(runs.Result!, "result"));
        Assert.Equal("90", Column(runs.Result!, "seconds")[1]);
    }

    [Fact]
    public void Jobs_AreListedWithTheirSteps()
    {
        _github.Fake.Add("/repos/example/shop/actions/runs/7/jobs?per_page=100", """
            { "jobs": [ { "id": 70, "name": "build", "status": "completed", "conclusion": "failure", "started_at": "2026-01-01T10:00:00Z", "completed_at": "2026-01-01T10:00:20Z",
                "steps": [ { "number": 1, "name": "Checkout", "status": "completed", "conclusion": "success" }, { "number": 2, "name": "Test", "status": "completed", "conclusion": "failure" } ] } ] }
            """);
        _github.GitHub();
        var id = _github.Add(GitHubExtension.JobsType, "Jobs", ("repository", "example/shop"), ("run", "7"));
        var jobs = new JobsObject(_github.World, id);

        _github.World.GetRuntime<JobsRuntime>(id).Connect();

        Assert.True(_github.RunUntil(() => jobs.Result is { RowCount: 3 }));
        Assert.Equal(["", "Checkout", "Test"], Column(jobs.Result!, "step"));
        Assert.Equal(["failure", "success", "failure"], Column(jobs.Result!, "result"));
        Assert.Equal(["20", "0", "0"], Column(jobs.Result!, "seconds"));
    }

    [Theory]
    [InlineData("example")]
    [InlineData("example/shop/actions")]
    [InlineData("example/..")]
    [InlineData("example/shop?x=1")]
    public void SomethingElseThanARepository_IsRefused(string text) =>
        Assert.Throws<InvalidOperationException>(() => RunsRuntime.Repositories(text));

    [Fact]
    public void Polling_SlowsDownAsTheLimitGetsLow()
    {
        var minute = TimeSpan.FromMinutes(1);
        TimeSpan Pace(long remaining, int requests = 2) =>
            GitHubPollingRuntime.Pace(new(remaining, 5000, Now.AddMinutes(30)), Now, minute, requests);

        Assert.Equal(minute, Pace(5000));
        Assert.Equal(TimeSpan.FromMinutes(6), Pace(10));
        Assert.Equal(TimeSpan.FromSeconds(1801), Pace(1));
        Assert.Equal(TimeSpan.FromSeconds(3601), GitHubPollingRuntime.Pace(new(0, 60, Now.AddYears(70)), Now, minute, 2));
        Assert.Equal(minute, GitHubPollingRuntime.Pace(null, Now, minute, 2));
        Assert.Equal(minute, GitHubPollingRuntime.Pace(new(0, 60, Now.AddSeconds(-1)), Now, minute, 2));
    }
}
