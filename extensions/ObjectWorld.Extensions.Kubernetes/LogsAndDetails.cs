using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using YamlDotNet.Serialization;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>
/// Restarts its work when the object's settings, the trust or the cluster change; nothing runs in an
/// untrusted world.
/// </summary>
public abstract class ClusterWatcherRuntime : ObjectRuntime
{
    private readonly object _gate = new();
    private readonly string[] _settings;
    private CancellationTokenSource? _work;
    private ClusterRuntime? _cluster;
    private bool _disposed;

    protected ClusterWatcherRuntime(ObjectRuntimeContext context, params string[] settings) : base(context)
    {
        _settings = settings;
        context.Services.TrustChanged += OnTrustChanged;
    }

    /// <summary>Call last in the constructor.</summary>
    protected void Restart()
    {
        lock (_gate)
        {
            _work?.Cancel();
            _work = null;
            if (_disposed || !Context.Services.IsTrusted || Context.WorldClosing.IsCancellationRequested)
                return;
            _work = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
            var token = _work.Token;
            _ = Task.Run(() => LoopAsync(token), token);
        }
    }

    /// <summary>One look at the cluster; called again after the returned pause, until the settings change.</summary>
    protected abstract Task<TimeSpan> RunAsync(IKubeApi api, ObjectSnapshot settings, CancellationToken cancellationToken);

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        string? reported = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var pause = TimeSpan.FromSeconds(5);
            try
            {
                var cluster = ClusterRuntime.Of(Context.World);
                if (!ReferenceEquals(cluster, _cluster))
                {
                    if (_cluster is not null)
                        _cluster.Reset -= Restart;
                    (_cluster = cluster).Reset += Restart;
                }
                if (Context.World.TryGetSnapshot(Context.Id) is not { } settings)
                    return;
                pause = await RunAsync(cluster.Api, settings, cancellationToken).ConfigureAwait(false);
                reported = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Once, not every few seconds while it lasts.
                if (!Context.WorldClosing.IsCancellationRequested && reported != ex.Message)
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "kubernetes", reported = ex.Message, Context.World.WorldId, Context.Id);
            }
            try
            {
                await Task.Delay(pause, Context.Services.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Any(_settings.Contains))
        {
            OnSettingsChanged();
            Restart();
        }
    }

    protected virtual void OnSettingsChanged()
    {
    }

    private void OnTrustChanged(object? sender, EventArgs e) => Restart();

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        if (_cluster is not null)
            _cluster.Reset -= Restart;
        lock (_gate)
        {
            _disposed = true;
            _work?.Cancel();
            _work = null;
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>Follows the logs of one pod, or of every pod of a deployment, into a log buffer.</summary>
public sealed class PodLogsRuntime : ClusterWatcherRuntime, ILogChoices
{
    public static readonly string[] Settings = ["namespace", "pod", "deployment", "container", "tail"];

    /// <summary>The pod annotation naming the container meant when none is named.</summary>
    public const string DefaultContainerAnnotation = "kubectl.kubernetes.io/default-container";

    private readonly object _choiceGate = new();
    private Following _following = new();
    private string? _picked;

    /// <summary>What one set of settings is following; replaced, not cleared, so a late stream can't disturb the next.</summary>
    private sealed class Following
    {
        // Pod to the time its stream ended, or null while it is being followed.
        public ConcurrentDictionary<string, DateTimeOffset?> Pods { get; } = new();

        // The container asked for, once the pod has been looked at; "" leaves it to the server.
        public string? Container { get; set; }
    }

    public PodLogsRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    public LogBuffer Log { get; } = new();

    public IReadOnlyList<LogChoice> Choices { get; private set; } = [];

    public string Chosen { get; private set; } = "";

    public event Action? ChoicesChanged;

    public void Choose(string key)
    {
        lock (_choiceGate)
        {
            if (key == Chosen || !Choices.Any(c => c.Key == key))
                return;
            _picked = Chosen = key;
            _following = new();
        }
        Log.Clear();
        Restart();
        ChoicesChanged?.Invoke();
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        // Another pod, or a typed container, goes back to the default.
        if (keys.Any(k => k is "namespace" or "pod" or "deployment" or "container"))
        {
            lock (_choiceGate)
            {
                _picked = null;
                Chosen = "";
                Choices = [];
            }
            ChoicesChanged?.Invoke();
        }
        base.OnPropertiesChanged(snapshot, keys);
    }

    protected override void OnSettingsChanged()
    {
        lock (_choiceGate)
            _following = new();
        Log.Clear();
    }

    protected override async Task<TimeSpan> RunAsync(IKubeApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string Text(string key) => settings.GetProperty(key).AsString().Trim();
        var (space, pod, deployment, container) = (Text("namespace"), Text("pod"), Text("deployment"), Text("container"));
        var tail = settings.GetProperty("tail").AsInt();
        var pause = TimeSpan.FromSeconds(10);
        if (space.Length == 0 || (pod.Length == 0 && deployment.Length == 0))
            return pause;

        Following following;
        lock (_choiceGate)
            following = _following;
        var pods = pod.Length > 0 ? [pod] : await PodsOfAsync(api, space, deployment, cancellationToken).ConfigureAwait(false);
        var asked = following.Container ?? (pods.Count > 0 ? await ContainerAsync(api, space, pods[0], container, following, cancellationToken).ConfigureAwait(false) : container);
        foreach (var name in pods)
        {
            var known = following.Pods.TryGetValue(name, out var ended);
            if (known && ended is null)
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            following.Pods[name] = null;
            var path = $"/api/v1/namespaces/{Uri.EscapeDataString(space)}/pods/{Uri.EscapeDataString(name)}/log?follow=true" +
                (ended is { } since ? $"&sinceTime={Uri.EscapeDataString(since.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))}" : $"&tailLines={tail}") +
                (asked.Length > 0 ? $"&container={Uri.EscapeDataString(asked)}" : "");
            _ = FollowAsync(api, path, following, name, pod.Length > 0 ? "" : $"[{name}] ", cancellationToken);
        }
        return pause;
    }

    /// <summary>
    /// Looks at the pod's containers and says which to ask for: the one picked in a viewer, else the
    /// <c>container</c> setting, else the pod's default, else its first.
    /// </summary>
    private async Task<string> ContainerAsync(IKubeApi api, string space, string pod, string setting, Following following, CancellationToken cancellationToken)
    {
        List<string> main;
        List<string> init;
        string preferred;
        try
        {
            using var found = await api.GetAsync($"{KubePaths.List("pods", space)}/{Uri.EscapeDataString(pod)}", cancellationToken).ConfigureAwait(false);
            main = [.. KubeJson.Array(found.RootElement, "spec", "containers").Select(c => KubeJson.Text(c, "name"))];
            init = [.. KubeJson.Array(found.RootElement, "spec", "initContainers").Select(c => KubeJson.Text(c, "name"))];
            preferred = KubeJson.Text(found.RootElement, "metadata", "annotations", DefaultContainerAnnotation);
        }
        catch (HttpRequestException)
        {
            // Not readable now: leave it to the server, and look again next time.
            return setting;
        }

        var asked = setting.Length > 0 ? setting : main.Contains(preferred) ? preferred : main.FirstOrDefault() ?? "";
        lock (_choiceGate)
        {
            if (!ReferenceEquals(following, _following))
                return asked;
            Choices = [.. main.Select(n => new LogChoice(n, n)), .. init.Select(n => new LogChoice(n, $"{n} (init)"))];
            if (_picked is { } picked && Choices.Any(c => c.Key == picked))
                asked = picked;
            Chosen = asked;
            // A pod with one container needs none named.
            following.Container = Choices.Count > 1 || setting.Length > 0 ? asked : "";
        }
        ChoicesChanged?.Invoke();
        return following.Container ?? "";
    }

    private async Task FollowAsync(IKubeApi api, string path, Following following, string pod, string prefix, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var line in api.LinesAsync(path, cancellationToken).ConfigureAwait(false))
            {
                if (cancellationToken.IsCancellationRequested)
                    return;
                Log.Append(prefix + line);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!cancellationToken.IsCancellationRequested)
                Log.Append($"{prefix}(log stream ended: {ex.Message})");
        }
        if (!cancellationToken.IsCancellationRequested)
            following.Pods[pod] = Context.Services.Time.GetUtcNow();
    }

    private static async Task<IReadOnlyList<string>> PodsOfAsync(IKubeApi api, string space, string deployment, CancellationToken cancellationToken)
    {
        using var found = await api.GetAsync($"{KubePaths.List("deployments", space)}/{Uri.EscapeDataString(deployment)}", cancellationToken).ConfigureAwait(false);
        var labels = KubeJson.At(found.RootElement, "spec", "selector", "matchLabels") is { ValueKind: JsonValueKind.Object } match
            ? string.Join(",", match.EnumerateObject().Select(l => $"{l.Name}={l.Value.GetString()}"))
            : "";
        // Without a selector every pod of the namespace would match.
        if (labels.Length == 0)
            return [];
        using var pods = await api.GetAsync(KubePaths.List("pods", space, labels), cancellationToken).ConfigureAwait(false);
        return [.. KubeJson.Array(pods.RootElement, "items").Select(p => KubeJson.Text(p, "metadata", "name"))];
    }
}

