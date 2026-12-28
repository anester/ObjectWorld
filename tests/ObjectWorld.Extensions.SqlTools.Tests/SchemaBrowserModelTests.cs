using System.ComponentModel;
using Microsoft.Data.Sqlite;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Sql.Tests;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.SqlTools.Tests;

public sealed class LiteExtension(SqliteDialect? dialect = null) : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
        SqlTypes.RegisterConnector(builder, dialect ?? new SqliteDialect(), "lite", "SQLite",
            (w, id) => new SqlConnectionObjectStub(w, id), (w, id) => new SqlQueryObjectStub(w, id), "ObjectWorld.Extensions.SqlTools.Tests");
        // Stands for the data grid, which is an extension of its own.
        builder.AddType(new Core.Schema.ObjectTypeDefinition("grid.datagrid", "Data grid", isVisual: true, isUserCreatable: true, Core.Schema.ContainmentKind.None,
            Core.Schema.BuiltInTypes.GeometryProperties(300, 200)) { ReferenceSlots = [Extensibility.Data.DataSources.SourceSlot] });
    }
}

public sealed class SqlConnectionObjectStub(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);
public sealed class SqlQueryObjectStub(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);

/// <summary>The host's side of a panel, reduced to what the model uses.</summary>
public sealed class FakeToolContext(WorldRuntime world) : IToolContext
{
    private ObjectId? _selectedId;

    public WorldRuntime World { get; } = world;
    public CancellationToken WorldClosing => World.Closing;
    public List<(string Message, bool IsError)> Messages { get; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;

    public ObjectId? SelectedId
    {
        get => _selectedId;
        set
        {
            _selectedId = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedId)));
        }
    }

    public string? RefuseType { get; set; }
    public List<string> Edits { get; } = [];

    public CommandResult Run(WorldCommand command) =>
        command is CreateObjectCommand create && create.TypeKey == RefuseType ? CommandResult.Failure("Refused.") : World.Execute(command);

    public IDisposable? BeginUserEdit(string description)
    {
        Edits.Add(description);
        return null;
    }

    public void ShowStatus(string message, bool isError = false) => Messages.Add((message, isError));
}

