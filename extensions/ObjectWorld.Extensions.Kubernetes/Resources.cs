using System.Diagnostics;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>
/// One kind of resource as table rows. Only what is listed here is kept from the API's answer, so a
/// secret's values never reach the world: just its key names.
/// </summary>
public static class ResourceTables
{
    private sealed record Table(DataColumn[] Columns, Func<JsonElement, WorldValue[]> Row);

    private static DataColumn Text(string name) => new(name, ValueKind.String);
    private static DataColumn Number(string name) => new(name, ValueKind.Int);
    private static DataColumn Flag(string name) => new(name, ValueKind.Bool);
    private static DataColumn Time(string name) => new(name, ValueKind.DateTime);

    private static WorldValue V(string text) => WorldValue.Of(text);
    private static WorldValue V(long number) => WorldValue.Of(number);
    private static WorldValue V(bool flag) => WorldValue.Of(flag);
    private static WorldValue V(DateTimeOffset? time) => time is { } t ? WorldValue.Of(t) : WorldValue.Null;

    private static readonly Table Pods = new(
        [Text("name"), Text("namespace"), Text("status"), Flag("ready"), Number("restarts"), Text("node"), Time("created")],
        e => KubeJson.Pod(e) is var p ? [V(p.Name), V(p.Namespace), V(p.Reason.Length > 0 ? p.Reason : p.Status), V(p.Ready), V(p.Restarts), V(p.Node), V(p.Created)] : []);

    private static readonly Table Deployments = new(
        [Text("name"), Text("namespace"), Flag("ready"), Number("replicas"), Number("readyReplicas"), Number("updated"), Time("created")],
        e => KubeJson.Deployment(e) is var d ? [V(d.Name), V(d.Namespace), V(d.Ready), V(d.Replicas), V(d.ReadyReplicas), V(d.UpdatedReplicas), V(d.Created)] : []);

    private static readonly Table Services = new(
        [Text("name"), Text("namespace"), Text("type"), Text("clusterIp"), Text("ports"), Time("created")],
        e => KubeJson.Service(e) is var s ? [V(s.Name), V(s.Namespace), V(s.Type), V(s.ClusterIp), V(s.Ports), V(s.Created)] : []);

    private static readonly Table Events = new(
        [Time("lastSeen"), Text("namespace"), Text("type"), Text("reason"), Text("object"), Text("message"), Number("count")],
        e => KubeJson.Event(e) is var v ? [V(v.LastSeen), V(v.Namespace), V(v.Type), V(v.Reason), V(v.Object), V(v.Message), V(v.Count)] : []);

    private static readonly Table Nodes = new(
        [Text("name"), Flag("ready"), Text("version"), Time("created")],
        e => KubeJson.Node(e) is var n ? [V(n.Name), V(n.Ready), V(n.Version), V(n.Created)] : []);

    private static readonly Table Keyed = new(
        [Text("name"), Text("namespace"), Text("keys"), Time("created")],
        e => [V(KubeJson.Text(e, "metadata", "name")), V(KubeJson.Text(e, "metadata", "namespace")),
            V(KubeJson.At(e, "data") is { ValueKind: JsonValueKind.Object } data ? string.Join(", ", data.EnumerateObject().Select(p => p.Name)) : ""),
            V(KubeJson.Time(e, "metadata", "creationTimestamp"))]);

    private static readonly Table Other = new(
        [Text("name"), Text("namespace"), Time("created")],
        e => [V(KubeJson.Text(e, "metadata", "name")), V(KubeJson.Text(e, "metadata", "namespace")), V(KubeJson.Time(e, "metadata", "creationTimestamp"))]);

    private static Table For(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "pods" => Pods,
        "deployments" => Deployments,
        "services" => Services,
        "events" => Events,
        "nodes" => Nodes,
        "configmaps" or "secrets" => Keyed,
        _ => Other,
    };

    public static IReadOnlyList<DataColumn> Columns(string kind) => For(kind).Columns;

    public static WorldValue[] Row(string kind, JsonElement item) => For(kind).Row(item);

