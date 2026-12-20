using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 32 §2: the State table data source.</summary>
public sealed class StateTableTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(CI ? 60 : 20);
    private static bool CI => Environment.GetEnvironmentVariable("CI") is { Length: > 0 };

    private sealed class NullSink : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    private readonly SqliteWorldState _state = new(null);
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _manager;
    private readonly ObjectId _table;
    private bool _trusted = true;

    public StateTableTests()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        _world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        var services = new ExtensionServices(_world.Diagnostics, TimeProvider.System, new InMemorySecretStore())
        {
            StateProvider = () => _state,
            Trusted = () => _trusted,
        };
        _manager = new ObjectRuntimeManager(_world, catalog, new NullSink(), services);
        _table = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.StateTable, "Orders")).ObjectId!.Value;
    }

    public void Dispose()
    {
        _world.Close();
        _state.Dispose();
    }

    private void SetProps(params (string Key, WorldValue Value)[] values) =>
        _world.ExecuteOrThrow(new SetPropertiesCommand(_table, values.ToDictionary(v => v.Key, v => v.Value)));

    private StateTableRuntime Runtime => _world.GetRuntime<StateTableRuntime>(_table);

    private static void WaitFor(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "Timed out.");
            Thread.Sleep(10);
        }
    }

    private int Rows => Runtime.Current?.RowCount ?? -1;

    [Fact]
    public void ShowsTheTable_AndFollowsWrites()
    {
        _state.Insert("orders", new Dictionary<string, object?> { ["customer"] = "Ann", ["total"] = 12L });
        SetProps(("table", WorldValue.Of("orders")));
        WaitFor(() => Rows == 1);

        _state.Insert("orders", new Dictionary<string, object?> { ["customer"] = "Bo", ["total"] = 30L });
        WaitFor(() => Rows == 2);

        var result = Runtime.Current!;
        Assert.Contains("customer", result.Columns.Select(c => c.Name));
        Assert.Equal(ValueKind.Int, result.Columns.First(c => c.Name == "total").Kind);

        _state.ClearTable("orders");
        WaitFor(() => Rows == 0);
    }

    [Fact]
    public void WhereOrderAndLimit_AreApplied()
    {
        foreach (var amount in new long[] { 5, 50, 20, 40 })
            _state.Insert("orders", new Dictionary<string, object?> { ["customer"] = "c" + amount, ["total"] = amount });
        var parameters = WorldValue.Map(System.Collections.Immutable.ImmutableSortedDictionary<string, WorldValue>.Empty.Add("min", WorldValue.Of(10L)));
        SetProps(("table", WorldValue.Of("orders")), ("where", WorldValue.Of("total > @min")), ("parameters", parameters),
            ("orderBy", WorldValue.Of("total desc")), ("limit", WorldValue.Of(2L)));

        WaitFor(() => Rows == 2);
        var result = Runtime.Current!;
        var total = result.Columns.ToList().FindIndex(c => c.Name == "total");

        Assert.Equal([50L, 40L], new[] { result.GetValue(0, total).AsInt(), result.GetValue(1, total).AsInt() });
    }

    [Fact]
    public void ABurstOfWrites_MakesAFewRefreshes()
    {
        SetProps(("table", WorldValue.Of("orders")));
        WaitFor(() => Runtime.Reads >= 1);
        var before = Runtime.Reads;

        for (var i = 0; i < 50; i++)
            _state.Insert("orders", new Dictionary<string, object?> { ["n"] = (long)i });

        WaitFor(() => Rows == 50);
        Assert.True(Runtime.Reads - before < 25, $"{Runtime.Reads - before} refreshes for one burst.");
    }

    [Theory]
    [InlineData("where", "1=1; drop table kv")]
    [InlineData("where", "a = 'x'")]
    [InlineData("orderBy", "total; drop")]
    [InlineData("orderBy", "\"total\"")]
    [InlineData("orderBy", "total desc, (select 1)")]
    public void BadClauses_ShowNothing(string key, string value)
    {
        _state.Insert("orders", new Dictionary<string, object?> { ["total"] = 1L });
        SetProps(("table", WorldValue.Of("orders")), (key, WorldValue.Of(value)));

        WaitFor(() => Runtime.Current is not null);
        Assert.Equal(0, Rows);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("orders\"; drop")]
    [InlineData("kv")]
    public void BadTableNames_ShowNothing(string name)
    {
        _state.SetValue("shared", "k", "1");
        SetProps(("table", WorldValue.Of(name)));

        WaitFor(() => Runtime.Current is not null);
        Assert.Equal(0, Rows);
    }

    [Fact]
    public void UntrustedWorld_ShowsNothing()
    {
        _state.Insert("orders", new Dictionary<string, object?> { ["total"] = 1L });
        _trusted = false;
        SetProps(("table", WorldValue.Of("orders")));

        WaitFor(() => Runtime.Current is not null);
        Assert.Equal(0, Rows);
    }

    [Fact]
    public void WithoutState_AnApp_ShowsNothing()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source]);
        var world = WorldRuntime.CreateNew(new ManualDispatcher(), catalog.CreateTypeRegistry(), catalog.Handles);
        var manager = new ObjectRuntimeManager(world, catalog, new NullSink(), new ExtensionServices(world.Diagnostics, TimeProvider.System, new InMemorySecretStore()));
        var id = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.StateTable, "T")).ObjectId!.Value;
        world.ExecuteOrThrow(new SetPropertiesCommand(id, new Dictionary<string, WorldValue> { ["table"] = WorldValue.Of("orders") }));

        var runtime = world.GetRuntime<StateTableRuntime>(id);
        WaitFor(() => runtime.Current is not null);

        Assert.Equal(0, runtime.Current!.RowCount);
        GC.KeepAlive(manager);
        world.Close();
    }

    [Fact]
    public void AStateTable_CanBeTheSourceOfAnythingThatShowsData()
    {
        // Spec 40.18: the source slot takes any data source, and a state table is one (read only, like the bindings that read state).
        var list = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.List, "Shown")).ObjectId!.Value;
        var result = _world.Execute(new SetReferenceCommand(list, "source", _table));
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(_table, _world.GetSnapshot(list).References["source"]);
    }
}