public sealed class SchemaBrowserModelTests : IDisposable
{
    private sealed class NoEvents : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) { }
    }

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"objectworld-sqltools-{Guid.NewGuid():N}.db");
    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ObjectRuntimeManager _runtimes;
    private readonly FakeToolContext _context;

    public SchemaBrowserModelTests()
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString();
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT, total REAL);
                INSERT INTO orders (customer, total) VALUES ('Ada', 30.5), ('Bob', 12);
                CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
                CREATE VIEW big_orders AS SELECT * FROM orders WHERE total > 20;
                """;
            command.ExecuteNonQuery();
        }

        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("lite", new LiteExtension())]);
        _world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        var secrets = new InMemorySecretStore();
        secrets.Set("db", connectionString);
        _runtimes = new ObjectRuntimeManager(_world, catalog, new NoEvents(), new ExtensionServices(_world.Diagnostics, TimeProvider.System, secrets));
        _context = new FakeToolContext(_world);
    }

    public void Dispose()
    {
        _world.Close();
        _runtimes.ShutdownAsync().GetAwaiter().GetResult();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }

    private ObjectId Connection(string name, string secret = "db") =>
        _world.Execute(new CreateObjectCommand("lite.connection", name,
            InitialProperties: new Dictionary<string, WorldValue> { ["connectionString"] = WorldValue.Of(secret) })).ObjectId!.Value;

    /// <summary>Reads the schema inline on the test thread, which owns the world.</summary>
    private SchemaBrowserModel Model() =>
        new(_context, (runtime, ct) => Task.FromResult(runtime.GetSchemaAsync(ct).GetAwaiter().GetResult()));

    [Fact]
    public void NoConnections_ExplainsWhatToDo()
    {
        using var model = Model();
        Assert.Equal(SchemaState.NoConnection, model.State);
        Assert.Contains("no SQL connections", model.Status);
    }

    [Fact]
    public void TheOnlyConnection_IsChosen_AndNewOnesAreListed()
    {
        var first = Connection("Orders DB");
        using var model = Model();
        Assert.Equal(first, model.ConnectionId);
        Assert.Equal(SchemaState.NotLoaded, model.State);

        Connection("Archive");
        Assert.Equal(["Archive", "Orders DB"], model.Connections.Select(c => c.Name));
        Assert.Equal(first, model.ConnectionId);
    }

    [Fact]
    public void FollowsSelection_OfAConnection_OrOfAQueryBoundToOne()
    {
        var a = Connection("A");
        var b = Connection("B");
        var query = _world.Execute(new CreateObjectCommand("lite.query", "Q")).ObjectId!.Value;
        _world.Execute(new SetReferenceCommand(query, "connection", b));
        using var model = Model();
        Assert.Null(model.ConnectionId); // two connections, nothing selected

        _context.SelectedId = a;
        Assert.Equal(a, model.ConnectionId);
        _context.SelectedId = query;
        Assert.Equal(b, model.ConnectionId);
        _context.SelectedId = _world.DesktopId; // unrelated selection keeps the current connection
        Assert.Equal(b, model.ConnectionId);
    }

    [Fact]
    public async Task Load_ListsTablesAndViews_FilterNarrowsThem()
    {
        Connection("Orders DB");
        using var model = Model();

        await model.LoadAsync();

        Assert.Equal(SchemaState.Loaded, model.State);
        Assert.Equal(["main.big_orders", "main.customers", "main.orders"], model.VisibleTables.Select(t => t.DisplayName));
        Assert.StartsWith("2 tables, 1 view.", model.Status);

        model.Filter = "ORD";
        Assert.Equal(["main.big_orders", "main.orders"], model.VisibleTables.Select(t => t.DisplayName));
    }

    [Fact]
    public async Task LoadedSchemas_AreKeptPerConnection()
    {
        var a = Connection("A");
        var b = Connection("B");
        using var model = Model();
        model.ConnectionId = a;
        await model.LoadAsync();

        model.ConnectionId = b;
        Assert.Equal(SchemaState.NotLoaded, model.State);
        Assert.Empty(model.VisibleTables);

        model.ConnectionId = a;
        Assert.Equal(SchemaState.Loaded, model.State);
        Assert.Equal(3, model.VisibleTables.Count);
    }

    [Fact]
    public async Task LoadFailure_IsShown_NotThrown()
    {
        Connection("Broken", secret: "missing");
        using var model = Model();

        await model.LoadAsync();

        Assert.Equal(SchemaState.Failed, model.State);
        Assert.Contains("Secret 'missing'", model.Status);
    }

    [Fact]
    public async Task ALoadOvertakenByAnotherConnection_IsDiscarded()
    {
        var a = Connection("A");
        var b = Connection("B");
        var pending = new TaskCompletionSource<SqlSchema>();
        using var model = new SchemaBrowserModel(_context, (_, _) => pending.Task) { ConnectionId = a };

        var load = model.LoadAsync();
        Assert.Equal(SchemaState.Loading, model.State);
        model.ConnectionId = b;
        pending.SetResult(new SqlSchema([new SqlTableInfo("main", "late", false, [])], false));
        await load;

        Assert.Equal(b, model.ConnectionId);
        Assert.Equal(SchemaState.NotLoaded, model.State);
        Assert.Empty(model.VisibleTables);
    }

    [Fact]
    public async Task CreateQuery_MakesABoundSampleQuery_SelectsItAndRuns()
    {
        var connection = Connection("Orders DB");
        using var model = Model();
        await model.LoadAsync();
        var orders = model.VisibleTables.Single(t => t.Name == "orders");

        var result = model.CreateQuery(orders);

        Assert.True(result.Succeeded, result.Error);
        var query = _world.GetSnapshot(result.ObjectId!.Value);
        Assert.Equal("lite.query", query.TypeKey);
        Assert.Equal("orders query", query.Name);
        Assert.Equal($"SELECT * FROM \"main\".\"orders\" LIMIT {SchemaBrowserModel.SampleRows}", query.GetProperty("sql").AsString());
        Assert.Equal(connection, query.References["connection"]);
        Assert.Equal(query.Id, _context.SelectedId);
        Assert.Contains(_context.Messages, m => !m.IsError && m.Message.Contains("main.orders"));

        var run = _world.GetRuntime<SqlQueryRuntime>(query.Id).RunAsync(null, CancellationToken.None);
        Assert.True(_dispatcher.RunUntil(() => run.IsCompleted, TimeSpan.FromSeconds(30)));
        Assert.Equal(2, (await run).RowCount);
    }

    [Fact]
    public void DeletingTheConnection_ClearsIt_AndDisposeUnsubscribes()
    {
        var connection = Connection("Orders DB");
        var model = Model();
        Assert.Equal(connection, model.ConnectionId);

        _world.Execute(new DeleteCommand(connection));
        Assert.Null(model.ConnectionId);
        Assert.Empty(model.Connections);

        model.Dispose();
        Connection("After dispose");
        Assert.Empty(model.Connections);
    }

    [Fact]
    public void DescribeKeys_ShowsKeysAndLinks_InBothDirections()
    {
        var orders = new SqlTableInfo("shop", "Orders", false, []) { PrimaryKey = new("pk", ["Id"], true), Indexes = [new("ix", ["CustomerId", "Placed"], false), new("ux", ["Number"], true)] };
        var schema = new SqlSchema([orders], false)
        {
            ForeignKeys = [new("f1", "shop", "Orders", ["CustomerId"], "shop", "Customers", ["Id"]), new("f2", "shop", "OrderLines", ["OrderId"], "shop", "Orders", ["Id"])],
        };

        Assert.Equal(
            ["Primary key: Id", "Index: CustomerId, Placed", "Unique: Number", "CustomerId → shop.Customers (Id)", "Id ← shop.OrderLines (OrderId)"],
            SchemaBrowserModel.DescribeKeys(schema, orders));
    }
}
