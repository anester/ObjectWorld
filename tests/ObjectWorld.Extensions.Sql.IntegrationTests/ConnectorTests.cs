using System.Runtime.Loader;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Extensions.Sql.IntegrationTests;

/// <summary>
/// The same scenarios against each real database. Scripts drive the connector exactly as a user would,
/// so the tests also cover Roslyn binding to types loaded from the connector's own load context.
/// </summary>
public abstract class ConnectorTests : IDisposable
{
    private readonly DatabaseFixture _db;
    private readonly ManualDispatcher _dispatcher = new();
    private WorldRuntime? _world;
    private ScriptingSession? _session;
    private ObjectRuntimeManager? _runtimes;

    protected ConnectorTests(DatabaseFixture db) => _db = db;

    protected abstract ExtensionSource Connector { get; }
    protected abstract string Prefix { get; }
    protected abstract string Dialect { get; }

    /// <summary>SQL that waits about 30 seconds on the server.</summary>
    protected abstract string SlowQuery { get; }

    /// <summary>A table name unique to the test, so tests never interfere.</summary>
    protected string Table { get; } = "t_" + Guid.NewGuid().ToString("N")[..12];

    private WorldRuntime World => _world ??= Start();

    private WorldRuntime Start()
    {
        _db.SkipIfUnavailable();
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var secrets = new InMemorySecretStore();
        secrets.Set("test-db", _db.ConnectionString!);
        var world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _session = new ScriptingSession(world, new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports), trusted: true, secrets: secrets);
        _runtimes = new ObjectRuntimeManager(world, catalog, _session.Behaviors.Events, new ExtensionServices(world.Diagnostics, TimeProvider.System, secrets));

