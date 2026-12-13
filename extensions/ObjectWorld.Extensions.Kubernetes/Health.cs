using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>A health rule (Spec 18 §5): the property that holds its mode, and its default.</summary>
public sealed record HealthRule(string Property, string Label, string Default);

/// <summary>Something wrong now. There is one per <paramref name="Key"/>.</summary>
public sealed record Finding(HealthRule Rule, string Key, string Title, string Detail);

/// <summary>What the cluster looks like now; the lists a switched-off rule needs are left empty.</summary>
public sealed record ClusterState(
    IReadOnlyList<PodInfo> Pods, IReadOnlyList<DeploymentInfo> Deployments, IReadOnlyList<NodeInfo> Nodes,
    IReadOnlyList<EventInfo> Events, IReadOnlyList<ArgoApplication> Applications);

public sealed record ArgoApplication(string Namespace, string Name, string Sync, string Health);

public static class HealthRules
{
    public const string PopUp = "popup";
    public const string List = "list";
    public const string Off = "off";

    public static readonly HealthRule CrashLoop = new("crashLooping", "Pod crash-looping", PopUp);
    public static readonly HealthRule ImagePull = new("imagePull", "Image pull failed", PopUp);
    public static readonly HealthRule NoReplicas = new("noReadyReplicas", "Deployment with no ready replicas", PopUp);
    public static readonly HealthRule NodeNotReady = new("nodeNotReady", "Node not ready", PopUp);
    public static readonly HealthRule Restarted = new("podRestarted", "Pod restarted", List);
    public static readonly HealthRule Pending = new("podPending", "Pod pending too long", List);
    public static readonly HealthRule PartlyReady = new("partlyReady", "Deployment partly ready", List);
    public static readonly HealthRule Warning = new("warningEvents", "Warning event", List);
    public static readonly HealthRule Argo = new("argoCd", "Argo CD application out of sync or degraded", List);

    public static readonly IReadOnlyList<HealthRule> All = [CrashLoop, ImagePull, NoReplicas, NodeNotReady, Restarted, Pending, PartlyReady, Warning, Argo];

    /// <summary>How long a restart or a warning event stays listed after it last happened.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(10);

    /// <param name="restarts">Pod to its restart count and when that last went up; updated here.</param>
    public static IReadOnlyList<Finding> Evaluate(ClusterState state, TimeSpan pendingLimit, IReadOnlySet<string> ignored,
        IDictionary<string, (long Count, DateTimeOffset? Rose)> restarts, DateTimeOffset now)
    {
        var found = new List<Finding>();
        void Add(HealthRule rule, string @object, string title, string detail) => found.Add(new(rule, $"{rule.Property}:{@object}", title, detail));

        foreach (var pod in state.Pods.Where(p => !ignored.Contains(p.Namespace)))
        {
            var id = $"{pod.Namespace}/{pod.Name}";
            var seen = restarts.TryGetValue(id, out var before);
            var rose = seen && pod.Restarts > before.Count ? now : before.Rose;
            restarts[id] = (pod.Restarts, rose);

            // Between restarts such a pod shows Error or OOMKilled; it is still looping, and its alert must not come and go.
            if (pod.Reason == "CrashLoopBackOff" || (!pod.Ready && pod.Restarts >= 3 && pod.Reason is "Error" or "OOMKilled"))
                Add(CrashLoop, id, $"{pod.Name} is crash-looping", $"{id}: {pod.Restarts} restarts");
            else if (pod.Reason is "ImagePullBackOff" or "ErrImagePull" or "InvalidImageName")
                Add(ImagePull, id, $"{pod.Name} can't pull its image", $"{id}: {pod.Reason}");
            else if (pod.Status == "Pending" && pod.Created is { } created && now - created > pendingLimit)
                Add(Pending, id, $"{pod.Name} is still pending", $"{id}: {(pod.Reason.Length > 0 ? pod.Reason : "not scheduled or not started")}");
            if (rose is { } at && now - at < Recent)
                Add(Restarted, id, $"{pod.Name} restarted", $"{id}: {pod.Restarts} restarts");
        }
        foreach (var d in state.Deployments.Where(d => !ignored.Contains(d.Namespace) && !d.Ready))
        {
            var id = $"{d.Namespace}/{d.Name}";
            if (d.ReadyReplicas == 0)
                Add(NoReplicas, id, $"{d.Name} has no ready replicas", $"{id}: 0 of {d.Replicas}");
            else
                Add(PartlyReady, id, $"{d.Name} is partly ready", $"{id}: {d.ReadyReplicas} of {d.Replicas}");
        }
        foreach (var node in state.Nodes.Where(n => !n.Ready))
            Add(NodeNotReady, node.Name, $"Node {node.Name} is not ready", "");
        foreach (var e in state.Events.Where(e => e.Type == "Warning" && !ignored.Contains(e.Namespace) && now - (e.LastSeen ?? now) < Recent))
            Add(Warning, $"{e.Namespace}/{e.Object}/{e.Reason}", $"{e.Reason}: {e.Object}", e.Message);
        foreach (var app in state.Applications)
        {
            if ((app.Sync.Length > 0 && app.Sync != "Synced") || app.Health is "Degraded" or "Missing")
                Add(Argo, $"{app.Namespace}/{app.Name}", $"Argo CD: {app.Name}", $"sync {app.Sync}, health {app.Health}");
        }
        return [.. found.DistinctBy(f => f.Key)];
    }

