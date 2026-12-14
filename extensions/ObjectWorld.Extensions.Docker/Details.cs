using System.Globalization;
using System.Text;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Docker;

/// <summary>One container's settings, ports, mounts, CPU and memory, kept in runtime-only properties.</summary>
public sealed class ContainerDetailsRuntime : EngineWatcherRuntime
{
    public static readonly string[] Settings = ["container"];
    public const int MaxText = 100_000;

    public ContainerDetailsRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    protected override async Task<TimeSpan> RunAsync(IDockerApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        var container = settings.GetProperty("container").AsString().Trim();
        var (details, cpu, memory) = ("", 0.0, 0.0);
        if (container.Length > 0)
        {
            var path = $"/containers/{Uri.EscapeDataString(container)}";
            bool running;
            using (var found = await api.GetAsync($"{path}/json", cancellationToken).ConfigureAwait(false))
            {
                running = DockerJson.Flag(found.RootElement, "State", "Running");
                details = Describe(found.RootElement);
            }
            if (running)
            {
                using var stats = await api.GetAsync($"{path}/stats?stream=false", cancellationToken).ConfigureAwait(false);
                (cpu, memory) = (Cpu(stats.RootElement), Memory(stats.RootElement));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        var values = new Dictionary<string, WorldValue>
        {
            ["details"] = WorldValue.Of(details.Length <= MaxText ? details : details[..MaxText]),
            ["cpu"] = WorldValue.Of(cpu),
            ["memory"] = WorldValue.Of(memory),
        };
        if (Context.World.TryGetSnapshot(Context.Id) is { } now && values.Any(v => !now.GetProperty(v.Key).Equals(v.Value)))
            await Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, values)).ConfigureAwait(false);
        return TimeSpan.FromSeconds(5);
    }

    /// <summary>What <c>docker inspect</c> says that is worth reading; environment values are left out.</summary>
    public static string Describe(JsonElement c)
    {
        var text = new StringBuilder();
        void Line(string label, string value)
        {
            if (value.Length > 0)
                text.Append(label).Append(": ").Append(value).Append('\n');
        }
        void List(string label, IEnumerable<string> entries)
        {
            var all = entries.ToList();
            if (all.Count == 0)
                return;
            text.Append(label).Append(":\n");
            foreach (var entry in all)
                text.Append("  ").Append(entry).Append('\n');
        }
        string Words(params string[] path) => string.Join(' ', DockerJson.Items(c, path).Select(v => v.ToString()));

        Line("Name", DockerJson.Text(c, "Name").TrimStart('/'));
        Line("Image", DockerJson.Text(c, "Config", "Image"));
        var status = DockerJson.Text(c, "State", "Status");
        Line("State", status is "exited" or "dead" ? $"{status} ({DockerJson.Number(c, "State", "ExitCode")})" : status);
        Line("Health", DockerJson.Text(c, "State", "Health", "Status"));
        Line("Restarts", DockerJson.Number(c, "RestartCount").ToString(CultureInfo.InvariantCulture));
        Line("Restart policy", DockerJson.Text(c, "HostConfig", "RestartPolicy", "Name"));
        Line("Started", DockerJson.Text(c, "State", "StartedAt"));
        Line("Entrypoint", Words("Config", "Entrypoint"));
        Line("Command", Words("Config", "Cmd"));
        Line("Working directory", DockerJson.Text(c, "Config", "WorkingDir"));
        Line("User", DockerJson.Text(c, "Config", "User"));

        List("Ports", DockerJson.Entries(c, "NetworkSettings", "Ports").Select(p =>
        {
            var published = p.Value.ValueKind == JsonValueKind.Array
                ? string.Join(", ", p.Value.EnumerateArray().Select(b => $"{DockerJson.Text(b, "HostIp")}:{DockerJson.Text(b, "HostPort")}").Distinct())
                : "";
            return published.Length > 0 ? $"{published} -> {p.Name}" : p.Name;
        }));
        List("Mounts", DockerJson.Items(c, "Mounts").Select(m =>
            $"{(DockerJson.Text(m, "Name") is { Length: > 0 } volume ? volume : DockerJson.Text(m, "Source"))} -> {DockerJson.Text(m, "Destination")}" +
            $" ({DockerJson.Text(m, "Type")}{(DockerJson.Flag(m, "RW") ? "" : ", read-only")})"));
        List("Networks", DockerJson.Entries(c, "NetworkSettings", "Networks").Select(n => n.Name));
        // Passwords and keys live here, so only the names are shown.
        List("Environment (values hidden)", DockerJson.Items(c, "Config", "Env").Select(v => v.ToString().Split('=', 2)[0]).Order(StringComparer.Ordinal));
        List("Labels", DockerJson.Entries(c, "Config", "Labels").Select(l => $"{l.Name} = {l.Value}"));
        return text.ToString();
    }

    /// <summary>Percent of one processor, as <c>docker stats</c> counts it.</summary>
    public static double Cpu(JsonElement stats)
    {
        long Delta(params string[] path) => DockerJson.Number(stats, ["cpu_stats", .. path]) - DockerJson.Number(stats, ["precpu_stats", .. path]);
        double used = Delta("cpu_usage", "total_usage");
        double all = Delta("system_cpu_usage");
        var processors = Math.Max(1, DockerJson.Number(stats, "cpu_stats", "online_cpus"));
        return used > 0 && all > 0 ? Math.Round(used / all * processors * 100, 1) : 0;
    }

    /// <summary>Megabytes in use, without the file cache.</summary>
    public static double Memory(JsonElement stats)
    {
        var used = DockerJson.Number(stats, "memory_stats", "usage") - DockerJson.Number(stats, "memory_stats", "stats", "inactive_file");
        return Math.Round(Math.Max(0, used) / (1024.0 * 1024.0), 1);
    }
}

/// <summary>One container's details.</summary>
public sealed class ContainerDetailsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The container's name or id; empty for none.</summary>
    public string Container
    {
        get => GetString("container");
        set => Set("container", WorldValue.Of(value));
    }

    /// <summary>Settings, ports and mounts as text; environment values are hidden.</summary>
    public string Details => GetString("details");

    /// <summary>Percent of one processor; 0 while not running.</summary>
    public double Cpu => World.GetSnapshot(Id).GetProperty("cpu").AsDouble();

    /// <summary>Megabytes in use; 0 while not running.</summary>
    public double Memory => World.GetSnapshot(Id).GetProperty("memory").AsDouble();
}
