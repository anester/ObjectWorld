using System.Globalization;
using System.Text.Json;

namespace ObjectWorld.Extensions.Kubernetes;

/// <param name="Ready">Every container is ready, or the pod has finished successfully.</param>
/// <param name="Status">The phase, e.g. Running or Pending.</param>
/// <param name="Reason">Why it isn't well, e.g. CrashLoopBackOff; empty otherwise.</param>
public sealed record PodInfo(string Namespace, string Name, bool Ready, string Status, string Reason, long Restarts, string Node, DateTimeOffset? Created);

public sealed record DeploymentInfo(string Namespace, string Name, long Replicas, long ReadyReplicas, long UpdatedReplicas, DateTimeOffset? Created)
{
    public bool Ready => ReadyReplicas >= Replicas;
}

public sealed record ServiceInfo(string Namespace, string Name, string Type, string ClusterIp, string Ports, DateTimeOffset? Created);

/// <param name="Type">Normal or Warning.</param>
/// <param name="Object">What it is about, e.g. <c>Pod/shop-1</c>.</param>
public sealed record EventInfo(string Namespace, string Name, string Type, string Reason, string Object, string Message, long Count, DateTimeOffset? LastSeen);

public sealed record NodeInfo(string Name, bool Ready, string Version, DateTimeOffset? Created);

/// <summary>Reads the API's JSON. Missing fields read as empty: the server leaves out what isn't set.</summary>
public static class KubeJson
{
    public static JsonElement? At(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return null;
        }
        return element;
    }

    public static string Text(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.String } value ? value.GetString() ?? "" : "";

    public static long Number(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var n) ? n : 0;

    public static DateTimeOffset? Time(JsonElement element, params string[] path) =>
        DateTimeOffset.TryParse(Text(element, path), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    public static IEnumerable<JsonElement> Array(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];

    public static PodInfo Pod(JsonElement pod)
    {
        var statuses = Array(pod, "status", "containerStatuses").ToList();
        var phase = Text(pod, "status", "phase");
        var ready = phase == "Succeeded" || (statuses.Count > 0 && statuses.All(c => At(c, "ready") is { ValueKind: JsonValueKind.True }));
        // A waiting or failed container says more than the pod's phase does.
        var reason = Array(pod, "status", "initContainerStatuses").Concat(statuses)
            .Select(c => Text(c, "state", "waiting", "reason") is { Length: > 0 } waiting ? waiting
                : Text(c, "state", "terminated", "reason") is var ended && ended != "Completed" ? ended : "")
            .FirstOrDefault(r => r.Length > 0) ?? Text(pod, "status", "reason");
        if (reason.Length == 0 && phase == "Pending")
        {
            reason = Array(pod, "status", "conditions").Where(c => Text(c, "status") == "False")
                .Select(c => Text(c, "reason")).FirstOrDefault(r => r.Length > 0) ?? "";
        }
        return new(Text(pod, "metadata", "namespace"), Text(pod, "metadata", "name"), ready,
            At(pod, "metadata", "deletionTimestamp") is null ? phase : "Terminating", reason,
            statuses.Sum(c => Number(c, "restartCount")), Text(pod, "spec", "nodeName"), Time(pod, "metadata", "creationTimestamp"));
    }

    public static DeploymentInfo Deployment(JsonElement d) => new(Text(d, "metadata", "namespace"), Text(d, "metadata", "name"),
        Number(d, "spec", "replicas"), Number(d, "status", "readyReplicas"), Number(d, "status", "updatedReplicas"), Time(d, "metadata", "creationTimestamp"));

    public static ServiceInfo Service(JsonElement s) => new(Text(s, "metadata", "namespace"), Text(s, "metadata", "name"),
        Text(s, "spec", "type"), Text(s, "spec", "clusterIP"),
        string.Join(", ", Array(s, "spec", "ports").Select(p => $"{Number(p, "port")}/{Text(p, "protocol")}")), Time(s, "metadata", "creationTimestamp"));

    public static EventInfo Event(JsonElement e) => new(Text(e, "metadata", "namespace"), Text(e, "metadata", "name"), Text(e, "type"), Text(e, "reason"),
        $"{Text(e, "involvedObject", "kind")}/{Text(e, "involvedObject", "name")}", Text(e, "message"), Number(e, "count"),
        Time(e, "lastTimestamp") ?? Time(e, "eventTime") ?? Time(e, "metadata", "creationTimestamp"));

    public static NodeInfo Node(JsonElement n) => new(Text(n, "metadata", "name"),
        Array(n, "status", "conditions").Any(c => Text(c, "type") == "Ready" && Text(c, "status") == "True"),
        Text(n, "status", "nodeInfo", "kubeletVersion"), Time(n, "metadata", "creationTimestamp"));
}

/// <summary>The API paths of the kinds the extension reads.</summary>
public static class KubePaths
{
    private static readonly Dictionary<string, (string Api, bool Namespaced)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pods"] = ("/api/v1", true),
        ["services"] = ("/api/v1", true),
        ["events"] = ("/api/v1", true),
        ["configmaps"] = ("/api/v1", true),
        ["secrets"] = ("/api/v1", true),
        ["nodes"] = ("/api/v1", false),
        ["namespaces"] = ("/api/v1", false),
        ["deployments"] = ("/apis/apps/v1", true),
        ["statefulsets"] = ("/apis/apps/v1", true),
        ["daemonsets"] = ("/apis/apps/v1", true),
        ["jobs"] = ("/apis/batch/v1", true),
        ["ingresses"] = ("/apis/networking.k8s.io/v1", true),
        ["applications"] = ("/apis/argoproj.io/v1alpha1", true),
    };

    public static IReadOnlyCollection<string> All => Kinds.Keys;

    /// <summary>The path listing a kind, in one namespace or (empty) all of them, filtered by labels such as <c>app=shop</c>.</summary>
    public static string List(string kind, string @namespace = "", string labels = "")
    {
        if (!Kinds.TryGetValue(kind.Trim(), out var k))
            throw new ArgumentException($"Unknown kind '{kind}'. Known: {string.Join(", ", Kinds.Keys)}.");
        var space = k.Namespaced && @namespace.Trim().Length > 0 ? $"/namespaces/{Uri.EscapeDataString(@namespace.Trim())}" : "";
        var query = labels.Trim().Length > 0 ? $"?labelSelector={Uri.EscapeDataString(labels.Trim())}" : "";
        return $"{k.Api}{space}/{kind.Trim().ToLowerInvariant()}{query}";
    }
}