        var connection = world.Create($"{Prefix}.connection", "DB");
        connection.SetProperty("connectionString", "test-db");
        var query = world.Create($"{Prefix}.query", "Q");
        query.SetReference("connection", connection);
        return world;
    }

    private async Task<object?> Script(string code, CancellationToken cancellationToken = default)
    {
        var task = _session!.Workspace.RunAsync(code, null, _ => { }, cancellationToken);
        Assert.True(_dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromMinutes(2)), "Timed out.");
        var result = await task;
        if (result.Outcome == WorkspaceOutcome.Threw)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(result.Exception!);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    private Task<object?> Exec(string sql, bool readOnly = false) => Script($$"""
        var db = World.Find<SqlConnectionObject>("DB");
        db.ReadOnly = {{(readOnly ? "true" : "false")}};
        var r = await db.QueryAsync(@"{{sql.Replace("\"", "\"\"")}}");
        db.ReadOnly = true;
        r.RowCount
        """);

    private async Task<long> Count() =>
        Convert.ToInt64(await Script($$"""(await World.Find<SqlConnectionObject>("DB").QueryAsync("SELECT COUNT(*) AS n FROM {{Table}}")).GetValue(0, 0).AsInt()"""));

    /// <summary>Replaces portable placeholders (BOOLEAN_TYPE, TIMESTAMP_TYPE, TRUE_VALUE, FALSE_VALUE) with this database's syntax.</summary>
    protected abstract string Adapt(string sql);

    // Sequential awaits, not ContinueWith: each Script call completes on this thread (it pumps the
    // dispatcher), whereas a continuation would run on the thread pool, off the dispatcher's owner.
    private async Task SeedAdapted()
    {
        await Exec(Adapt($"CREATE TABLE {Table} (id INT PRIMARY KEY, name VARCHAR(50) NOT NULL, amount DECIMAL(10,2), flag BOOLEAN_TYPE, created TIMESTAMP_TYPE)"));
        await Exec(Adapt($"INSERT INTO {Table} VALUES (1, 'Ada', 30.50, TRUE_VALUE, '2026-12-03 09:00:00'), (2, 'Bob', NULL, FALSE_VALUE, '2026-12-04 10:30:00')"));
    }

    /// <summary>Needs no database: runs everywhere, Docker or not.</summary>
    [Fact]
    public void Connector_LoadsInItsOwnContext_RegistersAndCompilesInScripts()
    {
        Assert.IsType<ExtensionLoadContext>(AssemblyLoadContext.GetLoadContext(Connector.Assembly!));
        Assert.Same(AssemblyLoadContext.Default, AssemblyLoadContext.GetLoadContext(typeof(SqlQueryObject).Assembly)); // shared SDK

        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector]);
        var record = catalog.Extensions.Single(e => e.Id == Connector.Id);
        Assert.Equal(ExtensionStatus.Registered, record.Status);
        Assert.Equal([$"{Prefix}.connection", $"{Prefix}.query"], record.TypeKeys.Order());
        Assert.Contains(typeof(SqlQueryObject).Assembly, catalog.ScriptAssemblies);

        // Roslyn binds both the shared SDK types and the connector's own handle subclass.
        var handle = Connector.Assembly!.GetExportedTypes().Single(t => t.Name.EndsWith("QueryObject"));
        var compiled = new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports)
            .Compile<WorkspaceGlobals>($"var q = World.Create<{handle.Name}>(\"Q\"); SqlQueryObject shared = q; shared.Sql = \"SELECT 1\";");
        Assert.True(compiled.Succeeded, compiled.FormatErrors());
    }

    [Fact]
    public async Task TestConnection_ReportsTheServer()
    {
        _ = World;
        var message = (string)(await Script("""await World.Find<SqlConnectionObject>("DB").TestAsync(CancellationToken)"""))!;

        Assert.StartsWith($"Connected to {Dialect}", message);
        Assert.Contains("(read-only)", message);
        Assert.NotEqual("", World.Find("DB").GetProperty("serverVersion").AsString());
    }

    [Fact]
    public async Task Query_MapsTypes_AndPublishes()
    {
        _ = World;
        await SeedAdapted();
        World.Find("Q").SetProperty("sql", $"SELECT id, name, amount, flag, created FROM {Table} ORDER BY id");

        await Script("""await World.Find<SqlQueryObject>("Q").RunAsync(CancellationToken)""");

        var result = World.GetRuntime<SqlQueryRuntime>(World.Find("Q").Id).Current!;
        Assert.Equal(2, result.RowCount);
        Assert.Equal(WorldValue.Of(1L), result.GetValue(0, "id"));
        Assert.Equal(WorldValue.Of("Ada"), result.GetValue(0, "name"));
        Assert.Equal(WorldValue.Of(30.5), result.GetValue(0, "amount"));
        Assert.True(result.GetValue(1, "amount").IsNull);
        Assert.Equal(WorldValue.Of(true), result.GetValue(0, "flag"));
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero), result.GetValue(0, "created").AsDateTime());
        Assert.Equal(2L, World.Find("Q").GetProperty("rowCount").AsInt());
    }

    [Fact]
    public async Task Schema_ListsTheTable_AndItsSampleQueryRuns()
    {
        _ = World;
        await SeedAdapted();

        var described = (string)(await Script($$"""
            var schema = await World.Find<SqlConnectionObject>("DB").GetSchemaAsync(CancellationToken);
            var table = schema.Tables.Single(t => t.Name == "{{Table}}");
            $"{table.Schema}|{table.IsView}|{string.Join(",", table.Columns.Select(c => c.Name))}"
            """))!;
        var parts = described.Split('|');
        Assert.Equal(["False", "id,name,amount,flag,created"], parts[1..]);

        var sql = World.GetRuntime<SqlConnectionRuntime>(World.Find("DB").Id).Dialect.SampleQuery(parts[0], Table, 1);
        Assert.Equal(1L, Convert.ToInt64(await Exec(sql, readOnly: true)));
    }

    [Fact]
    public async Task ReadOnly_WritesNeverPersist()
    {
        _ = World;
        await SeedAdapted();

        // Under the default readOnly = true a write either fails (PostgreSQL) or is rolled back (SQL Server).
        try
        {
            await Exec($"INSERT INTO {Table} (id, name) VALUES (99, 'Mallory')", readOnly: true);
        }
        catch (Exception ex)
        {
            AssertReadOnlyRefusal(ex);
        }
        try
        {
            await Exec($"DELETE FROM {Table}", readOnly: true);
        }
        catch (Exception ex)
        {
            AssertReadOnlyRefusal(ex);
        }

        Assert.Equal(2, await Count());

        await Exec($"INSERT INTO {Table} (id, name) VALUES (3, 'Dee')", readOnly: false);
        Assert.Equal(3, await Count());
    }

    /// <summary>What a refused write looks like for this database, if it refuses rather than rolls back.</summary>
    protected abstract void AssertReadOnlyRefusal(Exception ex);

    [Fact]
    public async Task Parameters_AreBound()
    {
        _ = World;
        await SeedAdapted();
        var query = World.Find("Q");
        query.SetProperty("sql", $"SELECT name FROM {Table} WHERE id = @id OR name = @name");

        var rows = await Script("""
            var q = World.Find<SqlQueryObject>("Q");
            q.SetParameter("id", 1);
            q.SetParameter("name", "nobody' OR '1'='1");
            (await q.RunAsync(CancellationToken)).RowCount
            """);

        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task Cancellation_StopsARunningQuery()
    {
        _ = World;
        World.Find("Q").SetProperty("sql", SlowQuery);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var started = DateTime.UtcNow;
        var task = _session!.Workspace.RunAsync("""await World.Find<SqlQueryObject>("Q").RunAsync(CancellationToken)""", null, _ => { }, cts.Token);
        Assert.True(_dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromMinutes(1)));
        var result = await task;

        Assert.NotEqual(WorkspaceOutcome.Completed, result.Outcome);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), $"Took {(DateTime.UtcNow - started).TotalSeconds:0.0} s");
    }

    [Fact]
    public async Task AutoRun_LoadsOnEnable_AndReRunsWhenAParameterChanges()
    {
        _ = World;
        await SeedAdapted();
        var query = World.Find("Q");
        query.SetProperty("sql", $"SELECT name FROM {Table} WHERE id = @id");
        query.SetProperty("parameters", WorldValue.Map([new("id", WorldValue.Of(1L))]));
        query.SetProperty("autoRun", true);
        var source = World.GetRuntime<SqlQueryRuntime>(query.Id);

        using var refresh = new DataRefreshScheduler(World, debounce: TimeSpan.FromMilliseconds(50)) { Enabled = true };
        Assert.True(_dispatcher.RunUntil(() => source.Current is { RowCount: 1 } r && r.GetValue(0, 0) == WorldValue.Of("Ada"), TimeSpan.FromSeconds(30)),
            "The first automatic run did not publish Ada.");

        query.SetProperty("parameters", WorldValue.Map([new("id", WorldValue.Of(2L))])); // like a filter text box
        Assert.True(_dispatcher.RunUntil(() => source.Current is { RowCount: 1 } r && r.GetValue(0, 0) == WorldValue.Of("Bob"), TimeSpan.FromSeconds(30)),
            "Changing the parameter did not re-run the query.");
        Assert.Equal("", query.GetProperty("lastError").AsString());
    }

    [Fact]
    public async Task BadSql_SurfacesTheServerMessage()
    {
        _ = World;
        World.Find("Q").SetProperty("sql", "SELECT * FROM table_that_does_not_exist");

        await Assert.ThrowsAnyAsync<Exception>(() => Script("""await World.Find<SqlQueryObject>("Q").RunAsync(CancellationToken)"""));

        Assert.Contains("table_that_does_not_exist", World.Find("Q").GetProperty("lastError").AsString());
    }

    public void Dispose()
    {
        _world?.Close();
        _session?.Shutdown(TimeSpan.FromSeconds(5));
        _runtimes?.ShutdownAsync().GetAwaiter().GetResult();
    }
}