/// <summary>The YAML and events of one object, kept in runtime-only properties for bindings.</summary>
public sealed class DetailsRuntime : ClusterWatcherRuntime
{
    public static readonly string[] Settings = ["kind", "namespace", "objectName"];
    public const int MaxText = 200_000;

    public DetailsRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    protected override async Task<TimeSpan> RunAsync(IKubeApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string Text(string key) => settings.GetProperty(key).AsString().Trim();
        var (kind, space, name) = (Text("kind"), Text("namespace"), Text("objectName"));
        var (yaml, events) = ("", "");
        if (name.Length > 0)
        {
            using (var found = await api.GetAsync($"{KubePaths.List(kind, space)}/{Uri.EscapeDataString(name)}", cancellationToken).ConfigureAwait(false))
                yaml = ToYaml(found.RootElement, kind.Equals("secrets", StringComparison.OrdinalIgnoreCase));
            var path = KubePaths.List("events", space) + $"?fieldSelector={Uri.EscapeDataString("involvedObject.name=" + name)}";
            using var list = await api.GetAsync(path, cancellationToken).ConfigureAwait(false);
            events = string.Join('\n', KubeJson.Array(list.RootElement, "items").Select(KubeJson.Event).OrderByDescending(e => e.LastSeen)
                .Select(e => $"{e.LastSeen?.ToLocalTime():MM-dd HH:mm:ss}  {e.Type}  {e.Reason}: {e.Message}"));
        }
        var values = new Dictionary<string, WorldValue>
        {
            ["yaml"] = WorldValue.Of(Limit(yaml)),
            ["events"] = WorldValue.Of(Limit(events)),
        };
        if (Context.World.TryGetSnapshot(Context.Id) is { } now && values.Any(v => now.GetProperty(v.Key).AsString() != v.Value.AsString()))
            await Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, values)).ConfigureAwait(false);
        return TimeSpan.FromSeconds(10);
    }

    private static string Limit(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>The object as YAML, without the server's bookkeeping; a secret's values are hidden.</summary>
    public static string ToYaml(JsonElement item, bool secret)
    {
        object? Convert(JsonElement e, string key, bool hide) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject()
                // Annotations of a secret can hold a copy of it (kubectl's last-applied).
                .Where(p => p.Name != "managedFields" && !(secret && p.Name == "annotations"))
                .ToDictionary(p => p.Name, p => Convert(p.Value, p.Name, hide || (secret && p.Name is "data" or "stringData"))),
            JsonValueKind.Array => e.EnumerateArray().Select(v => Convert(v, key, hide)).ToList(),
            _ when hide => "(hidden)",
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.TryGetInt64(out var n) ? n : e.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
        return new SerializerBuilder().WithQuotingNecessaryStrings().Build().Serialize(Convert(item, "", false)!);
    }
}