    /// <summary>The rows in a steady order: by the first column, newest first for events.</summary>
    public static DataResult Build(string kind, IEnumerable<WorldValue[]> rows, DateTimeOffset at)
    {
        var builder = new DataResultBuilder(Columns(kind));
        var ordered = For(kind) == Events
            ? rows.OrderByDescending(r => r[0] is DateTimeValue t ? t.Value : DateTimeOffset.MinValue)
            : rows.OrderBy(r => r[1].ToString(), StringComparer.Ordinal).ThenBy(r => r[0].ToString(), StringComparer.Ordinal);
        foreach (var row in ordered)
        {
            if (!builder.AddRow(row))
                break;
        }
        return builder.Build(at);
    }
}

/// <summary>A live table: lists the resources, then follows the API's watch.</summary>
public sealed class ResourcesRuntime(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
{
    private ClusterRuntime? _cluster;

    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        var world = Context.World;
        var settings = world.GetSnapshot(Context.Id);
        var kind = settings.GetProperty("kind").AsString();
        var path = KubePaths.List(kind, settings.GetProperty("namespace").AsString(), settings.GetProperty("labels").AsString());
        var api = Cluster().Api;

        var rows = new Dictionary<string, WorldValue[]>(StringComparer.Ordinal);
        string version;
        using (var list = await api.GetAsync(path, cancellationToken).ConfigureAwait(false))
        {
            foreach (var item in KubeJson.Array(list.RootElement, "items"))
                rows[Key(item)] = ResourceTables.Row(kind, item);
            version = KubeJson.Text(list.RootElement, "metadata", "resourceVersion");
        }
        stream.Publish(ResourceTables.Build(kind, rows.Values, Context.Services.Time.GetUtcNow()));

        var watch = $"{path}{(path.Contains('?') ? '&' : '?')}watch=true&allowWatchBookmarks=true&resourceVersion=";
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            await foreach (var line in api.LinesAsync(watch + Uri.EscapeDataString(version), cancellationToken).ConfigureAwait(false))
            {
                if (line.Length == 0)
                    continue;
                using var change = JsonDocument.Parse(line);
                var type = KubeJson.Text(change.RootElement, "type");
                // Typically "too old resource version": only a new list helps.
                if (type == "ERROR" || KubeJson.At(change.RootElement, "object") is not { } item)
                    return;
                if (KubeJson.Text(item, "metadata", "resourceVersion") is { Length: > 0 } seen)
                    version = seen;
                if (type == "BOOKMARK")
                    continue;
                if (type == "DELETED")
                    rows.Remove(Key(item));
                else
                    rows[Key(item)] = ResourceTables.Row(kind, item);
                stream.Publish(ResourceTables.Build(kind, rows.Values, Context.Services.Time.GetUtcNow()));
            }
            // Servers end watches now and then; one that ends at once is a problem, so back off.
            if (Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(1))
                return;
        }
    }

    private static string Key(JsonElement item) => KubeJson.Text(item, "metadata", "uid") is { Length: > 0 } uid
        ? uid
        : $"{KubeJson.Text(item, "metadata", "namespace")}/{KubeJson.Text(item, "metadata", "name")}";

    /// <summary>The world's cluster; reconnects when its context changes.</summary>
    private ClusterRuntime Cluster()
    {
        var cluster = ClusterRuntime.Of(Context.World);
        if (!ReferenceEquals(cluster, _cluster))
        {
            if (_cluster is not null)
                _cluster.Reset -= OnClusterReset;
            (_cluster = cluster).Reset += OnClusterReset;
        }
        return cluster;
    }

    private void OnClusterReset()
    {
        if (State != LiveState.Off)
            Connect();
    }

    public override ValueTask DisposeAsync()
    {
        if (_cluster is not null)
            _cluster.Reset -= OnClusterReset;
        return base.DisposeAsync();
    }
}

/// <summary>A live table of one kind of resource.</summary>
public sealed class ResourcesObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>pods, deployments, services, events, nodes, …</summary>
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    /// <summary>Empty for all namespaces.</summary>
    public string Namespace
    {
        get => GetString("namespace");
        set => Set("namespace", WorldValue.Of(value));
    }

    /// <summary>A label filter such as <c>app=shop</c>.</summary>
    public string Labels
    {
        get => GetString("labels");
        set => Set("labels", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first list.</summary>
    public DataResult? Result => World.GetRuntime<ResourcesRuntime>(Id).Current;
}
