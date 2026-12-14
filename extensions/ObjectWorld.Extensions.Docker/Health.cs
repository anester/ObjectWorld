using System.Globalization;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Docker;

/// <summary>What the health rules need to know about one container.</summary>
public sealed record ContainerHealth(string Name, string State, long ExitCode, bool OutOfMemory, long Restarts, DateTimeOffset? Started, string Health)
{
    /// <summary>Reads what <c>docker inspect</c> says.</summary>
    public static ContainerHealth From(JsonElement c) => new(
        DockerJson.Text(c, "Name").TrimStart('/'),
        DockerJson.Text(c, "State", "Status"),
        DockerJson.Number(c, "State", "ExitCode"),
        DockerJson.Flag(c, "State", "OOMKilled"),
        DockerJson.Number(c, "RestartCount"),
        DateTimeOffset.TryParse(DockerJson.Text(c, "State", "StartedAt"), CultureInfo.InvariantCulture, out var started) ? started : null,
        DockerJson.Text(c, "State", "Health", "Status"));
}

/// <summary>Something wrong now. There is one per <paramref name="Key"/>; some pop up.</summary>
public sealed record Finding(string Key, bool PopUp, string Title, string Detail);

public static class HealthRules
{
    /// <summary>This many automatic restarts is "keeps restarting"…</summary>
    public const int ManyRestarts = 3;

    /// <summary>…while the last start is this recent.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(10);

    public static IReadOnlyList<Finding> Evaluate(IEnumerable<ContainerHealth> containers, DateTimeOffset now)
    {
        var found = new List<Finding>();
        foreach (var c in containers)
        {
            if (c.State == "restarting" && c.Restarts >= ManyRestarts || c.State == "running" && c.Restarts >= ManyRestarts && now - c.Started < Recent)
                found.Add(new($"restarting:{c.Name}", true, $"{c.Name} keeps restarting", $"{c.Restarts} restarts, last exit code {c.ExitCode}"));
            else if (c.State is "exited" or "dead" && Failed(c))
                found.Add(new($"exited:{c.Name}", true, $"{c.Name} exited with an error",
                    c.OutOfMemory ? $"Out of memory (exit code {c.ExitCode})" : $"Exit code {c.ExitCode}"));
            else if (c.State == "running" && c.Health == "unhealthy")
                found.Add(new($"unhealthy:{c.Name}", false, $"{c.Name} is unhealthy", "Its health check is failing."));
        }
        return found;
    }

    // 143 and 137 are how a container told to stop usually ends; 137 is also what running out of memory gives.
    private static bool Failed(ContainerHealth c) => c.OutOfMemory || c.ExitCode is not (0 or 137 or 143);
}

/// <summary>Looks at the containers every few seconds, raises and clears alerts, and keeps the colour.</summary>
public sealed class DockerHealthRuntime : EngineWatcherRuntime
{
    public static readonly string[] Settings = ["labels", "ignored"];
    public const int MaxContainers = 200;
    private const string KeyPrefix = "docker:";

    private readonly HashSet<string> _raised = [];

    public DockerHealthRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    protected override async Task<TimeSpan> RunAsync(IDockerApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string Text(string key) => settings.GetProperty(key).AsString().Trim();
        var ignored = Text("ignored").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);

        List<ContainerInfo> listed;
        using (var list = await api.GetAsync(DockerTables.ListPath(DockerTables.Containers, Text("labels")), cancellationToken).ConfigureAwait(false))
            listed = [.. list.RootElement.EnumerateArray().Select(DockerTables.Container).Where(c => !ignored.Contains(c.Name)).Take(MaxContainers)];

        // The list doesn't say how often a container restarted or how it ended.
        var containers = new List<ContainerHealth>();
        foreach (var listedContainer in listed)
        {
            try
            {
                using var found = await api.GetAsync($"/containers/{Uri.EscapeDataString(listedContainer.Id)}/json", cancellationToken).ConfigureAwait(false);
                containers.Add(ContainerHealth.From(found.RootElement));
            }
            catch (HttpRequestException ex) when (ex.Message.StartsWith("404", StringComparison.Ordinal))
            {
                // Removed since the list.
            }
        }
        var findings = HealthRules.Evaluate(containers, Context.Services.Time.GetUtcNow());
        cancellationToken.ThrowIfCancellationRequested();

        var now = findings.Select(f => KeyPrefix + f.Key).ToHashSet();
        foreach (var finding in findings)
            Context.World.Alerts.Raise(finding.PopUp ? AlertSeverity.Critical : AlertSeverity.Warning, finding.Title, finding.Detail, KeyPrefix + finding.Key);
        lock (_raised)
        {
            foreach (var key in _raised.Where(k => !now.Contains(k)))
                Context.World.Alerts.Clear(key);
            _raised.Clear();
            _raised.UnionWith(now);
        }

        var color = findings.Any(f => f.PopUp) ? "red" : findings.Count > 0 ? "orange" : "green";
        var reasons = findings.Count == 0 ? "All well" : string.Join('\n', findings.Select(f => f.Title));
        if (Context.World.TryGetSnapshot(Context.Id) is { } current && (current.GetProperty("color").AsString() != color || current.GetProperty("reasons").AsString() != reasons))
        {
            await Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["color"] = WorldValue.Of(color),
                ["reasons"] = WorldValue.Of(reasons),
            })).ConfigureAwait(false);
        }
        return TimeSpan.FromSeconds(15);
    }

    protected override void OnSettingsChanged() => ClearRaised();

    private void ClearRaised()
    {
        lock (_raised)
        {
            foreach (var key in _raised)
                Context.World.Alerts.Clear(key);
            _raised.Clear();
        }
    }

    public override ValueTask DisposeAsync()
    {
        ClearRaised();
        return base.DisposeAsync();
    }
}

/// <summary>Green, orange or red, with the reasons.</summary>
public sealed class DockerHealthObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>green, orange or red; gray before the first look.</summary>
    public string Color => GetString("color");

    /// <summary>One line per problem.</summary>
    public string Reasons => GetString("reasons");
}
