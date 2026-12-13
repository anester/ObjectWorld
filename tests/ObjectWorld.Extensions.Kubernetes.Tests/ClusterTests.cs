using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>Spec 18.1: the Cluster object and typed queries, against a fake cluster.</summary>
public sealed class ClusterTests : IAsyncDisposable
{
    private readonly FakeCluster _fake = new();
    private readonly List<string> _opened = [];
    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _runtimes;
    private bool _trusted = true;

    public ClusterTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source,
            new ExtensionSource("objectworld.kubernetes", new KubernetesExtension(context => { _opened.Add(context); return _fake; }))]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry());
        var services = new ExtensionServices(_world.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => _trusted };
        _runtimes = new ObjectRuntimeManager(_world, catalog, new NoEvents(), services);
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, Core.Values.WorldValue? data = null) { }
    }

    public async ValueTask DisposeAsync()
    {
        _world.Close();
        await _runtimes.ShutdownAsync();
    }

    private ClusterObject Create()
    {
        var id = _world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.ClusterType, "Cluster")).ObjectId!.Value;
        _dispatcher.RunPending();
        return new ClusterObject(_world, id);
    }

    [Fact]
    public void AWorld_HasAtMostOneCluster()
    {
        var first = Create();
        var second = _world.Execute(new CreateObjectCommand(KubernetesExtension.ClusterType, "Another"));
        Assert.Contains("only one Cluster", second.Error);

        // Deleting it makes room again.
        _world.ExecuteOrThrow(new DeleteCommand(first.Id));
        Create();
    }

    [Fact]
    public async Task PodsAsync_ReadsWhatIsWrong()
    {
        _fake.Responses["/api/v1/namespaces/demo/pods"] = FakeCluster.Pods;
        var cluster = Create();
        cluster.Context = "staging";

        var pods = await cluster.PodsAsync("demo");

        Assert.Equal(["staging"], _opened);
        Assert.Equal(["", "CrashLoopBackOff", "Unschedulable"], pods.Select(p => p.Reason));
        Assert.Equal([true, false, false], pods.Select(p => p.Ready));
        Assert.Equal(7, pods[1].Restarts);
        Assert.Equal("node-a", pods[0].Node);
    }

    [Fact]
    public async Task AnUntrustedWorld_DoesNotConnect()
    {
        _trusted = false;
        var cluster = Create();
        await Assert.ThrowsAsync<InvalidOperationException>(() => cluster.PodsAsync());
        Assert.Empty(_opened);
    }

    [Fact]
    public void Resources_ListThenFollowTheWatch()
    {
        _fake.Responses["/api/v1/namespaces/demo/pods"] = """{ "metadata": { "resourceVersion": "5" }, "items": [ { "metadata": { "uid": "a", "name": "shop-1", "namespace": "demo" } } ] }""";
        _fake.Responses["/api/v1/namespaces/demo/pods?watch=true&allowWatchBookmarks=true&resourceVersion=5"] =
            """{"type":"ADDED","object":{"metadata":{"uid":"b","name":"mail-1","namespace":"demo","resourceVersion":"6"}}}""" + "\n" +
            """{"type":"DELETED","object":{"metadata":{"uid":"a","name":"shop-1","namespace":"demo","resourceVersion":"7"}}}""";
        Create();
        var id = _world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.ResourcesType, "Pods")).ObjectId!.Value;
        _world.ExecuteOrThrow(new SetPropertyCommand(id, "namespace", Core.Values.WorldValue.Of("demo")));
        _dispatcher.RunPending();
        var pods = new ResourcesObject(_world, id);

        _world.GetRuntime<ResourcesRuntime>(id).Connect();

        Assert.True(_dispatcher.RunUntil(() => pods.Result is { RowCount: 1 } r && r.GetValue(0, 0).AsString() == "mail-1", TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void PodLogs_FollowEveryPodOfADeployment()
    {
        _fake.Responses["/apis/apps/v1/namespaces/demo/deployments/shop"] = """{ "spec": { "selector": { "matchLabels": { "app": "shop" } } } }""";
        _fake.Responses["/api/v1/namespaces/demo/pods?labelSelector=app%3Dshop"] = """{ "items": [ { "metadata": { "name": "shop-1" } } ] }""";
        _fake.Responses["/api/v1/namespaces/demo/pods/shop-1/log?follow=true&tailLines=200"] = "started\nready";
        Create();
        var id = _world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.LogsType, "Logs")).ObjectId!.Value;
        _dispatcher.RunPending();
        var logs = new PodLogsObject(_world, id) { Namespace = "demo", Deployment = "shop" };

        Assert.True(_dispatcher.RunUntil(() => logs.Lines.Count >= 2, TimeSpan.FromSeconds(30)));
        Assert.Equal(["[shop-1] started", "[shop-1] ready"], logs.Lines.Take(2));
    }

    [Fact]
    public void Yaml_HidesSecretValues()
    {
        using var json = System.Text.Json.JsonDocument.Parse("""
            { "metadata": { "name": "shop", "annotations": { "copy": "bm90LXJlYWw=" }, "managedFields": [] }, "data": { "password": "bm90LXJlYWw=" } }
            """);
        var yaml = DetailsRuntime.ToYaml(json.RootElement, secret: true);
        Assert.Contains("password: (hidden)", yaml);
        Assert.DoesNotContain("bm90", yaml);
        Assert.DoesNotContain("managedFields", yaml);
    }

    [Fact]
    public async Task PortForward_ListensLocally_AndReachesAReadyPodOfTheService()
    {
        _fake.Responses["/api/v1/namespaces/demo/services/shop"] = """{ "spec": { "selector": { "app": "shop" }, "ports": [ { "port": 80, "targetPort": "web" } ] } }""";
        _fake.Responses["/api/v1/namespaces/demo/pods?labelSelector=app%3Dshop"] = """
            { "items": [ { "metadata": { "name": "shop-1" }, "spec": { "containers": [ { "ports": [ { "name": "web", "containerPort": 8080 } ] } ] },
              "status": { "phase": "Running", "containerStatuses": [ { "ready": true } ] } } ] }
            """;
        Create();
        var id = _world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.PortForwardType, "Web")).ObjectId!.Value;
        _dispatcher.RunPending();
        var forward = new PortForwardObject(_world, id) { Namespace = "demo", Service = "shop", Port = 80 };
        Assert.True(_dispatcher.RunUntil(() => forward.Address.Length > 0, TimeSpan.FromSeconds(30)));
        var address = new Uri(forward.Address);
        Assert.Equal("127.0.0.1", address.Host);

        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(address.Host, address.Port);
        using var reader = new StreamReader(client.GetStream());
        Assert.Equal("hello", await reader.ReadToEndAsync());
        Assert.Equal(["demo/shop-1:8080"], _fake.Forwards);
    }

    [Fact]
    public void Paths_NameTheNamespaceAndLabels()
    {
        Assert.Equal("/api/v1/nodes", KubePaths.List("nodes", "demo"));
        Assert.Equal("/api/v1/namespaces", KubePaths.List("namespaces", "demo"));
        Assert.Equal("/apis/apps/v1/namespaces/demo/deployments?labelSelector=app%3Dshop", KubePaths.List("Deployments", "demo", "app=shop"));
        Assert.Throws<ArgumentException>(() => KubePaths.List("gadgets"));
    }
}
