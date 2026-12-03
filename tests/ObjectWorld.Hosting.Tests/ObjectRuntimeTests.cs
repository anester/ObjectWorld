using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Runtime companion lifecycle (extensibility spec §4.3).</summary>
public class ObjectRuntimeTests
{
    private sealed class Probe(ObjectRuntimeContext context, TimeSpan? disposeDelay = null) : ObjectRuntime(context)
    {
        public bool Disposed { get; private set; }
        public List<string> Changes { get; } = [];
        public CancellationToken Closing => Context.WorldClosing;

        public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys) => Changes.AddRange(keys);

        public override async ValueTask DisposeAsync()
        {
            if (disposeDelay is { } delay)
                await Task.Delay(delay);
            Disposed = true;
        }
    }

    private sealed class DelegateExtension(Action<IExtensionBuilder> register) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => register(builder);
    }

    private sealed class NullSink : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    private static int s_created;

    private static (WorldRuntime World, ObjectRuntimeManager Manager) Create(
        Func<ObjectRuntimeContext, IObjectRuntime>? factory = null, TimeSpan? disposeTimeout = null)
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            new ExtensionSource("probe", new DelegateExtension(b => b
                .AddType(new ObjectTypeDefinition("probe.thing", "Thing", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                    [new PropertyDefinition("n", ValueKind.Int, WorldValue.Of(0L))]))
                .WithRuntime(factory ?? (ctx => { Interlocked.Increment(ref s_created); return new Probe(ctx); })))),
        ]);
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        return (world, new ObjectRuntimeManager(world, catalog, new NullSink(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()), disposeTimeout));
    }

    [Fact]
    public void Runtime_IsCreatedLazily_AndOnlyOnce_UnderConcurrency()
    {
        var created = 0;
        var (world, manager) = Create(ctx => { Interlocked.Increment(ref created); Thread.Sleep(20); return new Probe(ctx); });
        var thing = world.Create("probe.thing");
        Assert.Equal(0, created);
        Assert.Equal(0, manager.ActiveCount);

        var runtimes = new object?[16];
        Parallel.For(0, runtimes.Length, i => runtimes[i] = world.GetRuntime<Probe>(thing.Id));

        Assert.Equal(1, created);
        Assert.All(runtimes, r => Assert.Same(runtimes[0], r));
        Assert.Equal(1, manager.ActiveCount);
    }

    [Fact]
    public void TypesWithoutRuntime_ReturnNull_AndTypedLookupExplains()
    {
        var (world, _) = Create();
        var label = world.Create("label");

        Assert.Null(world.RuntimeProvider!.GetRuntime(label.Id));
        var ex = Assert.Throws<WorldException>(() => world.GetRuntime<Probe>(label.Id));
        Assert.Contains("has no runtime", ex.Message);
    }

    [Fact]
    public void FailingFactory_IsReported_AndRetriedNextTime()
    {
        var attempts = 0;
        var (world, _) = Create(ctx => ++attempts == 1 ? throw new InvalidOperationException("no driver") : new Probe(ctx));
        var thing = world.Create("probe.thing");

        var ex = Assert.Throws<WorldException>(() => world.GetRuntime<Probe>(thing.Id));
        Assert.Contains("no driver", ex.Message);
        Assert.Contains(world.Diagnostics.Entries, e => e.Severity == DiagnosticSeverity.Error && e.ObjectId == thing.Id);

        Assert.NotNull(world.GetRuntime<Probe>(thing.Id));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void PropertyChanges_AreForwarded_OnlyToCreatedRuntimes()
    {
        var (world, _) = Create();
        var thing = world.Create("probe.thing");
        thing.SetProperty("n", 1); // no runtime yet: nothing to notify

        var probe = world.GetRuntime<Probe>(thing.Id);
        thing.SetProperty("n", 2);

        Assert.Equal(["n"], probe.Changes);
    }

    [Fact]
    public void DeletingObject_DisposesItsRuntime()
    {
        var (world, manager) = Create();
        var thing = world.Create("probe.thing");
        var probe = world.GetRuntime<Probe>(thing.Id);

        world.Delete(thing.Id);

        Assert.True(SpinWait.SpinUntil(() => probe.Disposed, TimeSpan.FromSeconds(5)));
        Assert.Equal(0, manager.ActiveCount);
    }

    [Fact]
    public async Task ClosingWorld_CancelsToken_AndShutdownDisposesAll()
    {
        var (world, manager) = Create();
        var probes = Enumerable.Range(0, 3).Select(_ => world.GetRuntime<Probe>(world.Create("probe.thing").Id)).ToList();

        world.Close();
        Assert.All(probes, p => Assert.True(p.Closing.IsCancellationRequested));
        Assert.True(await manager.ShutdownAsync());

        Assert.All(probes, p => Assert.True(p.Disposed));
        Assert.Null(world.RuntimeProvider);
    }

    [Fact]
    public async Task SlowDisposal_IsBounded_AndReported()
    {
        var (world, manager) = Create(ctx => new Probe(ctx, disposeDelay: TimeSpan.FromSeconds(30)), disposeTimeout: TimeSpan.FromMilliseconds(100));
        world.GetRuntime<Probe>(world.Create("probe.thing").Id);
        world.Close();

        var started = DateTime.UtcNow;
        Assert.False(await manager.ShutdownAsync());

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Contains(world.Diagnostics.Entries, e => e.Message.Contains("did not finish disposing"));
    }

    [Fact]
    public async Task AfterShutdown_NoNewRuntimes()
    {
        var (world, manager) = Create();
        var thing = world.Create("probe.thing");
        await manager.ShutdownAsync();

        world.RuntimeProvider = manager; // even if someone kept a reference
        Assert.Throws<WorldClosedException>(() => manager.GetRuntime(thing.Id));
    }

    [Fact]
    public void PlaceholderTypes_NeverGetRuntimes()
    {
        var (world, _) = Create();
        var thing = world.Create("probe.thing");
        world.Types.ReplaceWithPlaceholder("probe.thing"); // as when saved by a newer extension version

        Assert.Null(world.RuntimeProvider!.GetRuntime(thing.Id));
    }

    [Fact]
    public void RuntimeOnlyProperty_DoesNotAdvancePersistentRevision()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            new ExtensionSource("status", new DelegateExtension(b => b.AddType(new ObjectTypeDefinition(
                "status.thing", "Thing", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [
                    new PropertyDefinition("saved", ValueKind.Int, WorldValue.Of(0L)),
                    new PropertyDefinition("status", ValueKind.String, WorldValue.Of(""), persisted: false),
                ])))),
        ]);
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        var thing = world.Create("status.thing");
        var persistent = world.PersistentRevision;

        thing.SetProperty("status", "running");
        Assert.Equal(persistent, world.PersistentRevision);
        Assert.True(world.Revision > persistent);

        // Mixed update: any persisted key makes it a persistent change.
        world.ExecuteOrThrow(new SetPropertiesCommand(thing.Id, new Dictionary<string, WorldValue>
        {
            ["status"] = WorldValue.Of("done"),
            ["saved"] = WorldValue.Of(1L),
        }));
        Assert.Equal(world.Revision, world.PersistentRevision);
    }
}
