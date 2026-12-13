using System.Net;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Observability.Tests;

/// <summary>Spec 20, against made-up answers.</summary>
public sealed class ObservabilityTests : IDisposable
{
    private sealed class Fake : HttpMessageHandler
    {
        public Dictionary<string, string> Answers { get; } = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            lock (Requests)
                Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers[request.RequestUri!.AbsolutePath]) });
        }
    }

    private readonly Fake _fake = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly WorldRuntime _world;

    public ObservabilityTests()
    {
        var catalog = ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source,
            new ExtensionSource("objectworld.observability", new ObservabilityExtension(), typeof(ObservabilityExtension).Assembly),
        ]);
        _world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry());
    }

    public void Dispose() => _closing.Cancel();

    private static InMemorySecretStore Secrets()
    {
        var store = new InMemorySecretStore();
        store.Set("prom", "made-up:password");
        return store;
    }

    private ObjectRuntimeContext Create(string type, params (string Key, string Value)[] properties)
    {
        var id = ObjectId.New();
        var values = properties.ToDictionary(p => p.Key, p => WorldValue.Of(p.Value));
        values["address"] = WorldValue.Of("http://127.0.0.1:1");
        _world.ExecuteOrThrow(new CreateObjectCommand(type, "Source", Id: id, InitialProperties: values));
        return new(_world, id, null!, new ExtensionServices(_world.Diagnostics, TimeProvider.System, Secrets()), _closing.Token);
    }

    private static async Task<DataResult> FirstResult(PollingRuntime runtime)
    {
        var done = new TaskCompletionSource<DataResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.ResultChanged += (_, e) => done.TrySetResult(e.Result!);
        runtime.Connect();
        var result = await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        runtime.Disconnect();
        return result;
    }

    [Fact]
    public async Task Prometheus_Instant_IsATable_AndAThresholdAlerts()
    {
        _fake.Answers["/api/v1/query"] = """{"data":{"result":[{"metric":{"queue":"orders"},"value":[100,"1500"]},{"metric":{"queue":"mail"},"value":[100,"2"]}]}}""";
        await using var runtime = new PrometheusRuntime(Create("obs.prometheus", ("query", "depth"), ("threshold", "> 1000"), ("authSecret", "prom")), () => _fake);

        var table = await FirstResult(runtime);

        Assert.Equal(["queue", "value"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.Equal("Basic", _fake.Requests[0].Headers.Authorization!.Scheme);
        Assert.Contains("1500", Assert.Single(_world.Alerts.All).Title);
    }

    [Fact]
    public async Task PrometheusAlerts_ShowOnlyFiring_AndGoWithTheObject()
    {
        _fake.Answers["/api/v1/alerts"] = """{"data":{"alerts":[{"labels":{"alertname":"ShopDown","severity":"critical"},"state":"firing"},{"labels":{"alertname":"Later"},"state":"pending"}]}}""";
        var runtime = new PrometheusAlertsRuntime(Create("obs.promalerts"), () => _fake);

        Assert.Equal(2, (await FirstResult(runtime)).RowCount);
        Assert.Equal("ShopDown", Assert.Single(_world.Alerts.All).Title);

        await runtime.DisposeAsync();
        Assert.Empty(_world.Alerts.All);
    }

    [Fact]
    public async Task Loki_FillsTheLog_OldestFirst()
    {
        _fake.Answers["/loki/api/v1/query_range"] = """{"data":{"result":[{"stream":{"app":"shop"},"values":[["2000000000","second"],["1000000000","first"]]}]}}""";
        await using var runtime = new LokiRuntime(Create("obs.loki", ("query", "{app=\"shop\"}")), () => _fake);

        await FirstResult(runtime);

        Assert.Equal(["first", "second"], runtime.Log.Read().Lines);
    }

    [Fact]
    public async Task RabbitMq_ListsQueues_AndWarnsPerQueue()
    {
        _fake.Answers["/api/queues"] = """[{"name":"orders","vhost":"/","messages":1200,"consumers":0},{"name":"mail","vhost":"/","messages":300}]""";
        await using var runtime = new RabbitMqRuntime(Create("obs.rabbitmq", ("thresholds", "orders > 1000\n* > 100 for 5")), () => _fake);

        var table = await FirstResult(runtime);

        Assert.Equal(2, table.RowCount);
        // "mail" is over its limit too, but not yet for five minutes.
        Assert.Contains("orders", Assert.Single(_world.Alerts.All).Title);
    }

    [Theory]
    [InlineData("> 5", 6, true)]
    [InlineData("< 1", 1, false)]
    public void Thresholds_Parse(string text, double value, bool crossed) => Assert.Equal(crossed, Threshold.Parse(text, 0)!.Crossed(value));
}
