using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>Spec 12 §6: a cluster connection belongs to the world or app that holds its Cluster object.</summary>
public sealed class IslandTests
{
    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, Core.Values.WorldValue? data = null) { }
    }

    [Fact]
    public async Task ClusterConnections_DoNotCrossBetweenTheWorldAndAnApp()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.kubernetes", new KubernetesExtension())]);
        var islands = Enumerable.Range(0, 2).Select(_ =>
        {
            var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry());
            return (World: world, Runtimes: new ObjectRuntimeManager(world, catalog, new NoEvents(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore())));
        }).ToList();
        try
        {
            islands[0].World.ExecuteOrThrow(new CreateObjectCommand(KubernetesExtension.ClusterType, "Cluster"));

            Assert.NotNull(ClusterRuntime.Of(islands[0].World));
            Assert.Throws<InvalidOperationException>(() => ClusterRuntime.Of(islands[1].World));
        }
        finally
        {
            foreach (var (world, runtimes) in islands)
            {
                world.Close();
                await runtimes.ShutdownAsync();
            }
        }
    }
}
