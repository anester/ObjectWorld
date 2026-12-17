using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 29 §2, §3 and §6 from the script side: the State global, scopes, trust, secrets and the island.</summary>
public sealed class StateScriptTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private const string SecretValue = "Server=db;Password=Hunter2-Very-Secret";

    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly SqliteWorldState _state = new(null); // in memory
    private readonly MessageBus _bus;
    private readonly AppHost _apps;
    private readonly ObjectId _app;

    public StateScriptTests()
    {
        var secrets = new InMemorySecretStore();
        secrets.Set("orders-db", SecretValue);
        _world = WorldRuntime.CreateNew(_dispatcher);
        _session = new ScriptingSession(_world, Compiler, trusted: true, secrets: secrets) { State = _state };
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
        _state.Dispose();
    }

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private WorkspaceResult Run(ScriptingSession session, string code)
    {
        var task = session.Workspace.RunAsync(code, null, _ => { }, default);
        Pump(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    private object? Eval(string code, ScriptingSession? session = null)
    {
        var result = Run(session ?? _session, code);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Exception?.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    private string Failure(string code, ScriptingSession? session = null)
    {
        var result = Run(session ?? _session, code);
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        return result.Exception!.Message;
    }

    [Fact]
    public void ValuesOfEveryKind_RoundTrip_AndKeysFilterByPrefix()
    {
        Eval("""
            State.Set("text", "hello"); State.Set("n", 7); State.Set("pi", 3.5); State.Set("yes", true);
            State.Set("list", new[] { 1, 2, 3 }); State.Set("rec", new { a = 1, b = "x" });
            """);
        Assert.Equal("hello", Eval("State.Get(\"text\", \"\")"));
        Assert.Equal(7, Convert.ToInt32(Eval("State.Get(\"n\", 0)")));
        Assert.Equal(3.5, Eval("State.Get(\"pi\", 0.0)"));
        Assert.Equal(true, Eval("State.Get(\"yes\", false)"));
        Assert.Equal(3L, Convert.ToInt64(Eval("State[\"list\"].Count")));
        Assert.Equal("x", Eval("State[\"rec\"][\"b\"].Text"));
        Assert.Equal("fallback", Eval("State.Get(\"missing\", \"fallback\")"));
        Assert.Equal(false, Eval("State.Has(\"missing\")"));
        Assert.Equal("list,n", Eval("string.Join(\",\", State.Keys(\"l\").Concat(State.Keys(\"n\")))"));
        Assert.Equal(true, Eval("State.Remove(\"n\")"));
        Assert.Equal(false, Eval("State.Has(\"n\")"));
    }

    [Fact]
    public void TheAppKeySpace_IsNotReachableFromScripts()
    {
        _state.SetValue("app:explorer", "view", "{}");
        _state.SetValue("app:explorer", "collapsed", "[]");

        Assert.Equal(false, Eval("State.Has(\"view\")"));
        Assert.Equal(false, Eval("State.Shared.Has(\"view\")"));
        Assert.Equal(0, Convert.ToInt32(Eval("State.Keys().Count + State.Shared.Keys().Count")));
        Assert.Equal(false, Eval("State.Remove(\"view\")"));
        Assert.Equal("{}", _state.GetValue("app:explorer", "view"));
    }

    [Fact]
    public void ObjectsKeepTheirOwnKeys_AndSharedIsWorldWide()
    {
        var a = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "A")).ObjectId!.Value;
        var b = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "B")).ObjectId!.Value;
        foreach (var id in new[] { a, b })
            _world.ExecuteOrThrow(new BindBehaviorCommand(id, SlotNames.Click, """
                State.Set("clicks", State.Get("clicks", 0) + 1);
                State.Shared.Set("total", State.Shared.Get("total", 0) + 1);
                """));
        var events = _session.Behaviors;
        events.Raise(a, SlotNames.Click);
        events.Raise(a, SlotNames.Click);
        events.Raise(b, SlotNames.Click);
        Pump(() => _state.GetValue(ScriptState.SharedScope, "total") == "3");

        Assert.Equal("2", _state.GetValue(ScriptState.ObjectScope(a), "clicks"));
        Assert.Equal("1", _state.GetValue(ScriptState.ObjectScope(b), "clicks"));
        Assert.Equal(0, Convert.ToInt32(Eval("State.Get(\"clicks\", 0)"))); // the workspace has its own keys
        Assert.Equal(3, Convert.ToInt32(Eval("State.Shared.Get(\"total\", 0)")));
    }

    [Fact]
    public void Tables_FromScripts_InsertQueryUpdateDelete()
    {
        Eval("""
            var orders = State.Table("orders");
            orders.Insert(new { customer = "Ann", total = 12.5, paid = true });
            orders.Insert(new { customer = "Bo", total = 40, paid = false });
            """);
        Assert.Equal("Bo", Eval("State.Table(\"orders\").Query(\"where total > @min order by total desc\", new { min = 20 })[0][\"customer\"]"));
        Assert.Equal(1, Convert.ToInt32(Eval("State.Table(\"orders\").Update(new { customer = \"Ann\" }, new { total = 15 })")));
        Assert.Equal(15L, Convert.ToInt64(Eval("State.Table(\"orders\").Query(\"where customer = @c\", new { c = \"Ann\" })[0][\"total\"]")));
        Assert.Equal(1, Convert.ToInt32(Eval("State.Table(\"orders\").Delete(new { customer = \"Bo\" })")));
        Assert.Equal(1L, Convert.ToInt64(Eval("State.Table(\"orders\").Count()")));
    }

    [Fact]
    public void BadTableNamesAndClauses_AreRefused_WithAClearMessage()
    {
        Assert.Contains("table name", Failure("State.Table(\"a b\")"));
        Assert.Contains("table name", Failure("State.Table(\"x; drop table kv\")"));
        Eval("State.Table(\"t\").Insert(new { a = 1 }); State.Set(\"keep\", 1);");
        Assert.Contains("only use where", Failure("State.Table(\"t\").Query(\"where a in (select value from kv)\")"));
        Assert.Contains("quotes", Failure("State.Table(\"t\").Query(\"where a = 'x'\")"));
        Assert.Contains("column name", Failure("State.Table(\"t\").Insert(new Dictionary<string, object?> { [\"a b\"] = 1 })"));
        Assert.Equal(1, Convert.ToInt32(Eval("State.Get(\"keep\", 0)")));
    }

    [Fact]
    public void AnUntrustedWorld_GetsAClearRefusal_ForReadsAndWrites()
    {
        Eval("State.Set(\"k\", 1);");
        _session.Trusted = false;
        Assert.Contains("only available to scripts in a trusted world", Failure("State.Get(\"k\", 0)"));
        Assert.Contains("only available to scripts in a trusted world", Failure("State.Set(\"k\", 2)"));
        Assert.Contains("only available to scripts in a trusted world", Failure("State.Table(\"t\")"));
        Assert.Equal("1", _state.GetValue(ScriptState.WorkspaceScope, "k"));
    }

    [Fact]
    public void Secrets_AreRefused_InValuesAndTableCells()
    {
        Assert.Contains("secret", Failure("State.Set(\"k\", Secrets.Get(\"orders-db\"))"));
        Assert.Contains("secret", Failure("State.Set(\"k\", new { inner = new[] { Secrets.Get(\"orders-db\") } })"));
        Assert.Contains("secret", Failure("State.Table(\"t\").Insert(new { s = Secrets.Get(\"orders-db\") })"));
        Assert.Null(_state.GetValue(ScriptState.WorkspaceScope, "k"));
        Eval("State.Set(\"k\", \"an ordinary value\");");
    }

    [Fact]
    public void AValueOverOneMegabyte_IsRefused_AndTheOldValueStays()
    {
        Eval("State.Set(\"k\", \"small\");");
        Assert.Contains("at most 1 MB", Failure("State.Set(\"k\", new[] { new string('x', 900_000), new string('y', 200_000) })"));
        Assert.Equal("small", Eval("State.Get(\"k\", \"\")"));
    }

    [Fact]
    public void StateDoesNotCrossTheIsland_AppsHaveNoStateAndSeeNoneOfTheWorlds()
    {
        Eval("State.Set(\"k\", \"world only\"); State.Shared.Set(\"k\", \"world only\");");
        var instance = _apps.LaunchInstance(_app);

        Assert.Null(instance.Session.State);
        Assert.Contains("not to apps", Failure("State.Get(\"k\", \"\")", instance.Session));
        Assert.Contains("not to apps", Failure("State.Shared.Get(\"k\", \"\")", instance.Session));
        Assert.Contains("not to apps", Failure("State.Table(\"t\")", instance.Session));
        // An app's own storage is App.Store, a different thing.
        Eval("App.Store[\"k\"] = \"app only\";", instance.Session);
        Assert.Equal("world only", Eval("State.Get(\"k\", \"\")"));
    }

    [Fact]
    public void WithNoStateAtAll_ScriptsSaySo()
    {
        var world = WorldRuntime.CreateNew(_dispatcher);
        using var bare = new ScriptingSession(world, Compiler, trusted: true);
        Assert.Contains("not to apps", Failure("State.Set(\"k\", 1)", bare));
        world.Close();
    }
}
