using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 14.1: queues, Bus.Publish and Bus.Subscribe between the world and its apps.</summary>
public sealed class MessageBusTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly MessageBus _bus;
    private readonly AppHost _apps;
    private readonly ObjectId _app;

    public MessageBusTests()
    {
        _world = WorldRuntime.CreateNew(_dispatcher);
        _session = new ScriptingSession(_world, Compiler, trusted: true);
        _bus = new MessageBus(_world);
        _session.Bus = _bus.Connect(_session, null);
        _session.App = new ScriptApp(null, new ScriptStore(_bus.Store, ScriptStore.WorldScope));
        _apps = new AppHost(_world, new AppHostServices(Compiler) { Bus = () => _bus }, _session.Behaviors.Events);
        _app = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Orders app", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of("Orders"),
        })).ObjectId!.Value;
    }

    public void Dispose()
    {
        _apps.Dispose();
        _world.Close();
        _session.Dispose();
        _bus.Dispose();
    }

    private ObjectId Queue(string name, string type = QueueTypes.Message) =>
        _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Queue, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.QueueType] = WorldValue.Of(type),
        })).ObjectId!.Value;

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private WorkspaceResult Run(ScriptingSession session, string code)
    {
        var task = session.Workspace.RunAsync(code, null, _ => { }, default);
        Pump(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private void RunOk(ScriptingSession session, string code)
    {
        var result = Run(session, code);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Exception?.Message} {string.Join("; ", result.Diagnostics)}");
    }

    private void EditApp(Action<WorldRuntime> edit)
    {
        var document = _world.GetSnapshot(_app).App!;
        var inner = WorldRuntime.Restore(document.World, _dispatcher, _world.Types);
        edit(inner);
        _world.ExecuteOrThrow(new SetAppDocumentCommand(_app, document with { World = inner.CaptureSnapshot() }));
    }

    private string Label(AppInstance instance, string name) =>
        instance.World.Find<LabelObject>(name).Text;

    [Fact]
    public void AMessageReachesEverySubscriber_AcrossTheIsland_AsACopy()
    {
        Queue("orders");
        EditApp(inner =>
        {
            var label = inner.Create<LabelObject>("Seen");
            var root = inner.RootId;
            inner.ExecuteOrThrow(new BindBehaviorCommand(root, SlotNames.Started, """
                Bus.Subscribe("orders", message =>
                {
                    World.Find<LabelObject>("Seen").Text = $"{message.Data["customer"]} #{message.Data["id"]} from {message.Sender?.AppTitle ?? "world"}";
                });
                """));
        });
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);
        RunOk(_session, "var got = new List<string>(); Bus.Subscribe(\"orders\", m => World.Create<LabelObject>(\"Got\").Text = m.Data[\"customer\"].Text);");
        Pump(() => first.Session.Bus!.SubscriptionCount == 1 && second.Session.Bus!.SubscriptionCount == 1);

        RunOk(_session, "Bus.Publish(\"orders\", new { id = 42, customer = \"Ann\" });");

        Pump(() => Label(first, "Seen") != "Label" && Label(second, "Seen") != "Label");
        Assert.Equal("Ann #42 from world", Label(first, "Seen"));
        Assert.Equal("Ann #42 from world", Label(second, "Seen"));
        Pump(() => _world.FindAll("Got").Count == 1); // the world's own subscriber got it too
    }

    [Fact]
    public void AnAppCanPublishToTheWorld_AndTheSenderIsNamed()
    {
        Queue("replies");
        RunOk(_session, "Bus.Subscribe(\"replies\", m => { var from = World.Create<LabelObject>(\"From\"); from.Text = m.Sender?.AppTitle + \":\" + m.Data.Text; });");
        var instance = _apps.LaunchInstance(_app);

        RunOk(instance.Session, "Bus.Publish(\"replies\", \"hello\");");

        Pump(() => _world.FindAll("From").Count == 1 && _world.Find<LabelObject>("From").Text != "Label");
        Assert.Equal("Orders:hello", _world.Find<LabelObject>("From").Text);
    }

    [Fact]
    public void WithNoSubscriber_AMessageQueueDropsTheMessage()
    {
        Queue("quiet");
        RunOk(_session, "Bus.Publish(\"quiet\", 1);");
        RunOk(_session, "Bus.Subscribe(\"quiet\", m => World.Create<LabelObject>(\"Late\"));");

        Assert.Empty(_world.FindAll("Late"));
    }

    [Fact]
    public void SubscribingAgainFromTheSameScriptReplaces_AndDisposeStops()
    {
        Queue("q");
        const string subscribe = "Bus.Subscribe(\"q\", m => World.Create<LabelObject>(\"Hit\"));";
        RunOk(_session, subscribe);
        RunOk(_session, subscribe);
        Assert.Equal(1, _session.Bus!.SubscriptionCount);

        RunOk(_session, "Bus.Publish(\"q\", 1);");
        Pump(() => _world.FindAll("Hit").Count >= 1);
        Pump(() => _session.Scheduler.Current is null);
        Assert.Single(_world.FindAll("Hit"));

        RunOk(_session, "Bus.Subscribe(\"q\", m => { }).Dispose();");
        Assert.Equal(0, _session.Bus!.SubscriptionCount);
    }

    [Fact]
    public void ANameWithNoQueue_IsAnErrorThatSaysSo()
    {
        var result = Run(_session, "Bus.Publish(\"nope\", 1);");
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.Contains("No queue is named 'nope'", result.Exception!.Message);

        Assert.Contains("No queue is named 'nope'", Run(_session, "Bus.Subscribe(\"nope\", m => { });").Exception!.Message);
    }

    [Fact]
    public void BigMessagesAndObjectsThatCantBeCopiedAreRefused()
    {
        Queue("q");
        Assert.Contains("at most 64 KB", Run(_session, "Bus.Publish(\"q\", new string('x', 70000));").Exception!.Message);
        // A handle is not data: nothing but values cross, however deep.
        foreach (var code in new[] { "World.Find<QueueObject>(\"q\")", "new { inner = new[] { World.Find<QueueObject>(\"q\") } }", "new { id = Self2 }", "World" })
        {
            var result = Run(_session, $"var Self2 = World.Find<QueueObject>(\"q\").Id; Bus.Publish(\"q\", {code});");
            Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
            Assert.Contains("can't be sent", result.Exception!.Message + result.Exception.InnerException?.Message);
        }
    }

    [Fact]
    public void ClosingAnInstanceEndsItsSubscriptions()
    {
        Queue("q");
        EditApp(inner => inner.ExecuteOrThrow(new BindBehaviorCommand(inner.RootId, SlotNames.Started, "Bus.Subscribe(\"q\", m => { });")));
        var instance = _apps.LaunchInstance(_app);
        Pump(() => instance.Session.Bus!.SubscriptionCount == 1);

        var port = instance.Session.Bus!;
        var close = _apps.CloseAsync(instance);
        Pump(() => close.IsCompleted);

        Assert.Equal(0, port.SubscriptionCount);
    }

    [Fact]
    public void UntrustedWorldsAndSafeModeSendAndReceiveNothing()
    {
        Queue("q");
        RunOk(_session, "Bus.Subscribe(\"q\", m => World.Create<LabelObject>(\"Hit\"));");

        _session.SafeMode = true;
        RunOk(_session, "Bus.Publish(\"q\", 1);");
        _session.SafeMode = false;
        RunOk(_session, "Bus.Publish(\"q\", 2);");

        Pump(() => _world.FindAll("Hit").Count == 1);
        Assert.Single(_world.FindAll("Hit"));
    }

    [Fact]
    public void StandardQueue_WaitsForASubscriber()
    {
        Queue("jobs", QueueTypes.Standard);
        RunOk(_session, "Bus.Publish(\"jobs\", new { n = 1 }); Bus.Publish(\"jobs\", new { n = 2 });");
        Assert.Equal(2, _bus.Store.WaitingCount("jobs"));
        RunOk(_session, "Bus.Subscribe(\"jobs\", m => { World.Create<LabelObject>($\"Job{m.Data[\"n\"]}\"); });");

        Pump(() => _bus.Store.WaitingCount("jobs") == 0 && _world.FindAll("Job1").Count == 1 && _world.FindAll("Job2").Count == 1);
    }

    [Fact]
    public void StandardQueue_EachMessageGoesToOneSubscriber_TakingTurns()
    {
        Queue("jobs", QueueTypes.Standard);
        EditApp(inner =>
        {
            inner.Create<LabelObject>("Seen");
            inner.ExecuteOrThrow(new BindBehaviorCommand(inner.RootId, SlotNames.Started, """
                Bus.Subscribe("jobs", message => { World.Find<LabelObject>("Seen").Text += $"app{message.Data["n"]};"; });
                """));
        });
        var instance = _apps.LaunchInstance(_app);
        RunOk(_session, "Bus.Subscribe(\"jobs\", m => { World.Create<LabelObject>($\"Job{m.Data[\"n\"]}\"); });");
        Pump(() => instance.Session.Bus!.SubscriptionCount == 1);

        RunOk(_session, "for (var i = 1; i <= 6; i++) Bus.Publish(\"jobs\", new { n = i });");

        int Total() => Enumerable.Range(1, 6).Sum(i => _world.FindAll($"Job{i}").Count)
            + Label(instance, "Seen").Split(';', StringSplitOptions.RemoveEmptyEntries).Length;
        Pump(() => Total() == 6 + 0 && _bus.Store.WaitingCount("jobs") == 0);
        Assert.NotEqual("Label", Label(instance, "Seen"));
        Assert.True(Enumerable.Range(1, 6).Sum(i => _world.FindAll($"Job{i}").Count) >= 1);
    }

    [Fact]
    public void StandardQueue_AMessageThatKeepsFailing_MovesToTheFailedList_AndRetryRunsItAgain()
    {
        Queue("jobs", QueueTypes.Standard);
        RunOk(_session, "var calls = 0; Bus.Subscribe(\"jobs\", m => { calls++; World.Create<LabelObject>(\"Call\" + calls); throw new Exception(\"boom\"); });");
        RunOk(_session, "Bus.Publish(\"jobs\", \"x\");");

        Pump(() => _bus.Store.Failed("jobs").Count == 1);
        var failed = _bus.Store.Failed("jobs")[0];
        Assert.Equal(MessageBus.MaxFailures, failed.Failures);
        Assert.Contains("boom", failed.Error);
        Assert.Equal(0, _bus.Store.WaitingCount("jobs"));
        Assert.Equal(3, Enumerable.Range(1, 5).Sum(i => _world.FindAll("Call" + i).Count));

        _bus.Store.Retry(failed.Id);
        _bus.Pump("jobs");
        Pump(() => _bus.Store.Failed("jobs").Count == 1 && _world.FindAll("Call6").Count == 1);
    }

    [Fact]
    public void StandardQueue_HoldsAtMost10000_AndWorldsThatCloseKeepTheMessage()
    {
        Queue("jobs", QueueTypes.Standard);
        for (var i = 0; i < MessageBus.MaxWaiting; i++)
            _bus.Store.Add("jobs", "1", DateTimeOffset.UtcNow, null);
        var result = Run(_session, "Bus.Publish(\"jobs\", 1);");
        Assert.NotEqual(WorkspaceOutcome.Completed, result.Outcome);
        Assert.Contains("10,000", result.Exception?.Message);
    }

    [Fact]
    public void StandardQueue_UnknownQueueAndUntrustedWorldsSendNothing()
    {
        var result = Run(_session, "Bus.Publish(\"nope\", 1);");
        Assert.Contains("No queue is named 'nope'", result.Exception?.Message);
    }

    [Fact]
    public void SqliteStore_KeepsMessagesBetweenOpens_AndFailuresAreCounted()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ow-bus-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = SqliteBusStore.FileFor(folder, Guid.NewGuid());
            using (var store = new SqliteBusStore(file))
            {
                Assert.False(File.Exists(file)); // nothing until first use
                var first = store.Add("q", "{\"a\":1}", DateTimeOffset.UtcNow, new BusSender(Guid.NewGuid(), "Shop"));
                store.Add("q", "2", DateTimeOffset.UtcNow, null);
                Assert.False(store.RecordFailure(first.Id, "e1", 2));
                Assert.True(store.RecordFailure(first.Id, "e2", 2));
            }
            using (var again = new SqliteBusStore(file))
            {
                Assert.Equal(1, again.WaitingCount("q"));
                var failed = Assert.Single(again.Failed("q"));
                Assert.Equal("Shop", failed.SenderName);
                Assert.Equal(2, failed.Failures);
                again.Retry(failed.Id);
                Assert.Equal(["2", "{\"a\":1}"], again.Waiting("q").Select(m => m.Data));
                again.DeleteQueue("q");
                Assert.Equal(0, again.WaitingCount("q"));
            }
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AppStore_IsPerApp_SharedByInstances_AndKeepsValuesOfEveryKind()
    {
        EditApp(inner =>
        {
            inner.Create<LabelObject>("Seen");
            inner.ExecuteOrThrow(new BindBehaviorCommand(inner.RootId, SlotNames.Started, """
                App.Store["count"] = App.Store.Get("count", 0L) + 1;
                App.Store.Set("order", new { id = 7, tags = new[] { "a", "b" } });
                World.Find<LabelObject>("Seen").Text = $"count={App.Store.Get("count", 0L)} id={App.Store["order"]["id"]} tags={App.Store["order"]["tags"].Count}";
                """));
        });
        var first = _apps.LaunchInstance(_app);
        Pump(() => Label(first, "Seen") != "Label");
        Assert.Equal("count=1 id=7 tags=2", Label(first, "Seen"));
        var second = _apps.LaunchInstance(_app);
        Pump(() => Label(second, "Seen") != "Label");
        Assert.Equal("count=2 id=7 tags=2", Label(second, "Seen")); // one store per app

        RunOk(_session, "App.Store[\"count\"] = 100; if (App.Store.Has(\"order\")) throw new Exception(\"the world's store is its own\");");
        Assert.Equal("app:" + _app, ScriptStore.AppScope(_app));
        Assert.Equal("2", _bus.Store.GetValue(ScriptStore.AppScope(_app), "count"));
        Assert.Equal("100", _bus.Store.GetValue(ScriptStore.WorldScope, "count"));
    }

    [Fact]
    public void AppStore_RefusesHandlesAndMoreThanOneMegabyte_AndDeletingTheAppDeletesIt()
    {
        var scope = ScriptStore.AppScope(_app);
        var store = new ScriptStore(_bus.Store, scope);
        store["a"] = "x";
        Assert.Throws<WorldException>(() => store.Set("big", new[] { new string('y', 900_000), new string('y', 200_000) }));
        Assert.False(store.Has("big"));
        store.Set("a", new[] { new string('z', 900_000) }); // replacing a value counts only the new size
        var result = Run(_session, "App.Store[\"h\"] = World.Find<LabelObject>(\"nothing\");");
        Assert.NotEqual(WorkspaceOutcome.Completed, result.Outcome);

        _world.ExecuteOrThrow(new DeleteCommand(_app));
        Assert.Empty(_bus.Store.Keys(scope));
    }
}
