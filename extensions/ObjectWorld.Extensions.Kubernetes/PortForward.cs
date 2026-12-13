using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>
/// A local address on 127.0.0.1 that reaches a service (through one of its ready pods) or a pod. Each
/// connection to it gets its own stream into the cluster. It only listens in a trusted world.
/// </summary>
public sealed class PortForwardRuntime : ClusterWatcherRuntime
{
    public static readonly string[] Settings = ["namespace", "service", "pod", "port", "localPort"];

    private readonly object _gate = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _listening;

    public PortForwardRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    protected override async Task<TimeSpan> RunAsync(IKubeApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string Text(string key) => settings.GetProperty(key).AsString().Trim();
        var (space, service, pod) = (Text("namespace"), Text("service"), Text("pod"));
        var port = (int)settings.GetProperty("port").AsInt();
        var pause = TimeSpan.FromSeconds(5);
        if (space.Length == 0 || port <= 0 || (service.Length == 0 && pod.Length == 0))
            return pause;

        string address;
        lock (_gate)
        {
            if (_listener is null || _listening!.IsCancellationRequested)
                Listen();
            address = $"http://127.0.0.1:{((IPEndPoint)_listener!.LocalEndpoint).Port}";
        }
        // Each look, so a settings change that blanked it is put right.
        await SetAddressAsync(address).ConfigureAwait(false);
        return pause;

        void Listen()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var listener = new TcpListener(IPAddress.Loopback, (int)settings.GetProperty("localPort").AsInt());
            listener.Start();
            _listener = listener;
            _listening = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _listening.Token;
            // Stops with the settings, the trust or the object, even between two looks.
            token.Register(listener.Stop);
            _ = AcceptAsync(listener, api, space, service, pod, port, token);
        }
    }

    private async Task AcceptAsync(TcpListener listener, IKubeApi api, string space, string service, string pod, int port, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                _ = ForwardAsync(client, api, space, service, pod, port, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task ForwardAsync(TcpClient client, IKubeApi api, string space, string service, string pod, int port, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                var (target, targetPort) = service.Length > 0
                    ? await ResolveAsync(api, space, service, port, cancellationToken).ConfigureAwait(false)
                    : (pod, port);
                await using var remote = await api.ForwardAsync(space, target, targetPort, cancellationToken).ConfigureAwait(false);
                await using var local = client.GetStream();
                using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var up = local.CopyToAsync(remote, either.Token);
                var down = remote.CopyToAsync(local, either.Token);
                await Task.WhenAny(up, down).ConfigureAwait(false);
                await either.CancelAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!cancellationToken.IsCancellationRequested)
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "kubernetes", $"Port-forward failed: {ex.Message}", Context.World.WorldId, Context.Id);
            }
        }
    }

    /// <summary>A ready pod behind a service, and the port it listens on for the service's port.</summary>
    public static async Task<(string Pod, int Port)> ResolveAsync(IKubeApi api, string space, string service, int port, CancellationToken cancellationToken)
    {
        using var found = await api.GetAsync($"{KubePaths.List("services", space)}/{Uri.EscapeDataString(service)}", cancellationToken).ConfigureAwait(false);
        var selector = KubeJson.At(found.RootElement, "spec", "selector") is { ValueKind: JsonValueKind.Object } s
            ? string.Join(",", s.EnumerateObject().Select(l => $"{l.Name}={l.Value.GetString()}"))
            : "";
        if (selector.Length == 0)
            throw new InvalidOperationException($"Service '{service}' selects no pods.");
        var spec = KubeJson.Array(found.RootElement, "spec", "ports").FirstOrDefault(p => KubeJson.Number(p, "port") == port);
        if (spec.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Service '{service}' has no port {port}.");

        using var pods = await api.GetAsync(KubePaths.List("pods", space, selector), cancellationToken).ConfigureAwait(false);
        var pod = KubeJson.Array(pods.RootElement, "items").FirstOrDefault(p => KubeJson.Pod(p).Ready);
        if (pod.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"Service '{service}' has no ready pod.");

        // targetPort is a number, the name of a container port, or absent (the same as port).
        var target = (int)KubeJson.Number(spec, "targetPort");
        if (target == 0 && KubeJson.Text(spec, "targetPort") is { Length: > 0 } name)
        {
            target = (int)KubeJson.Array(pod, "spec", "containers").SelectMany(c => KubeJson.Array(c, "ports"))
                .Where(p => KubeJson.Text(p, "name") == name).Select(p => KubeJson.Number(p, "containerPort")).FirstOrDefault();
        }
        return (KubeJson.Text(pod, "metadata", "name"), target > 0 ? target : port);
    }

    private async Task SetAddressAsync(string address)
    {
        if (!Context.World.IsClosed && Context.World.TryGetSnapshot(Context.Id) is { } now && now.GetProperty("address").AsString() != address)
            await Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue> { ["address"] = WorldValue.Of(address) })).ConfigureAwait(false);
    }

    private void StopListening()
    {
        lock (_gate)
        {
            _listening?.Cancel();
            _listener?.Stop();
            _listener = null;
        }
    }

    protected override void OnSettingsChanged()
    {
        StopListening();
        _ = SetAddressAsync("");
    }

    public override ValueTask DisposeAsync()
    {
        StopListening();
        return base.DisposeAsync();
    }
}

/// <summary>A local address for a service in the cluster.</summary>
public sealed class PortForwardObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Namespace
    {
        get => GetString("namespace");
        set => Set("namespace", WorldValue.Of(value));
    }

    public string Service
    {
        get => GetString("service");
        set => Set("service", WorldValue.Of(value));
    }

    /// <summary>The service's (or pod's) port.</summary>
    public long Port
    {
        get => GetInt("port");
        set => Set("port", WorldValue.Of(value));
    }

    /// <summary>e.g. <c>http://127.0.0.1:50123</c>; empty while not listening.</summary>
    public string Address => GetString("address");
}
