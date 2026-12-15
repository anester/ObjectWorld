using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>One run of a workflow. <c>Result</c> is its status until it ends, then how it ended.</summary>
public sealed record RunInfo(
    long Id, string Repository, string Workflow, string Branch, string Status, string Conclusion,
    string Title, string Event, DateTimeOffset? Started, long Seconds)
{
    public bool Completed => Status == "completed";

    public string Result => Completed ? Conclusion : Status;

    public static RunInfo From(string repository, JsonElement run, DateTimeOffset now)
    {
        var status = GitHubJson.Text(run, "status");
        var started = GitHubJson.Time(run, "run_started_at") ?? GitHubJson.Time(run, "created_at");
        var ended = status == "completed" ? GitHubJson.Time(run, "updated_at") ?? now : now;
        var seconds = started is { } from && ended > from ? (long)(ended - from).TotalSeconds : 0;
        return new(GitHubJson.Number(run, "id"), repository, GitHubJson.Text(run, "name"), GitHubJson.Text(run, "head_branch"), status,
            GitHubJson.Text(run, "conclusion"), GitHubJson.Text(run, "display_title"), GitHubJson.Text(run, "event"), started, seconds);
    }
}

/// <summary>A live table of the latest workflow runs of the listed repositories.</summary>
public sealed class RunsRuntime(ObjectRuntimeContext context) : GitHubPollingRuntime(context)
{
    public const int MaxRepositories = 20;

    private static readonly DataColumn[] Columns =
    [
        new("repository", ValueKind.String), new("workflow", ValueKind.String), new("branch", ValueKind.String), new("result", ValueKind.String),
        new("title", ValueKind.String), new("event", ValueKind.String), new("seconds", ValueKind.Int), new("started", ValueKind.DateTime), new("id", ValueKind.String),
    ];

    /// <summary>Repositories as written: separated by commas or new lines.</summary>
    public static IReadOnlyList<string> Repositories(string setting) =>
    [
        .. setting.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(GitHubJson.RepositoryName).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRepositories),
    ];

    // Alert key to whether it is raised, for the runs of one set of settings.
    private readonly HashSet<string> _raised = [];
    private string _watching = "";

    /// <summary>
    /// The latest ended run of each workflow on each watched branch says how it stands: a failure pops
    /// up and stays until a later one succeeds. Cancelled and skipped runs say nothing.
    /// </summary>
    private void Alert(IEnumerable<RunInfo> runs, IReadOnlySet<string> watched, string settings)
    {
        lock (_raised)
        {
            if (settings != _watching)
            {
                ClearRaised();
                _watching = settings;
            }
            var latest = runs
                .Where(r => r.Completed && watched.Contains(r.Branch) && r.Conclusion is "success" or "failure" or "timed_out" or "startup_failure")
                .GroupBy(r => (r.Repository, r.Workflow, r.Branch))
                .Select(g => g.MaxBy(r => r.Started)!);
            foreach (var run in latest)
            {
                var key = $"github:{Context.Id}:{run.Repository}:{run.Workflow}:{run.Branch}";
                if (run.Conclusion == "success")
                {
                    if (_raised.Remove(key))
                        Context.World.Alerts.Clear(key);
                    continue;
                }
                Context.World.Alerts.Raise(AlertSeverity.Critical, $"{run.Workflow} failed on {run.Branch}", $"{run.Repository}: {run.Title}", key, popup: true);
                _raised.Add(key);
            }
        }
    }

    private void ClearRaised()
    {
        lock (_raised)
        {
            foreach (var key in _raised)
                Context.World.Alerts.Clear(key);
            _raised.Clear();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);
        if (!Context.World.IsClosed)
            ClearRaised();
    }

    protected override async Task<int> PollAsync(GitHubApi api, ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var repositories = Repositories(settings.GetProperty("repositories").AsString());
        var branch = settings.GetProperty("branch").AsString().Trim();
        var path = $"/actions/runs?per_page={settings.GetProperty("perRepository").AsInt()}" + (branch.Length > 0 ? $"&branch={Uri.EscapeDataString(branch)}" : "");
        var runs = new List<RunInfo>();
        foreach (var repository in repositories)
        {
            using var json = await api.GetAsync($"/repos/{repository}{path}", cancellationToken).ConfigureAwait(false);
            runs.AddRange(GitHubJson.Items(json.RootElement, "workflow_runs").Select(r => RunInfo.From(repository, r, Now)));
        }

        var watched = settings.GetProperty("watchedBranches").AsString();
        cancellationToken.ThrowIfCancellationRequested();
        Alert(runs, watched.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal),
            string.Join('|', string.Join(',', repositories), branch, watched));

        var builder = new DataResultBuilder(Columns);
        foreach (var run in runs.OrderByDescending(r => r.Started))
        {
            if (!builder.AddRow(
            [
                WorldValue.Of(run.Repository), WorldValue.Of(run.Workflow), WorldValue.Of(run.Branch), WorldValue.Of(run.Result), WorldValue.Of(run.Title),
                WorldValue.Of(run.Event), WorldValue.Of(run.Seconds), run.Started is { } started ? WorldValue.Of(started) : WorldValue.Null, WorldValue.Of(run.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ]))
                break;
        }
        stream.Publish(builder.Build(Now));
        return repositories.Count;
    }
}

/// <summary>A live table of workflow runs.</summary>
public sealed class RunsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary><c>owner/name</c>, several separated by commas or new lines.</summary>
    public string Repositories
    {
        get => GetString("repositories");
        set => Set("repositories", WorldValue.Of(value));
    }

    /// <summary>Only this branch's runs; empty for all.</summary>
    public string Branch
    {
        get => GetString("branch");
        set => Set("branch", WorldValue.Of(value));
    }

    /// <summary>What is left of the rate limit, and whether polling slowed down.</summary>
    public string RateLimit => GetString("rateLimit");

    /// <summary>The rows now, or null before the first answer.</summary>
    public DataResult? Result => World.GetRuntime<RunsRuntime>(Id).Current;
}
