using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Git.Tests;

/// <summary>A world with the extension.</summary>
public sealed class GitWorld : IAsyncDisposable
{
    private readonly ObjectRuntimeManager _runtimes;

    public GitWorld()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.git", new GitExtension())]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        World = WorldRuntime.CreateNew(Dispatcher, catalog.CreateTypeRegistry());
        var services = new ExtensionServices(World.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => Trusted };
        _runtimes = new ObjectRuntimeManager(World, catalog, new NoEvents(), services);
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    public bool Trusted { get; set; } = true;

    public ManualDispatcher Dispatcher { get; } = new();

    public WorldRuntime World { get; }

    public ObjectId Add(string type, string name, params (string Key, string Value)[] properties)
    {
        var id = World.ExecuteOrThrow(new CreateObjectCommand(type, name)).ObjectId!.Value;
        foreach (var (key, value) in properties)
            World.ExecuteOrThrow(new SetPropertyCommand(id, key, WorldValue.Of(value)));
        Dispatcher.RunPending();
        return id;
    }

    public bool RunUntil(Func<bool> done) => Dispatcher.RunUntil(done, TimeSpan.FromSeconds(30));

    public async ValueTask DisposeAsync()
    {
        World.Close();
        await _runtimes.ShutdownAsync();
    }
}
