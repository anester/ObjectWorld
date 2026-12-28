using System.Data.Common;
using Microsoft.Data.Sqlite;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>A test-only dialect so the shared layer runs end to end without a server.</summary>
public class SqliteDialect : SqlDialect
{
    public override string Name => "SQLite";
    public override string ServerVersionQuery => "SELECT 'SQLite ' || sqlite_version()";
    public override SqlTextRules TextRules { get; } = new() { NestedComments = false, BracketNames = true, BacktickNames = true, StatementsNeedSemicolons = true };
    public override DbConnection CreateConnection(string connectionString) => new SqliteConnection(connectionString);

    /// <summary>Deferred: an ordinary SQLite transaction locks the database for writing, so two readers couldn't overlap.</summary>
    public override Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken) =>
        Task.FromResult<DbTransaction>(((SqliteConnection)connection).BeginTransaction(deferred: true));

    /// <summary>Runs inside every built query, before it is sent.</summary>
    public Func<Task>? DuringSelect { get; set; }

    public override Task LimitLockWaitAsync(DbConnection connection, System.Data.Common.DbTransaction transaction, int seconds, CancellationToken cancellationToken) =>
        DuringSelect?.Invoke() ?? Task.CompletedTask;

    // SQLite has no INFORMATION_SCHEMA; same columns from its catalog.
    public override string SchemaQuery => """
        SELECT 'main', m.name, CASE m.type WHEN 'view' THEN 'VIEW' ELSE 'BASE TABLE' END, p.name, p.type,
               NULL, NULL, NULL, 1 - p."notnull", p.hidden IN (2, 3)
        FROM sqlite_master m JOIN pragma_table_xinfo(m.name) p
        WHERE m.type IN ('table', 'view') AND m.name NOT LIKE 'sqlite_%'
        ORDER BY m.name, p.cid
        """;

    public override string? KeysQuery => """
        SELECT * FROM (
            SELECT 'main', m.name, 'primary key', 'PRIMARY', p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p
            WHERE m.type = 'table' AND p.pk > 0 ORDER BY m.name, p.pk)
        UNION ALL
        SELECT * FROM (
            SELECT 'main', m.name, i.name, CASE WHEN i."unique" AND NOT i.partial THEN 'UNIQUE' ELSE 'INDEX' END, c.name
            FROM sqlite_master m JOIN pragma_index_list(m.name) i JOIN pragma_index_info(i.name) c
            WHERE m.type = 'table' AND i.origin <> 'pk' ORDER BY m.name, i.name, c.seqno)
        """;

    public override string? ForeignKeysQuery => """
        SELECT 'fk_' || m.name || '_' || f.id, 'main', m.name, f."from", 'main', f."table", f."to"
        FROM sqlite_master m JOIN pragma_foreign_key_list(m.name) f
        WHERE m.type = 'table'
        ORDER BY m.name, f.id, f.seq
        """;
}

public sealed class LiteConnectionObject(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);
public sealed class LiteQueryObject(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);

public sealed class SqliteExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder) =>
        SqlTypes.RegisterConnector(builder, new SqliteDialect(), "lite", "SQLite",
            (w, id) => new LiteConnectionObject(w, id), (w, id) => new LiteQueryObject(w, id), "ObjectWorld.Extensibility.Sql.Tests");
}

/// <summary>A world with the SQLite connector, a seeded database file, scripting and runtimes.</summary>
public sealed class SqliteFixture : IDisposable
{
    public SqliteFixture()
    {
        DatabasePath = Path.Combine(Path.GetTempPath(), $"objectworld-sql-{Guid.NewGuid():N}.db");
        ConnectionString = new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString();
        Execute("""
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer TEXT NOT NULL, total REAL, status TEXT);
            INSERT INTO orders (customer, total, status) VALUES ('Ada', 30.5, 'open'), ('Bob', NULL, 'open'), ('Cleo', 99.0, 'shipped');
            """);

        // Declaring the assembly makes its handle types (and the shared SQL SDK it references) available to scripts.
        Catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("lite", new SqliteExtension(), typeof(SqliteExtension).Assembly)]);
        Dispatcher = new ManualDispatcher();
        World = WorldRuntime.CreateNew(Dispatcher, Catalog.CreateTypeRegistry(), Catalog.Handles);
        Secrets.Set("orders-db", ConnectionString);
        Session = new ScriptingSession(World, new ScriptCompiler(Catalog.ScriptAssemblies, Catalog.ScriptImports),
            trusted: true, secrets: Secrets);
        Runtimes = new ObjectRuntimeManager(World, Catalog, Session.Behaviors.Events, new ExtensionServices(World.Diagnostics, TimeProvider.System, Secrets));
    }

    public string DatabasePath { get; }
    public string ConnectionString { get; }
    public ExtensionCatalog Catalog { get; }
    public ManualDispatcher Dispatcher { get; }
    public WorldRuntime World { get; }
    public InMemorySecretStore Secrets { get; } = new();
    public ScriptingSession Session { get; }
    public ObjectRuntimeManager Runtimes { get; }

    public void Execute(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public long Scalar(string sql)
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public (SqlConnectionObject Connection, SqlQueryObject Query) CreateObjects(string sql = "SELECT id, customer, total FROM orders ORDER BY id")
    {
        var connection = World.Create<LiteConnectionObject>("Orders DB");
        connection.ConnectionString = "orders-db";
        var query = World.Create<LiteQueryObject>("Open orders");
        query.Sql = sql;
        query.SetReference("connection", connection);
        return (connection, query);
    }

    /// <summary>Runs on the script worker (as scripts and actions do), pumping the dispatcher meanwhile.</summary>
    public T Run<T>(Func<CancellationToken, Task<T>> work)
    {
        T result = default!;
        Exception? error = null;
        var job = Session.Scheduler.TryEnqueue("test", async ct =>
        {
            try { result = await work(ct); }
            catch (Exception ex) { error = ex; }
        })!;
        Assert.True(Dispatcher.RunUntil(() => job.Completion.IsCompleted, TimeSpan.FromSeconds(60)), "Timed out.");
        Dispatcher.RunPending();
        if (error is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        return result;
    }

    public void Dispose()
    {
        World.Close();
        Session.Shutdown(TimeSpan.FromSeconds(5));
        Runtimes.ShutdownAsync().GetAwaiter().GetResult();
        SqliteConnection.ClearAllPools();
        try { File.Delete(DatabasePath); } catch (IOException) { }
    }
}