/// <summary>A pod's (or deployment's) logs, for a log viewer's <c>source</c>.</summary>
public sealed class PodLogsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Namespace
    {
        get => GetString("namespace");
        set => Set("namespace", WorldValue.Of(value));
    }

    /// <summary>One pod; or leave empty and set <see cref="Deployment"/>.</summary>
    public string Pod
    {
        get => GetString("pod");
        set => Set("pod", WorldValue.Of(value));
    }

    /// <summary>Every pod of this deployment.</summary>
    public string Deployment
    {
        get => GetString("deployment");
        set => Set("deployment", WorldValue.Of(value));
    }

    /// <summary>The container followed; empty for the pod's default, else its first.</summary>
    public string Container
    {
        get => GetString("container");
        set => Set("container", WorldValue.Of(value));
    }

    /// <summary>The latest lines.</summary>
    public IReadOnlyList<string> Lines => World.GetRuntime<ILogSource>(Id).Log.Read().Lines;
}

/// <summary>One object's YAML and events.</summary>
public sealed class DetailsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    public string Namespace
    {
        get => GetString("namespace");
        set => Set("namespace", WorldValue.Of(value));
    }

    /// <summary>The object shown; empty for none.</summary>
    public string ObjectName
    {
        get => GetString("objectName");
        set => Set("objectName", WorldValue.Of(value));
    }

    public string Yaml => GetString("yaml");

    public string Events => GetString("events");
}
