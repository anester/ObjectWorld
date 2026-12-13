using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>Spec 19.1 and 19.4: the rules every change follows.</summary>
public sealed class ChangeTests : IAsyncDisposable
{
    private readonly FakeCluster _fake = new();
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _runtimes;
    private readonly ClusterObject _cluster;
    private readonly List<string> _questions = [];
    private bool _answer = true;
    private string _typed = "";

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, Core.Values.WorldValue? data = null) { }
    }

    public ChangeTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source,
            new ExtensionSource("objectworld.kubernetes", new KubernetesExtension(_ => _fake))]);
        _world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry());
        _runtimes = new ObjectRuntimeManager(_world, catalog, new NoEvents(), new ExtensionServices(_world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        var id = _world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.ClusterType, "Cluster")).ObjectId!.Value;
        _cluster = new ClusterObject(_world, id) { Title = "TEST" };
        _world.Alerts.Confirmer = (_, message, _) =>
        {
            _questions.Add(message);
            return Task.FromResult(_answer);
        };
        _world.Alerts.Prompter = (_, _, _) => Task.FromResult<string?>(_typed);
    }

    public async ValueTask DisposeAsync()
    {
        _world.Close();
        await _runtimes.ShutdownAsync();
    }

    [Fact]
    public async Task AReadOnlyCluster_ChangesNothing()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _cluster.RestartAsync("demo", "shop"));
        Assert.Empty(_questions);
        Assert.Empty(_fake.Changes);
    }

    [Fact]
    public async Task EachChange_IsConfirmed_AndRecorded()
    {
        _cluster.ReadOnly = false;
        _answer = false;
        Assert.False(await _cluster.DeleteAsync("pods", "demo", "shop-1"));
        Assert.Empty(_fake.Changes);

        _answer = true;
        Assert.True(await _cluster.ScaleAsync("demo", "shop", 3));
        Assert.Equal("Scale to 3 deployments demo/shop in cluster TEST?", _questions[^1]);
        Assert.Equal("PATCH /apis/apps/v1/namespaces/demo/deployments/shop/scale {\"spec\":{\"replicas\":3}}", Assert.Single(_fake.Changes));
        var entry = Assert.Single(_world.Activity.Entries);
        Assert.True(entry.Succeeded);
        Assert.Equal(("Scale to 3 deployments demo/shop", "TEST"), (entry.What, entry.Where));

        Assert.True(await _cluster.RestartAsync("demo", "shop"));
        Assert.Contains("restartedAt", _fake.Changes[^1]);
    }

    [Fact]
    public async Task Apply_ShowsTheDifferences_ThenApplies()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ow-apply-{Guid.NewGuid():N}.yaml");
        File.WriteAllText(file, "apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: shop\ndata:\n  colour: blue\n");
        const string path = "/api/v1/namespaces/demo/configmaps";
        _fake.Responses[$"{path}?fieldSelector=metadata.name%3Dshop"] =
            """{ "items": [ { "metadata": { "name": "shop", "annotations": { "argocd.argoproj.io/tracking-id": "x" } }, "data": { "colour": "red" } } ] }""";
        _fake.Responses[$"PATCH {path}/shop?fieldManager=objectworld&dryRun=All"] =
            """{ "metadata": { "name": "shop", "annotations": { "argocd.argoproj.io/tracking-id": "x" } }, "data": { "colour": "blue" } }""";
        _cluster.ReadOnly = false;

        try
        {
            Assert.True(await _cluster.ApplyAsync(file, "demo"));
        }
        finally
        {
            File.Delete(file);
        }

        Assert.Contains("-   colour: red\n+   colour: blue", Assert.Single(_questions));
        Assert.Contains("Argo CD", _questions[0]);
        Assert.StartsWith($"PATCH {path}/shop?fieldManager=objectworld ", _fake.Changes[^1]);
    }

    [Fact]
    public async Task Secrets_ShowKeyNamesOnly_AndSendTheValues()
    {
        _fake.Responses["/api/v1/namespaces/demo/secrets?fieldSelector=metadata.name%3Dshop"] =
            """{ "items": [ { "apiVersion": "v1", "kind": "Secret", "metadata": { "name": "shop", "resourceVersion": "3" }, "data": { "old": "eA==", "keep": "eQ==", "user": "YQ==" } } ] }""";
        _cluster.ReadOnly = false;
        var values = new Dictionary<string, string?> { ["keep"] = null, ["user"] = "made-up-user", ["token"] = "made-up-token" };

        Assert.True(await _cluster.SetSecretAsync("demo", "shop", values));

        Assert.Contains("Add: token\nChange: user\nRemove: old", Assert.Single(_questions));
        var sent = Assert.Single(_fake.Changes);
        Assert.StartsWith("PUT /api/v1/namespaces/demo/secrets/shop ", sent);
        Assert.Contains("\"keep\":\"eQ==\"", sent);
        var shown = _questions[0] + string.Join(" ", _world.Activity.Entries);
        Assert.DoesNotContain("made-up", shown);
    }

    [Fact]
    public async Task ConfirmByName_NeedsTheNameTyped()
    {
        _cluster.ReadOnly = false;
        _cluster.ConfirmByName = true;
        _typed = "test";
        Assert.False(await _cluster.DeleteAsync("pods", "demo", "shop-1"));
        _typed = "TEST";
        Assert.True(await _cluster.DeleteAsync("pods", "demo", "shop-1"));
        Assert.Single(_fake.Changes);
    }
}
