using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>A live table of one run's jobs, each followed by its steps.</summary>
public sealed class JobsRuntime(ObjectRuntimeContext context) : GitHubPollingRuntime(context)
{
    private static readonly DataColumn[] Columns =
    [
        new("job", ValueKind.String), new("number", ValueKind.Int), new("step", ValueKind.String), new("result", ValueKind.String),
        new("seconds", ValueKind.Int), new("jobId", ValueKind.String),
    ];

    protected override async Task<int> PollAsync(GitHubApi api, ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var repository = settings.GetProperty("repository").AsString().Trim();
        var run = settings.GetProperty("run").AsString().Trim();
        var builder = new DataResultBuilder(Columns);
        if (repository.Length == 0 || run.Length == 0)
        {
            stream.Publish(builder.Build(Now));
            return 0;
        }

        using var json = await api.GetAsync(
            $"/repos/{GitHubJson.RepositoryName(repository)}/actions/runs/{GitHubJson.Id(run, "run")}/jobs?per_page=100", cancellationToken).ConfigureAwait(false);
        foreach (var job in GitHubJson.Items(json.RootElement, "jobs"))
        {
            var name = WorldValue.Of(GitHubJson.Text(job, "name"));
            // Text, so a grid doesn't write an id with thousands separators.
            var id = WorldValue.Of(GitHubJson.Number(job, "id").ToString(System.Globalization.CultureInfo.InvariantCulture));
            WorldValue[] Row(long number, string step, System.Text.Json.JsonElement of)
            {
                var status = GitHubJson.Text(of, "status");
                var from = GitHubJson.Time(of, "started_at");
                var to = GitHubJson.Time(of, "completed_at") ?? (status == "in_progress" ? Now : null);
                return
                [
                    name, WorldValue.Of(number), WorldValue.Of(step), WorldValue.Of(status == "completed" ? GitHubJson.Text(of, "conclusion") : status),
                    WorldValue.Of(from is { } a && to is { } b && b > a ? (long)(b - a).TotalSeconds : 0L), id,
                ];
            }
            builder.AddRow(Row(0, "", job));
            foreach (var step in GitHubJson.Items(job, "steps"))
                builder.AddRow(Row(GitHubJson.Number(step, "number"), GitHubJson.Text(step, "name"), step));
        }
        stream.Publish(builder.Build(Now));
        return 1;
    }
}

/// <summary>A live table of one run's jobs and steps.</summary>
public sealed class JobsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Repository
    {
        get => GetString("repository");
        set => Set("repository", WorldValue.Of(value));
    }

    /// <summary>The run's number (its <c>id</c>); empty for none.</summary>
    public string Run
    {
        get => GetString("run");
        set => Set("run", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first answer.</summary>
    public DataResult? Result => World.GetRuntime<JobsRuntime>(Id).Current;
}
