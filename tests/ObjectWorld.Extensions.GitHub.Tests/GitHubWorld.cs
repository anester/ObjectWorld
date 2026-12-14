using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>A world with the extension, talking to a fake GitHub.</summary>
public sealed class GitHubWorld : IAsyncDisposable
{
    public const string Token = "made-up-token";

    private readonly ObjectRuntimeManager _runtimes;

    public GitHubWorld()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source,
            new ExtensionSource("objectworld.github", new GitHubExtension(() => Fake.Address))]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        World = WorldRuntime.CreateNew(Dispatcher, catalog.CreateTypeRegistry());
        var secrets = new InMemorySecretStore();
        secrets.Set("github", Token);
        Services = new ExtensionServices(World.Diagnostics, TimeProvider.System, secrets) { Trusted = () => Trusted };
        _runtimes = new ObjectRuntimeManager(World, catalog, new NoEvents(), Services);
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    public FakeGitHub Fake { get; } = new();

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
                long n => WorldValue.Of(n),
                _ => WorldValue.Of((string)value),
            }));
        }
        Dispatcher.RunPending();
        return id;
    }

    public GitHubObject GitHub(bool token = true) =>
        new(World, Add(GitHubExtension.ConnectionType, "GitHub", token ? [("tokenSecret", "github")] : []));

    public bool RunUntil(Func<bool> done) => Dispatcher.RunUntil(done, TimeSpan.FromSeconds(30));

    public async ValueTask DisposeAsync()
    {
        World.Close();
        await _runtimes.ShutdownAsync();
        Fake.Dispose();
    }
}
