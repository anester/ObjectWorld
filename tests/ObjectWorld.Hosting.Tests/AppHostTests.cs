using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 12.3, 12.5 and 12.6: instances, their isolation, limits and cleanup.</summary>
public sealed class AppHostTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly AppHost _apps;
    private readonly ObjectId _app;
    private ObjectId _counter;
    private ObjectId _button;
    private bool _trusted = true;

    public AppHostTests()
    {
        _world = WorldRuntime.CreateNew(_dispatcher);
        _session = new ScriptingSession(_world, Compiler, trusted: true);
        _apps = new AppHost(_world, new AppHostServices(Compiler) { Trusted = () => _trusted, SharedCode = () => _session.SharedCode }, _session.Behaviors.Events);
        _app = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Counter app", InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of("Counter"),
        })).ObjectId!.Value;
        EditApp(inner =>
        {
            _counter = inner.Create<CounterObject>("Count").Id;
            _button = inner.Create<ButtonObject>("Plus").Id;
            inner.ExecuteOrThrow(new BindBehaviorCommand(_button, SlotNames.Click, "World.Find<CounterObject>(\"Count\").Value++;"));
        });
    }

    public void Dispose()
    {
        _apps.Dispose();
        _world.Close();
        _session.Dispose();
    }

    /// <summary>Changes the app's document the way the app editor does: as a world of its own.</summary>
    private void EditApp(Action<WorldRuntime> edit)
    {
        var document = _world.GetSnapshot(_app).App!;
        var inner = WorldRuntime.Restore(document.World, _dispatcher, _world.Types);
        edit(inner);
        _world.ExecuteOrThrow(new SetAppDocumentCommand(_app, document with { World = inner.CaptureSnapshot() }));
    }

    private void Set(string key, WorldValue value) => _world.ExecuteOrThrow(new SetPropertyCommand(_app, key, value));

    private long Count(AppInstance instance) => instance.World.GetSnapshot(_counter).GetProperty(PropertyKeys.Value).AsInt();

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private T Wait<T>(Task<T> task)
    {
        Pump(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private void Click(AppInstance instance) => instance.Session.Behaviors.Raise(_button, SlotNames.Click);

    private WorkspaceResult Run(ScriptingSession session, string code) => Wait(session.Workspace.RunAsync(code, null, _ => { }, default));

    /// <summary>Spec 17 §6 and Spec 12 §6: alerts, pop-ups and questions stay in the island that raised them.</summary>
    [Fact]
    public void Alerts_DoNotCrossBetweenTheWorldAndAnApp()
    {
        var hostPopups = new List<PopupMessage>();
        _world.Alerts.Popup += hostPopups.Add;
        var instance = _apps.LaunchInstance(_app);

        Run(_session, "Alerts.Raise(AlertSeverity.Critical, \"world only\");");
        Run(instance.Session, "Alerts.Raise(AlertSeverity.Critical, \"app only\");");

        Assert.Equal("world only", Assert.Single(_world.Alerts.All).Title);
        Assert.Equal("app only", Assert.Single(instance.World.Alerts.All).Title);
        Assert.Equal("world only", Assert.Single(hostPopups).Title);
    }

    /// <summary>Spec 17 and Spec 12 §6: a binding in an app reads the app's own objects, never the world's, and the other way round.</summary>
    [Fact]
    public void Bindings_DoNotCrossBetweenTheWorldAndAnApp()
    {
        var hostSource = _world.Create<LabelObject>("HostOnly");
        hostSource.Text = "host secret";
        var hostReader = _world.Create<LabelObject>("HostReader");
        ObjectId reader = default, local = default;
        EditApp(inner =>
        {
            var label = inner.Create<LabelObject>("Reader");
            var own = inner.Create<LabelObject>("AppOnly");
            own.Text = "app value";
            label.Bind("text", "{HostOnly.text}");
            var second = inner.Create<LabelObject>("Local");
            second.Bind("text", "{AppOnly.text}");
            (reader, local) = (label.Id, second.Id);
        });
        hostReader.Bind("text", "{AppOnly.text}");

        var instance = _apps.LaunchInstance(_app);
        string InApp(ObjectId id) => instance.World.GetSnapshot(id).GetProperty(PropertyKeys.Text).AsString();
        Pump(() => InApp(local) == "app value" && !instance.Session.Bindings.Busy && !_session.Bindings.Busy);

        Assert.Equal("Label", InApp(reader));
        Assert.NotNull(instance.Session.Bindings.ErrorFor(reader, "text"));
        Assert.Equal("Label", hostReader.Text);
        Assert.NotNull(_session.Bindings.ErrorFor(hostReader.Id, "text"));
    }

    /// <summary>Spec 13 §5: instances use the world's code, which only acts on what they pass it.</summary>
    [Fact]
    public void Instances_UseTheWorldsSharedCode_OnTheirOwnObjects()
    {
        _world.Create<CounterObject>("Count");
        _world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Counting", """
            public static class Counting
            {
                public static void Add(ObjectWorld.Core.Runtime.IWorldRuntime world, long n) => world.Find<CounterObject>("Count").Value += n;
            }
            """)]));
        var instance = _apps.LaunchInstance(_app);

        var result = Run(instance.Session, "Counting.Add(World, 5);");

        Assert.Equal(WorkspaceOutcome.Completed, result.Outcome);
        Assert.Equal(5, Count(instance));
        Assert.Equal(0, _world.Find<CounterObject>("Count").Value);

        // An edit in the world reaches running instances.
        _world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Counting", "public static class Counting { public const int Version = 2; }")]));
        Assert.Equal(2, Run(instance.Session, "Counting.Version").ReturnValue);
    }

    /// <summary>Spec 13 §4: variables don't cross the island boundary.</summary>
    [Fact]
    public void EachInstance_HasItsOwnVariables_AndCantSeeTheWorlds()
    {
        _world.Create<VariableObject>("Mine").Value = "world";
        _world.Create<VariableObject>("HostOnly").Value = "secret";
        EditApp(inner => inner.Create<VariableObject>("Mine").Value = "app");
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);

        Assert.Equal(WorkspaceOutcome.Completed, Run(first.Session, "Vars[\"Mine\"].Value = \"first\";").Outcome);

        Assert.Equal("first", Run(first.Session, "Vars[\"Mine\"].Text").ReturnValue);
        Assert.Equal("app", Run(second.Session, "Vars[\"Mine\"].Text").ReturnValue);
        Assert.Equal("world", Run(_session, "Vars[\"Mine\"].Text").ReturnValue);
        Assert.Equal(WorkspaceOutcome.Threw, Run(first.Session, "Vars[\"HostOnly\"].Text").Outcome);
    }

    [Fact]
    public void AnAppWithItsOwnCode_UsesThatInsteadOfTheWorlds()
    {
        _world.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Where", "public static class Where { public const string Name = \"world\"; }")]));
        EditApp(inner => inner.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Where", "public static class Where { public const string Name = \"app\"; }")])));

        var instance = _apps.LaunchInstance(_app);

        Assert.Equal("app", Run(instance.Session, "Where.Name").ReturnValue);
        Assert.Equal("world", Run(_session, "Where.Name").ReturnValue);
    }

    [Fact]
    public void EachInstance_IsItsOwnWorld_AndCountsOnItsOwn()
    {
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);

        Assert.Equal([first, second], _apps.All);
        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(_world.WorldId, first.World.WorldId);
        Assert.NotSame(first.World, second.World);
        Assert.NotSame(first.Session, second.Session);
        Assert.Equal("Counter", first.Title);

        Click(first);
        Click(first);
        Pump(() => Count(first) == 2);
        Assert.Equal(0, Count(second));
        Assert.Equal(0, _world.GetSnapshot(_app).App!.World.Objects[_counter].GetProperty(PropertyKeys.Value).AsInt());
    }

    // ---- Isolation (§6) ----

    [Fact]
    public void AnInstance_CannotFindOrAddressHostObjects()
    {
        var hostLabel = _world.Create<LabelObject>("Host secret");
        var instance = _apps.LaunchInstance(_app);

        Assert.Null(instance.World.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.Name == "Host secret"));
        var findAll = Run(instance.Session, "World.FindAll(\"Host secret\").Count");
        Assert.Equal("0", findAll.ReturnValue?.ToString());
        Assert.Equal(WorkspaceOutcome.Threw, Run(instance.Session, "World.Find(\"Host secret\")").Outcome);

        // Forged IDs, as a handle and as a command.
        Assert.ThrowsAny<WorldException>(() => instance.World.Get(hostLabel.Id).Name);
        var forged = instance.World.Execute(new SetPropertyCommand(hostLabel.Id, PropertyKeys.Text, WorldValue.Of("hacked")));
        Assert.False(forged.Succeeded);
        var script = Run(instance.Session, $"World.Get<LabelObject>(ObjectId.Parse(\"{hostLabel.Id}\")).Text = \"hacked\";");
        Assert.Equal(WorkspaceOutcome.Threw, script.Outcome);
        Assert.NotEqual("hacked", hostLabel.Text);

        // Nor can it point at one.
        var reference = instance.World.Execute(new SetReferenceCommand(_button, "peer", hostLabel.Id));
        Assert.False(reference.Succeeded);
    }

    [Fact]
    public void EveryHandleAnInstanceHandsOut_BelongsToItsOwnWorld()
    {
        _world.Create<LabelObject>("Count"); // a host object with the same name as one in the app
        var instance = _apps.LaunchInstance(_app);
        var own = instance.World.CaptureSnapshot().Objects.Keys;

        Assert.All(own, id => Assert.Equal(instance.World.GetSnapshot(id).Id, instance.World.Get(id).Id));
        Assert.IsType<CounterObject>(instance.World.Find("Count"));
        Assert.Equal(_counter, instance.World.Find("Count")!.Id);
        Assert.Null(instance.World.AppLauncher); // no launching from inside
    }

    [Fact]
    public void ClosingOneInstance_LeavesTheOthersAndTheHostAlone()
    {
        var hostObjects = _world.CaptureSnapshot().Objects.Count;
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);

        _apps.Close(first);

        Assert.True(first.IsClosed);
        Assert.True(first.World.IsClosed);
        Assert.Equal([second], _apps.All);
        Assert.False(_world.IsClosed);
        Assert.Equal(hostObjects, _world.CaptureSnapshot().Objects.Count);
        Click(second);
        Pump(() => Count(second) == 1);
    }

    [Fact]
    public void AFailingOrRunawayScript_StaysInItsInstance()
    {
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);
        // A behavior that triggers itself forever, and one that throws.
        var text = first.World.Create<TextBoxObject>("Loop");
        first.World.ExecuteOrThrow(new BindBehaviorCommand(text.Id, SlotNames.Changed, "((TextBoxObject)Self).Text += \"x\";"));
        first.World.ExecuteOrThrow(new BindBehaviorCommand(_button, SlotNames.Click, "throw new System.InvalidOperationException(\"boom\");"));
        Click(first);
        first.Session.Behaviors.Raise(text.Id, SlotNames.Changed);

        Click(second);
        Pump(() => Count(second) == 1);
        Pump(() => first.World.Diagnostics.Entries.Any(e => e.Message.Contains("boom") || e.ExceptionSummary?.Contains("boom") == true));
        Assert.DoesNotContain(_world.Diagnostics.Entries, e => e.Message.Contains("boom"));
        Assert.False(_world.IsClosed);
    }

    [Fact]
    public void TheAppGlobal_IsTheInstancesOwn_AndOnlyThereInsideApps()
    {
        var first = _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);
        var titled = 0;
        first.TitleChanged += (_, _) => titled++;
        string? requested = null;
        first.WindowStateRequested += (_, state) => requested = state;

        Assert.Equal(first.Id.ToString(), Run(first.Session, "App.InstanceId").ReturnValue?.ToString());
        Run(first.Session, "App.Title = \"Mine\"; App.Maximize();");

        Pump(() => titled == 1 && requested == WindowStates.Maximized);
        Assert.Equal("Mine", first.Title);
        Assert.Equal("Counter", second.Title);

        Run(second.Session, "App.Close();");
        Pump(() => second.IsClosed);
        Assert.False(first.IsClosed);

        Assert.Equal("False", Run(_session, "App.IsAvailable").ReturnValue?.ToString());
        Assert.Equal(WorkspaceOutcome.Threw, Run(_session, "App.Close();").Outcome);
    }

    [Fact]
    public void Instances_ReadTheHostsSecrets()
    {
        var secrets = new InMemorySecretStore();
        secrets.Set("db", "hunter2");
        using var apps = new AppHost(_world, new AppHostServices(Compiler) { Secrets = secrets }, _session.Behaviors.Events);
        var instance = apps.LaunchInstance(_app);

        Assert.Equal("True", Run(instance.Session, "Secrets.Get(\"db\") == \"hunter2\"").ReturnValue?.ToString());
    }

    // ---- Host side (§2) ----

    [Fact]
    public void HostScripts_CanLaunchListAndClose_AndHearAboutIt()
    {
        var log = _world.Create<LabelObject>("Log");
        _world.ExecuteOrThrow(new BindBehaviorCommand(_app, SlotNames.Launched,
            "World.Find<LabelObject>(\"Log\").Text = $\"launched {Event.Data}\";"));

        var launch = Run(_session, "var info = World.Find<AppObject>(\"Counter app\").Launch(); info.Title");

        Assert.Equal("Counter", launch.ReturnValue?.ToString());
        Assert.Single(_apps.All);
        Pump(() => log.Text.StartsWith("launched", StringComparison.Ordinal));
        Assert.Contains(_apps.All[0].Id.ToString("D"), log.Text);

        var count = Run(_session, "World.Find<AppObject>(\"Counter app\").Instances.Count");
        Assert.Equal("1", count.ReturnValue?.ToString());
        Run(_session, "World.Find<AppObject>(\"Counter app\").CloseAll();");
        Pump(() => _apps.All.Count == 0);
    }

    // ---- Limits (§7) ----

    [Fact]
    public void MaxInstances_AndSingleInstance_AreKept()
    {
        Set(PropertyKeys.MaxInstances, WorldValue.Of(2L));
        _apps.LaunchInstance(_app);
        var second = _apps.LaunchInstance(_app);
        var error = Assert.Throws<WorldException>(() => _apps.LaunchInstance(_app));
        Assert.Equal("Counter is already open 2 times.", error.Message);

        Set(PropertyKeys.SingleInstance, WorldValue.Of(true));
        AppInstance? activated = null;
        _apps.ActivationRequested += (_, i) => activated = i;
        Assert.Same(second, _apps.LaunchInstance(_app));
        Assert.Same(second, activated);
        Assert.Equal(2, _apps.All.Count);
    }

    [Fact]
    public void AtMost32Instances_PerHostWorld()
    {
        var apps = new List<ObjectId> { _app };
        apps.AddRange(Enumerable.Range(0, 2).Select(i => _world.Create<AppObject>($"Other {i}").Id));
        foreach (var id in apps)
            _world.ExecuteOrThrow(new SetPropertyCommand(id, PropertyKeys.MaxInstances, WorldValue.Of(16L)));
        for (var i = 0; i < AppHost.MaxTotalInstances; i++)
            _apps.LaunchInstance(apps[i / 16]);

        Assert.Throws<WorldException>(() => _apps.LaunchInstance(apps[2]));
    }

    // ---- Edits, closing, trust ----

    [Fact]
    public void EditsDontChangeRunningInstances_UntilTheyAreRestarted()
    {
        var old = _apps.LaunchInstance(_app);
        Assert.Empty(_apps.Outdated(_app));

        ObjectId added = default;
        EditApp(inner => added = inner.Create<LabelObject>("New").Id);

        Assert.False(old.World.Contains(added));
        Assert.Equal([old], _apps.Outdated(_app));

        _apps.RestartOutdated(_app);

        Assert.True(old.IsClosed);
        Assert.True(Assert.Single(_apps.All).World.Contains(added));
        Assert.Empty(_apps.Outdated(_app));
    }

    [Fact]
    public void Closing_CanBeCancelledByTheApp()
    {
        EditApp(inner => inner.ExecuteOrThrow(new BindBehaviorCommand(inner.RootId, SlotNames.Closing,
            "Event.Cancel = World.Find<CounterObject>(\"Count\").Value > 0;")));
        var busy = _apps.LaunchInstance(_app);
        var idle = _apps.LaunchInstance(_app);
        Click(busy);
        Pump(() => Count(busy) == 1);

        Assert.False(Wait(_apps.CloseAsync(busy)));
        Assert.True(Wait(_apps.CloseAsync(idle)));
        Assert.Equal([busy], _apps.All);
    }

    [Fact]
    public void ClosingTheHost_ClosesEveryInstanceWithoutAsking()
    {
        EditApp(inner => inner.ExecuteOrThrow(new BindBehaviorCommand(inner.RootId, SlotNames.Closing, "Event.Cancel = true;")));
        var instances = new[] { _apps.LaunchInstance(_app), _apps.LaunchInstance(_app) };

        _apps.Dispose();

        Assert.Empty(_apps.All);
        Assert.All(instances, i =>
        {
            Assert.True(i.World.IsClosed);
            Assert.Null(i.Session.Scheduler.Current);
        });
        Assert.Null(_world.AppLauncher);
    }

    [Fact]
    public void DeletingTheApp_ClosesItsInstances()
    {
        var instance = _apps.LaunchInstance(_app);
        _world.ExecuteOrThrow(new DeleteCommand(_app));
        Pump(() => instance.IsClosed);
        Assert.Empty(_apps.All);
    }

    [Fact]
    public void Instances_FollowTheHostsTrust()
    {
        _trusted = false;
        var instance = _apps.LaunchInstance(_app);
        Assert.False(instance.Session.BehaviorsActive);

        _trusted = true;
        _apps.ApplyPolicy();

        Assert.True(instance.Session.BehaviorsActive);
        Click(instance);
        Pump(() => Count(instance) == 1);
    }
}
