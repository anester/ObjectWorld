using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>
/// The real API against the workload of scripts/k8s-test-workload.ps1. Skipped unless
/// OBJECTWORLD_K8S_LIVE=1 and KUBECONFIG names the test cluster; it reads only objectworld-test.
/// </summary>
public sealed class LiveClusterTests
{
    private const string Space = "objectworld-test";

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    [Fact]
    public async Task TheExtension_WatchesARealCluster()
    {
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_K8S_LIVE") != "1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KUBECONFIG")))
            Assert.Skip("No test cluster: set OBJECTWORLD_K8S_LIVE=1 and KUBECONFIG.");

        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.kubernetes", new KubernetesExtension())]);
        var dispatcher = new ManualDispatcher();
        var world = WorldRuntime.CreateNew(dispatcher, catalog.CreateTypeRegistry());
        var runtimes = new ObjectRuntimeManager(world, catalog, new NoEvents(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));

        ObjectId Create(string type, string name, params (string Key, object Value)[] properties) => world.ExecuteOrThrow(new CreateObjectCommand(type, name,
            InitialProperties: properties.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value)))).ObjectId!.Value;
        void Until(Func<bool> done, string what) => Assert.True(dispatcher.RunUntil(done, TimeSpan.FromSeconds(90)),
            $"{what}: {string.Join("; ", world.Diagnostics.Entries.Select(e => e.Message))} | {string.Join("; ", world.Alerts.All.Select(a => a.Title))}");
        string Text(ObjectId id, string key) => world.GetSnapshot(id).GetProperty(key).AsString();

        try
        {
            var cluster = new ClusterObject(world, Create(KubernetesExtension.ClusterType, "Cluster"));
            Assert.Contains("k3s", await cluster.VersionAsync());
            var services = await cluster.ServicesAsync(Space, "part-of=ow-workload");
            Assert.Equal("ow-web", Assert.Single(services).Name);

            var resources = new ResourcesObject(world, Create(KubernetesExtension.ResourcesType, "Pods", ("namespace", Space), ("labels", "part-of=ow-workload")));
            world.GetRuntime<ResourcesRuntime>(resources.Id).Connect();
            Until(() => resources.Result is { RowCount: 2 }, "resources");

            var logs = new PodLogsObject(world, Create(KubernetesExtension.LogsType, "Logs", ("namespace", Space), ("deployment", "ow-web")));
            Until(() => logs.Lines.Any(l => l.EndsWith("web started", StringComparison.Ordinal)), "logs");

            var details = Create(KubernetesExtension.DetailsType, "Details", ("kind", "deployments"), ("namespace", Space), ("objectName", "ow-web"));
            Until(() => Text(details, "yaml").Contains("name: ow-web", StringComparison.Ordinal), "details");

            var health = Create(KubernetesExtension.HealthType, "Health", ("namespace", Space), ("nodeNotReady", "off"), ("argoCd", "off"));
            Until(() => world.Alerts.All.Any(a => a.Title == "ow-crasher is crash-looping"), "health");
            Until(() => Text(health, "color") == "red", "health colour");

            var forward = Create(KubernetesExtension.PortForwardType, "Web", ("namespace", Space), ("service", "ow-web"), ("port", 80L));
            Until(() => Text(forward, "address").Length > 0, "port-forward");
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            for (var i = 0; i < 2; i++)
                Assert.Equal("hello from ow-web\n", await http.GetStringAsync(new Uri(Text(forward, "address"))));
        }
        finally
        {
            world.Close();
            await runtimes.ShutdownAsync();
        }
    }

    [Fact]
    public async Task TheExtension_ChangesOnlyItsTestObjects()
    {
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_K8S_LIVE") != "1" || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KUBECONFIG")))
            Assert.Skip("No test cluster: set OBJECTWORLD_K8S_LIVE=1 and KUBECONFIG.");

        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.kubernetes", new KubernetesExtension())]);
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry());
        var runtimes = new ObjectRuntimeManager(world, catalog, new NoEvents(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        world.Alerts.Confirmer = (_, _, _) => Task.FromResult(true);
        var file = Path.Combine(Path.GetTempPath(), $"ow-live-{Guid.NewGuid():N}.yaml");
        try
        {
            var id = world.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.ClusterType, "Cluster",
                InitialProperties: new Dictionary<string, WorldValue> { ["readOnly"] = WorldValue.Of(false) })).ObjectId!.Value;
            var cluster = new ClusterObject(world, id);
            await File.WriteAllTextAsync(file, "apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: ow-live-check\ndata:\n  greeting: made-up\n");

            Assert.Contains("greeting", Assert.Single(await cluster.PreviewAsync(file, Space)).Diff);
            Assert.True(await cluster.ApplyAsync(file, Space));
            Assert.True(await cluster.RestartAsync(Space, "ow-web"));
            Assert.True(await cluster.ScaleAsync(Space, "ow-web", 2));
            Assert.True(await cluster.ScaleAsync(Space, "ow-web", 1));
            Assert.True(await cluster.DeleteAsync("configmaps", Space, "ow-live-check"));
            Assert.All(world.Activity.Entries, e => Assert.Contains("\"Succeeded\":true", System.Text.Json.JsonSerializer.Serialize(e)));
        }
        finally
        {
            File.Delete(file);
            world.Close();
            await runtimes.ShutdownAsync();
        }
    }
}
