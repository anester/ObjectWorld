using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 34 §4: documents as data: scripts, bindings, tables as a source, and the island.</summary>
public sealed class DocumentScriptTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") is { Length: > 0 } ? 90 : 30);

    private sealed class NullSink : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly ObjectRuntimeManager _manager;
    private readonly ObjectId _notes;
    private readonly ObjectId _orders;

    public DocumentScriptTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _session = new ScriptingSession(_world, Compiler, trusted: true);
        _manager = new ObjectRuntimeManager(_world, catalog, new NullSink(), new ExtensionServices(_world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        _notes = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Document, "Notes")).ObjectId!.Value;
        _orders = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Document, "Orders")).ObjectId!.Value;
        _world.ExecuteOrThrow(new SetPropertiesCommand(_orders, new Dictionary<string, WorldValue>
        {
            ["kind"] = WorldValue.Of("table"),
            ["columns"] = WorldValue.Of("name:text\nqty:number\nopen:bool\nsize:choice:S|M|L"),
        }));
    }

    public void Dispose()
    {
        _world.Close();
        _session.Dispose();
        GC.KeepAlive(_manager);
    }

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, Timeout), "Timed out.");

    private object? Eval(string code, ScriptingSession? session = null)
    {
        var task = (session ?? _session).Workspace.RunAsync(code, null, _ => { }, default);
        Pump(() => task.IsCompleted);
        var result = task.GetAwaiter().GetResult();
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Exception?.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    private string Failure(string code, ScriptingSession? session = null)
    {
        var task = (session ?? _session).Workspace.RunAsync(code, null, _ => { }, default);
        Pump(() => task.IsCompleted);
        var result = task.GetAwaiter().GetResult();
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        return result.Exception!.Message;
    }

    [Fact]
    public void ScriptsReadAndWriteText_AndABoundLabelFollows()
    {
        var label = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Shown")).ObjectId!.Value;
        _world.ExecuteOrThrow(new SetBindingCommand(label, PropertyKeys.Text, "Notes say: {doc:Notes.content}"));

        Eval("Docs.Set(\"Notes\", \"hello\")");

        Assert.Equal("hello", Eval("Docs.Get(\"Notes\")"));
        Pump(() => _world.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString() == "Notes say: hello");
        Eval("Docs.Set(\"Notes\", \"changed\")");
        Pump(() => _world.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString() == "Notes say: changed");
    }

    [Fact]
    public void Tables_AddUpdateFindRemove_WithTypesChecked()
    {
        Eval("""
            var t = Docs.Table("Orders");
            t.Add(new { name = "bolt", qty = 10, open = true, size = "S" });
            t.Add(new { name = "nut", qty = 2.5, open = false, size = "M" });
            """);
        Assert.Equal(2, Convert.ToInt32(Eval("Docs.Table(\"Orders\").Count")));
        Assert.Equal(10.0, Eval("Docs.Table(\"Orders\").Find(new { name = \"bolt\" })[0][\"qty\"]"));
        Assert.Equal(1, Convert.ToInt32(Eval("Docs.Table(\"Orders\").Update(new { name = \"nut\" }, new { qty = 3 })")));
        Assert.Equal(3.0, Eval("Docs.Table(\"Orders\").Find(new { name = \"nut\" })[0][\"qty\"]"));
        Assert.Contains("isn't a number", Failure("Docs.Table(\"Orders\").Add(new { qty = \"lots\" })"));
        Assert.Contains("one of", Failure("Docs.Table(\"Orders\").Add(new { size = \"XL\" })"));
        Assert.Contains("no column", Failure("Docs.Table(\"Orders\").Add(new { nothing = 1 })"));
        Assert.Equal(1, Convert.ToInt32(Eval("Docs.Table(\"Orders\").Remove(new { name = \"bolt\" })")));
        Assert.Equal(1, Convert.ToInt32(Eval("Docs.Table(\"Orders\").Count")));
        Assert.Contains("is a table", Failure("Docs.Set(\"Orders\", \"x\")"));
        Assert.Contains("There is no document", Failure("Docs.Get(\"Missing\")"));
    }

    [Fact]
    public void AnUntrustedWorld_RefusesWrites_ButReads()
    {
        Eval("Docs.Set(\"Notes\", \"kept\")");
        _session.Trusted = false;

        Assert.Contains("trusted", Failure("Docs.Set(\"Notes\", \"no\")"));
        Assert.Equal("kept", Eval("Docs.Get(\"Notes\")"));
    }

    [Fact]
    public void Limits_AreEnforced_ThroughScripts()
    {
        Eval("Docs.Set(\"Notes\", \"small\")");

        Assert.Contains("2 MB", Failure("Docs.Set(\"Notes\", new string('x', 2 * 1024 * 1024 + 1))"));
        Assert.Equal("small", Eval("Docs.Get(\"Notes\")"));
    }

    [Fact]
    public void ATableDocument_IsADataSource_ThatRefreshes()
    {
        _world.ExecuteOrThrow(new SetPropertiesCommand(_orders, new Dictionary<string, WorldValue> { ["content"] = WorldValue.Of("bolt,10,true,S\n") }));
        var source = _world.GetRuntime<IDataSource>(_orders);
        var changes = 0;
        source.ResultChanged += (_, _) => Interlocked.Increment(ref changes);

        Assert.Equal(["name", "qty", "open", "size"], source.Current!.Columns.Select(c => c.Name));
        Assert.Equal([ValueKind.String, ValueKind.Double, ValueKind.Bool, ValueKind.String], source.Current.Columns.Select(c => c.Kind));
        Assert.Equal(1, source.Current.RowCount);
        Assert.Equal(10.0, source.Current.GetValue(0, 1).AsDouble());

        Eval("Docs.Table(\"Orders\").Add(new { name = \"nut\", qty = 2 })");

        Assert.Equal(2, source.Current!.RowCount);
        Assert.Equal(1, Volatile.Read(ref changes)); // one edit, one refresh
        Assert.Equal(0, _world.GetRuntime<IDataSource>(_notes).Current!.RowCount); // a text document has no rows
    }

    [Fact]
    public void AnApp_CannotReachTheHostsDocuments()
    {
        Eval("Docs.Set(\"Notes\", \"host only\")");
        var appWorld = WorldRuntime.CreateNew(new ManualDispatcher());
        using var appSession = new ScriptingSession(appWorld, Compiler, trusted: true);

        Assert.Contains("There is no document named 'Notes'", Failure("Docs.Get(\"Notes\")", appSession));
        appWorld.Close();
    }
}
