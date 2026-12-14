using System.Text;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Docker;

/// <summary>One container as the engine lists it.</summary>
public sealed record ContainerInfo(
    string Id, string Name, string Image, string State, string Status, string Health,
    string Project, string Service, string Ports, DateTimeOffset? Created);

/// <summary>Containers, images and volumes as table rows.</summary>
public static class DockerTables
{
    public const string Containers = "containers";
    public const string Images = "images";
    public const string Volumes = "volumes";

    private const string ProjectLabel = "com.docker.compose.project";
    private const string ServiceLabel = "com.docker.compose.service";

    private static DataColumn Text(string name) => new(name, ValueKind.String);
    private static DataColumn Number(string name) => new(name, ValueKind.Int);
    private static DataColumn Time(string name) => new(name, ValueKind.DateTime);

    private static WorldValue V(string text) => WorldValue.Of(text);
    private static WorldValue V(DateTimeOffset? time) => time is { } t ? WorldValue.Of(t) : WorldValue.Null;

    public static string Kind(string setting) => setting.Trim().ToLowerInvariant() switch
    {
        Images => Images,
        Volumes => Volumes,
        Containers or "" => Containers,
        var other => throw new InvalidOperationException($"kind is containers, images or volumes, not {other}."),
    };

    /// <summary>The engine's <c>filters</c> for labels such as <c>app=shop, tier</c>; empty for none.</summary>
    public static string LabelFilter(string labels, string? type = null)
    {
        var filters = new Dictionary<string, string[]>();
        if (type is not null)
            filters["type"] = [type];
        var wanted = labels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (wanted.Length > 0)
            filters["label"] = wanted;
        return filters.Count == 0 ? "" : "filters=" + Uri.EscapeDataString(JsonSerializer.Serialize(filters));
    }

    public static string ListPath(string kind, string labels)
    {
        var path = kind switch
        {
            Images => "/images/json",
            Volumes => "/volumes",
            _ => "/containers/json?all=true",
        };
        var filter = LabelFilter(labels);
        return filter.Length == 0 ? path : path + (path.Contains('?') ? "&" : "?") + filter;
    }

    public static ContainerInfo Container(JsonElement c)
    {
        var id = DockerJson.Text(c, "Id");
        var name = DockerJson.Items(c, "Names").Select(n => n.GetString()?.TrimStart('/')).FirstOrDefault() ?? Short(id);
        var status = DockerJson.Text(c, "Status");
        var health = status.EndsWith("(healthy)", StringComparison.Ordinal) ? "healthy"
            : status.EndsWith("(unhealthy)", StringComparison.Ordinal) ? "unhealthy"
            : status.EndsWith("(health: starting)", StringComparison.Ordinal) ? "starting"
            : "";
        var ports = DockerJson.Items(c, "Ports")
            .Select(p => DockerJson.Number(p, "PublicPort") is var published and > 0
                ? $"{published}->{DockerJson.Number(p, "PrivatePort")}/{DockerJson.Text(p, "Type")}"
                : $"{DockerJson.Number(p, "PrivatePort")}/{DockerJson.Text(p, "Type")}")
            .Distinct().Order(StringComparer.Ordinal);
        return new(id, name, DockerJson.Text(c, "Image"), DockerJson.Text(c, "State"), status, health,
            DockerJson.Text(c, "Labels", ProjectLabel), DockerJson.Text(c, "Labels", ServiceLabel), string.Join(", ", ports),
            Unix(DockerJson.Number(c, "Created")));
    }