    public static ArgoApplication Application(JsonElement a) => new(KubeJson.Text(a, "metadata", "namespace"), KubeJson.Text(a, "metadata", "name"),
        KubeJson.Text(a, "status", "sync", "status"), KubeJson.Text(a, "status", "health", "status"));
}

/// <summary>Looks at the cluster every few seconds, raises and clears alerts, and keeps the colour.</summary>
public sealed class HealthRuntime : ClusterWatcherRuntime
{
    public static readonly string[] Settings = ["namespace", "ignoredNamespaces", "pendingMinutes", .. HealthRules.All.Select(r => r.Property)];
    private const string KeyPrefix = "k8s:";

    private readonly Dictionary<string, (long, DateTimeOffset?)> _restarts = [];
    private readonly HashSet<string> _raised = [];

    public HealthRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    protected override async Task<TimeSpan> RunAsync(IKubeApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string Text(string key) => settings.GetProperty(key).AsString().Trim();
        var space = Text("namespace");
        var modes = HealthRules.All.ToDictionary(r => r, r => Text(r.Property).ToLowerInvariant());
        bool On(params HealthRule[] rules) => rules.Any(r => modes[r] != HealthRules.Off);

        async Task<IReadOnlyList<T>> Items<T>(bool wanted, string kind, Func<JsonElement, T> read)
        {
            if (!wanted)
                return [];
            using var json = await api.GetAsync(KubePaths.List(kind, space), cancellationToken).ConfigureAwait(false);
            return [.. KubeJson.Array(json.RootElement, "items").Select(read)];
        }

        IReadOnlyList<ArgoApplication> applications = [];
        try
        {
            applications = await Items(On(HealthRules.Argo), "applications", HealthRules.Application).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // Most clusters have no Argo CD.
        }
        var state = new ClusterState(
            await Items(On(HealthRules.CrashLoop, HealthRules.ImagePull, HealthRules.Pending, HealthRules.Restarted), "pods", KubeJson.Pod).ConfigureAwait(false),
            await Items(On(HealthRules.NoReplicas, HealthRules.PartlyReady), "deployments", KubeJson.Deployment).ConfigureAwait(false),
            await Items(On(HealthRules.NodeNotReady), "nodes", KubeJson.Node).ConfigureAwait(false),
            await Items(On(HealthRules.Warning), "events", KubeJson.Event).ConfigureAwait(false),
            applications);

        var ignored = Text("ignoredNamespaces").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var minutes = Math.Max(0, settings.GetProperty("pendingMinutes").AsInt());
        var findings = HealthRules.Evaluate(state, TimeSpan.FromMinutes(minutes), ignored, _restarts, Context.Services.Time.GetUtcNow())
            .Where(f => modes[f.Rule] != HealthRules.Off).ToList();
        cancellationToken.ThrowIfCancellationRequested();

        var now = findings.Select(f => KeyPrefix + f.Key).ToHashSet();
        foreach (var finding in findings)
        {
            var popUp = modes[finding.Rule] == HealthRules.PopUp;
            Context.World.Alerts.Raise(popUp ? AlertSeverity.Critical : AlertSeverity.Warning, finding.Title, finding.Detail, KeyPrefix + finding.Key, popUp);
        }
        lock (_raised)
        {
            foreach (var key in _raised.Where(k => !now.Contains(k)))
                Context.World.Alerts.Clear(key);
            _raised.Clear();
            _raised.UnionWith(now);
        }

        var color = findings.Any(f => modes[f.Rule] == HealthRules.PopUp) ? "red" : findings.Count > 0 ? "orange" : "green";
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
public sealed class HealthObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>green, orange or red; gray before the first look.</summary>
    public string Color => GetString("color");

    /// <summary>One line per problem.</summary>
    public string Reasons => GetString("reasons");
}