public sealed class SqlServerConnectorTests(MsSqlFixture db) : ConnectorTests(db), IClassFixture<MsSqlFixture>
{
    protected override ExtensionSource Connector => Connectors.MsSql;
    protected override string Prefix => "mssql";
    protected override string Dialect => "SQL Server";
    protected override string SlowQuery => "WAITFOR DELAY '00:00:30'; SELECT 1";

    protected override string Adapt(string sql) =>
        sql.Replace("BOOLEAN_TYPE", "BIT").Replace("TIMESTAMP_TYPE", "DATETIME2").Replace("TRUE_VALUE", "1").Replace("FALSE_VALUE", "0");

    // SQL Server cannot refuse writes; it rolls them back instead, so a write should not throw.
    protected override void AssertReadOnlyRefusal(Exception ex) => throw new Xunit.Sdk.XunitException($"SQL Server should roll back, not throw: {ex.Message}");
}

public sealed class PostgresConnectorTests(PostgresFixture db) : ConnectorTests(db), IClassFixture<PostgresFixture>
{
    protected override ExtensionSource Connector => Connectors.Postgres;
    protected override string Prefix => "pg";
    protected override string Dialect => "PostgreSQL";
    protected override string SlowQuery => "SELECT pg_sleep(30)";

    protected override string Adapt(string sql) =>
        sql.Replace("BOOLEAN_TYPE", "BOOLEAN").Replace("TIMESTAMP_TYPE", "TIMESTAMP").Replace("TRUE_VALUE", "TRUE").Replace("FALSE_VALUE", "FALSE");

    // PostgreSQL refuses writes in a READ ONLY transaction (SQLSTATE 25006).
    protected override void AssertReadOnlyRefusal(Exception ex) => Assert.Contains("read-only transaction", ex.Message);
}
