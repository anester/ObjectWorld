using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 17 §2: live data sources push results, show their state and reconnect.</summary>
public sealed class LiveDataSourceTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>A source the test drives: each connection reads rows from a channel until it is completed.</summary>
    private sealed class FakeLive(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
    {
        public Channel<string> Feed { get; private set; } = Channel.CreateUnbounded<string>();
        public int Connections;
        public string? Refuse;

        public void Drop(string reason)
        {
            var old = Feed;
            Feed = Channel.CreateUnbounded<string>();
            old.Writer.Complete(new IOException(reason));
        }

        protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Connections);
            if (Refuse is { } reason)
                throw new IOException(reason);
            var feed = Feed;
            stream.Connected();
            await foreach (var value in feed.Reader.ReadAllAsync(cancellationToken))
                stream.Publish(DataResult.FromRows([new Dictionary<string, WorldValue> { ["name"] = WorldValue.Of(value) }], DateTimeOffset.UnixEpoch));
        }
    }

    private sealed class Extension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("fake.live", "Fake live", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                    DataSources.LiveProperties)
                { Capabilities = [DataSources.Capability] })
                .WithRuntime(ctx => new FakeLive(ctx));
    }

    private readonly ManualDispatcher _dispatcher = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _runtimes;
    private readonly ExtensionServices _services;
    private readonly DataRefreshScheduler _refresh;
    private readonly ObjectId _source;
    private bool _trusted = true;

    public LiveDataSourceTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("fake", new Extension())]);
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry());
        _services = new ExtensionServices(_world.Diagnostics, _time, new InMemorySecretStore()) { Trusted = () => _trusted };
        _runtimes = new ObjectRuntimeManager(_world, catalog, new NoEvents(), _services);
        _refresh = new DataRefreshScheduler(_world, _time);
        _source = _world.ExecuteOrThrow(new CreateObjectCommand("fake.live", "Pods")).ObjectId!.Value;
    }

    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    public void Dispose()
    {
        _refresh.Dispose();
        _world.Close();
        _runtimes.ShutdownAsync().GetAwaiter().GetResult();
    }

    private FakeLive Runtime => _world.GetRuntime<FakeLive>(_source);

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private string State => _world.GetSnapshot(_source).GetProperty(DataSources.StateProperty).AsString();

    private string? Name => Runtime.Current?.GetValue(0, "name").AsString();

    [Fact]
    public void Enabled_Connects_AndPushedResultsArrive_WithoutMakingTheWorldDirty()
    {
        var saved = _world.PersistentRevision;
        _refresh.Enabled = true;
        Pump(() => State == "live");

        Runtime.Feed.Writer.TryWrite("web-1");
        Pump(() => Name == "web-1");

        Assert.Equal(saved, _world.PersistentRevision);
    }

    [Fact]
    public void FastResults_AreCoalesced()
    {
        _refresh.Enabled = true;
        Pump(() => State == "live");
        var published = 0;
        Runtime.ResultChanged += (_, _) => Interlocked.Increment(ref published);

        Runtime.Feed.Writer.TryWrite("1");
        Pump(() => Name == "1");
        foreach (var value in new[] { "2", "3", "4" })
            Runtime.Feed.Writer.TryWrite(value);
        Pump(() => Runtime.Feed.Reader.Count == 0);
        Thread.Sleep(50);
        Assert.Equal("1", Name);

        _time.Advance(LiveDataSourceRuntime.PublishInterval);
        Pump(() => Name == "4");

        Assert.Equal(2, published);
    }

    [Fact]
    public void LostConnection_IsStale_AndReconnects()
    {
        _refresh.Enabled = true;
        Pump(() => State == "live");
        Runtime.Feed.Writer.TryWrite("web-1");
        Pump(() => Name == "web-1");

        Runtime.Drop("network gone");
        Pump(() => State == "stale");
        Assert.Equal("web-1", Name);
        Assert.Equal("network gone", Runtime.Problem);

        Pump(() =>
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            return State == "live";
        });
        Assert.Equal(2, Runtime.Connections);
    }

    [Fact]
    public void CannotConnect_IsFailed()
    {
        Runtime.Refuse = "no such host";
        _refresh.Enabled = true;

        Pump(() => State == "failed");

        Assert.Equal("no such host", _world.GetSnapshot(_source).GetProperty(DataSources.ProblemProperty).AsString());
    }

    [Fact]
    public void Untrusted_DoesNotConnect_AndLosingTrustStops()
    {
        _trusted = false;
        ((IRefreshable)Runtime).RefreshAsync(CancellationToken.None);
        Assert.Equal(LiveState.Off, Runtime.State);

        _trusted = true;
        Runtime.Connect();
        Pump(() => State == "live");
        _trusted = false;
        _services.RaiseTrustChanged();

        Pump(() => State == "off");
    }
}
