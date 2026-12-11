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
}
