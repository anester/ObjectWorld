using ObjectWorld.Core;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>Spec 19: every change goes through <see cref="ChangeAsync"/>.</summary>
public sealed partial class ClusterObject
{
    private const string Json = "application/json";
    private const string MergePatch = "application/merge-patch+json";

    /// <summary>What the cluster is called in questions and the activity log.</summary>
    private string Called => Title.Length > 0 ? Title : Context.Length > 0 ? Context : Api.Context;

    /// <summary>
    /// The only way to change the cluster: refused while read-only, confirmed by the user (and by typing
    /// the cluster's name when asked for), and recorded whether it works or not.
    /// </summary>
    /// <returns>False if the user said no.</returns>
    public async Task<bool> ChangeAsync(string what, string where, string details, Func<IKubeApi, Task> change, CancellationToken cancellationToken = default)
    {
        if (ReadOnly)
            throw new InvalidOperationException($"The cluster is read-only; turn its readOnly off to {what.ToLowerInvariant()}.");
        var api = Api;
        var cluster = Called;
        var question = $"{what} {where} in cluster {cluster}?" + (details.Length > 0 ? $"\n\n{details}" : "");
        if (!await World.Alerts.ConfirmAsync(question, $"Change {cluster}", cancellationToken).ConfigureAwait(false))
            return false;
        if (ConfirmByName && await World.Alerts.PromptAsync($"Type {cluster} to {what.ToLowerInvariant()} {where}.", $"Change {cluster}", cancellationToken).ConfigureAwait(false) != cluster)
            return false;
        // Read-only, the context or trust may have changed while the question was open.
        if (ReadOnly || !ReferenceEquals(api, Api))
            throw new InvalidOperationException("The cluster's settings changed while waiting; nothing was changed.");
        try
        {
            await change(api).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            World.Activity.Record($"{what} {where}", cluster, false, ex.Message);
            throw;
        }
        World.Activity.Record($"{what} {where}", cluster, true);
        return true;
    }

    private static string ObjectPath(string kind, string @namespace, string name) =>
        @namespace.Trim().Length > 0 && name.Trim().Length > 0
            ? $"{KubePaths.List(kind, @namespace)}/{Uri.EscapeDataString(name.Trim())}"
            : throw new ArgumentException("Name the namespace and the object.");

    /// <summary>Restarts a deployment's pods, as <c>kubectl rollout restart</c> does.</summary>
    public Task<bool> RestartAsync(string @namespace, string name, string kind = "deployments", CancellationToken cancellationToken = default)
    {
        var path = ObjectPath(kind, @namespace, name);
        var patch = WorldValue.Map([new("spec", WorldValue.Map([new("template", WorldValue.Map([new("metadata", WorldValue.Map(
            [new("annotations", WorldValue.Map([new("kubectl.kubernetes.io/restartedAt", WorldValue.Of(DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)))]))]))]))]))]);
        return ChangeAsync("Restart", $"{kind} {@namespace}/{name}", "", async api =>
            (await api.SendAsync(HttpMethod.Patch, path, ToJson(patch), MergePatch, cancellationToken).ConfigureAwait(false)).Dispose(), cancellationToken);
    }

    /// <summary>Sets how many replicas a deployment or stateful set runs.</summary>
    public Task<bool> ScaleAsync(string @namespace, string name, int replicas, string kind = "deployments", CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(replicas);
        var path = ObjectPath(kind, @namespace, name) + "/scale";
        return ChangeAsync($"Scale to {replicas}", $"{kind} {@namespace}/{name}", "", async api =>
            (await api.SendAsync(HttpMethod.Patch, path, $"{{\"spec\":{{\"replicas\":{replicas}}}}}", MergePatch, cancellationToken).ConfigureAwait(false)).Dispose(), cancellationToken);
    }

    /// <summary>Deletes one object.</summary>
    public Task<bool> DeleteAsync(string kind, string @namespace, string name, CancellationToken cancellationToken = default)
    {
        var path = ObjectPath(kind, @namespace, name);
        return ChangeAsync("Delete", $"{kind} {@namespace}/{name}", "", async api =>
            (await api.SendAsync(HttpMethod.Delete, path, null, Json, cancellationToken).ConfigureAwait(false)).Dispose(), cancellationToken);
    }

    private static string ToJson(WorldValue value) => System.Text.Json.JsonSerializer.Serialize(Plain(value));

    private static object? Plain(WorldValue value) => value switch
    {
        MapValue map => map.Entries.ToDictionary(e => e.Key, e => Plain(e.Value)),
        StringValue s => s.Value,
        _ => null,
    };
}