    public static DataResult Build(string kind, JsonElement list, DateTimeOffset at)
    {
        DataColumn[] columns;
        IEnumerable<WorldValue[]> rows;
        switch (kind)
        {
            case Images:
                columns = [Text("name"), Text("id"), Number("size"), Time("created")];
                rows = list.EnumerateArray().Select(i =>
                {
                    var id = Short(DockerJson.Text(i, "Id"));
                    var tag = DockerJson.Items(i, "RepoTags").Select(t => t.GetString()).FirstOrDefault(t => t is { Length: > 0 }) ?? "<none>";
                    return new[] { V(tag), V(id), WorldValue.Of(DockerJson.Number(i, "Size")), V(Unix(DockerJson.Number(i, "Created"))) };
                });
                break;
            case Volumes:
                columns = [Text("name"), Text("driver"), Text("project"), Time("created")];
                rows = DockerJson.Items(list, "Volumes").Select(v => new[]
                {
                    V(DockerJson.Text(v, "Name")), V(DockerJson.Text(v, "Driver")), V(DockerJson.Text(v, "Labels", ProjectLabel)),
                    V(DateTimeOffset.TryParse(DockerJson.Text(v, "CreatedAt"), System.Globalization.CultureInfo.InvariantCulture, out var created) ? created : null),
                });
                break;
            default:
                columns = [Text("name"), Text("image"), Text("state"), Text("status"), Text("health"), Text("project"), Text("service"), Text("ports"), Time("created"), Text("id")];
                rows = list.EnumerateArray().Select(Container).Select(c => new[]
                {
                    V(c.Name), V(c.Image), V(c.State), V(c.Status), V(c.Health), V(c.Project), V(c.Service), V(c.Ports), V(c.Created), V(Short(c.Id)),
                });
                break;
        }

        var builder = new DataResultBuilder(columns);
        // A steady order: Compose projects together for containers, then by name.
        var project = kind == Containers ? 5 : 0;
        foreach (var row in rows.OrderBy(r => r[project].ToString(), StringComparer.Ordinal).ThenBy(r => r[0].ToString(), StringComparer.Ordinal))
        {
            if (!builder.AddRow(row))
                break;
        }
        return builder.Build(at);
    }

    private static string Short(string id)
    {
        var hex = id.StartsWith("sha256:", StringComparison.Ordinal) ? id[7..] : id;
        return hex.Length > 12 ? hex[..12] : hex;
    }

    private static DateTimeOffset? Unix(long seconds) => seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
}

/// <summary>A live table: lists, then lists again whenever the engine reports an event.</summary>
public sealed class ContainersRuntime(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
{
    /// <summary>"Up 3 minutes" ages without an event, so the list is read now and then too.</summary>
    private static readonly TimeSpan Refresh = TimeSpan.FromSeconds(30);

    private EngineRuntime? _engine;

    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        var settings = Context.World.GetSnapshot(Context.Id);
        var kind = DockerTables.Kind(settings.GetProperty("kind").AsString());
        var labels = settings.GetProperty("labels").AsString();
        var api = Engine().Api;

        // Subscribed before the first list, so nothing is missed between them.
        var filter = DockerTables.LabelFilter(labels, kind.TrimEnd('s'));
        await using var events = await api.OpenAsync($"/events?{filter}", cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(events, Encoding.UTF8);

        async Task ListAsync()
        {
            using var list = await api.GetAsync(DockerTables.ListPath(kind, labels), cancellationToken).ConfigureAwait(false);
            stream.Publish(DockerTables.Build(kind, list.RootElement, Context.Services.Time.GetUtcNow()));
        }

        await ListAsync().ConfigureAwait(false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var next = reader.ReadLineAsync(stop.Token).AsTask();
            while (true)
            {
                var first = await Task.WhenAny(next, Task.Delay(Refresh, Context.Services.Time, stop.Token)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (first == next)
                {
                    if (await next.ConfigureAwait(false) is not { } line)
                        return;
                    next = reader.ReadLineAsync(stop.Token).AsTask();
                    if (!Matters(line))
                        continue;
                }
                await ListAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
        }
    }

    // Health checks report an exec every few seconds, which changes nothing in the list.
    private static bool Matters(string line)
    {
        if (line.Length == 0)
            return false;
        using var change = JsonDocument.Parse(line);
        return !DockerJson.Text(change.RootElement, "Action").StartsWith("exec_", StringComparison.Ordinal);
    }

    private EngineRuntime Engine()
    {
        var engine = EngineRuntime.Of(Context.World);
        if (!ReferenceEquals(engine, _engine))
        {
            if (_engine is not null)
                _engine.Reset -= OnReset;
            (_engine = engine).Reset += OnReset;
        }
        return engine;
    }

    private void OnReset()
    {
        if (State != LiveState.Off)
            Connect();
    }

    public override ValueTask DisposeAsync()
    {
        if (_engine is not null)
            _engine.Reset -= OnReset;
        return base.DisposeAsync();
    }
}

/// <summary>A live table of containers, images or volumes.</summary>
public sealed class ContainersObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>containers, images or volumes.</summary>
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    /// <summary>A label filter such as <c>app=shop</c>; several are separated by commas.</summary>
    public string Labels
    {
        get => GetString("labels");
        set => Set("labels", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first list.</summary>
    public DataResult? Result => World.GetRuntime<ContainersRuntime>(Id).Current;
}
