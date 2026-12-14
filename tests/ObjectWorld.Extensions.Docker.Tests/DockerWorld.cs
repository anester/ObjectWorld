using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>A world with the extension and a fake engine.</summary>
public sealed class DockerWorld : IAsyncDisposable
{
    private readonly ObjectRuntimeManager _runtimes;

    public DockerWorld()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source,
            new ExtensionSource("objectworld.docker", new DockerExtension(() => { Opened++; return Fake; }))]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        World = WorldRuntime.CreateNew(Dispatcher, catalog.CreateTypeRegistry());
        Services = new ExtensionServices(World.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => Trusted };
        _runtimes = new ObjectRuntimeManager(World, catalog, new NoEvents(), Services);
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    public FakeEngine Fake { get; } = new();

    public int Opened { get; private set; }

    public bool Trusted { get; set; } = true;

    public ManualDispatcher Dispatcher { get; } = new();

    public WorldRuntime World { get; }

    public ExtensionServices Services { get; }

    public ObjectId Add(string type, string name, params (string Key, object Value)[] properties)
    {
        var id = World.ExecuteOrThrow(new CreateObjectCommand(type, name)).ObjectId!.Value;
        foreach (var (key, value) in properties)
        {
            World.ExecuteOrThrow(new SetPropertyCommand(id, key, value switch
            {
                bool b => WorldValue.Of(b),
                int n => WorldValue.Of((long)n),
                _ => WorldValue.Of((string)value),
            }));
        }
        Dispatcher.RunPending();
        return id;
    }

    public DockerObject Docker() => new(World, Add(DockerExtension.EngineType, "Docker"));

    public bool RunUntil(Func<bool> done) => Dispatcher.RunUntil(done, TimeSpan.FromSeconds(30));

    public async ValueTask DisposeAsync()
    {
        World.Close();
        await _runtimes.ShutdownAsync();
    }
}
