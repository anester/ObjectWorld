using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Ssh.Tests;

/// <summary>A world with the extension and a fake ssh.</summary>
public sealed class SshWorld : IAsyncDisposable
{
    private readonly ObjectRuntimeManager _runtimes;

    public SshWorld()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.ssh", new SshExtension(Fake))]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        World = WorldRuntime.CreateNew(Dispatcher, catalog.CreateTypeRegistry());
        var services = new ExtensionServices(World.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => Trusted };
        _runtimes = new ObjectRuntimeManager(World, catalog, new NoEvents(), services);
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    public FakeSsh Fake { get; } = new();

    public bool Trusted { get; set; } = true;

    public ManualDispatcher Dispatcher { get; } = new();

    public WorldRuntime World { get; }

    public ObjectId Add(string type, string name, ObjectId? host = null, params (string Key, object Value)[] properties)
    {
        var id = World.ExecuteOrThrow(new CreateObjectCommand(type, name)).ObjectId!.Value;
        if (host is { } target)
            World.ExecuteOrThrow(new SetReferenceCommand(id, SshExtension.HostSlot, target));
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

    public SshHostObject Host(string host = "web-test") => new(World, Add(SshExtension.HostType, "Host", null, ("host", host)));

    public bool RunUntil(Func<bool> done) => Dispatcher.RunUntil(done, TimeSpan.FromSeconds(30));

    public async ValueTask DisposeAsync()
    {
        World.Close();
        await _runtimes.ShutdownAsync();
    }
}
