using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Scripting;

namespace ObjectWorld.Extensibility.Sql.Tests;

public sealed class SqlLayerTests : IDisposable
{
    private readonly SqliteFixture _f = new();

    public void Dispose() => _f.Dispose();

    private SqlSettings Settings(bool readOnly = true, int maxRows = 100) => new(_f.ConnectionString, readOnly, 30, maxRows);

    private DataResult Query(string sql, IReadOnlyDictionary<string, WorldValue>? parameters = null, bool readOnly = true, int maxRows = 100) =>
        SqlExecutor.QueryAsync(new SqliteDialect(), Settings(readOnly, maxRows), sql, parameters ?? new Dictionary<string, WorldValue>(), TimeProvider.System, CancellationToken.None)
            .GetAwaiter().GetResult().Result;

    [Fact]
    public void Reader_MapsTypes_AndInfersColumnKinds()
    {
        var result = Query("SELECT id, customer, total FROM orders ORDER BY id");

        Assert.Equal(["id", "customer", "total"], result.Columns.Select(c => c.Name));
        Assert.Equal([ValueKind.Int, ValueKind.String, ValueKind.Double], result.Columns.Select(c => c.Kind));
        Assert.Equal(3, result.RowCount);
        Assert.Equal("Ada", result.GetValue(0, "customer").AsString());
        Assert.True(result.GetValue(1, "total").IsNull);
    }

    [Fact]
    public void UnnamedAndDuplicateColumns_GetDistinctNames()
    {
        var result = Query("SELECT 1 AS v, 2 AS v, 3 AS ''");
        Assert.Equal(["v", "v_2", "column3"], result.Columns.Select(c => c.Name));
    }

    [Fact]
    public void RowCap_Truncates()
    {
        var result = Query("SELECT id FROM orders", maxRows: 2);
        Assert.Equal(2, result.RowCount);
        Assert.True(result.Truncated);

        Assert.False(Query("SELECT id FROM orders", maxRows: 3).Truncated); // exactly the cap is not truncation
    }

    [Fact]
    public void Parameters_AreBound_NotConcatenated()
    {
        var result = Query("SELECT customer FROM orders WHERE status = @status ORDER BY id",
            new Dictionary<string, WorldValue> { ["status"] = WorldValue.Of("open") });
        Assert.Equal(2, result.RowCount);

        // An injection attempt is just a string that matches nothing.
        var injected = Query("SELECT customer FROM orders WHERE customer = @name",
            new Dictionary<string, WorldValue> { ["@name"] = WorldValue.Of("x' OR '1'='1") });
        Assert.Equal(0, injected.RowCount);
    }

    [Fact]
    public void ReadOnly_RefusesWrites_ReadWriteCommitsThem()
    {
        Assert.Throws<SqlReadOnlyException>(() => Query("INSERT INTO orders (customer, status) VALUES ('Mallory', 'open')", readOnly: true));
        Assert.Throws<SqlReadOnlyException>(() => Query("COMMIT; DELETE FROM orders", readOnly: true));
        Assert.Equal(3, _f.Scalar("SELECT COUNT(*) FROM orders"));

        Query("INSERT INTO orders (customer, status) VALUES ('Dee', 'open')", readOnly: false);
        Assert.Equal(4, _f.Scalar("SELECT COUNT(*) FROM orders"));
    }

    [Fact]
    public void StatementsWithoutResults_ReturnEmptyResult()
    {
        var result = Query("UPDATE orders SET status = status WHERE 0", readOnly: false);
        Assert.Empty(result.Columns);
        Assert.Equal(0, result.RowCount);
    }

    /// <remarks>
    /// SQLite's driver cannot interrupt a running statement, so only the before-start path is tested here;
    /// cancelling a running query is tested against SQL Server and PostgreSQL in the integration tests.
    /// </remarks>
    [Fact]
    public async Task CancelledToken_StopsBeforeRunning()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SqlExecutor.QueryAsync(new SqliteDialect(), Settings(readOnly: false), "INSERT INTO orders (customer) VALUES ('Never')",
                new Dictionary<string, WorldValue>(), TimeProvider.System, cts.Token));
        Assert.Equal(3, _f.Scalar("SELECT COUNT(*) FROM orders"));
    }

    [Theory]
    [InlineData(1.5, 1.5)]
    [InlineData(0.1, 0.1)]
    public void Decimals_BecomeDoubles_WhenExact(double input, double expected) =>
        Assert.Equal(WorldValue.Of(expected), new SqliteDialect().ToWorldValue((decimal)input));

    [Fact]
    public void TypeMapping_CoversCommonProviderTypes()
    {
        var d = new SqliteDialect();
        Assert.Equal(WorldValue.Of("12345678901234567890.123456789"), d.ToWorldValue(12345678901234567890.123456789m)); // too precise for double
        Assert.Equal(WorldValue.Of("<binary 3 bytes>"), d.ToWorldValue(new byte[] { 1, 2, 3 }));
        Assert.Equal(WorldValue.List(WorldValue.Of(1L), WorldValue.Null), d.ToWorldValue(new object?[] { 1, null }));
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), d.ToWorldValue(new DateTime(2026, 1, 2, 3, 4, 5)).AsDateTime()); // naive → UTC
        Assert.Equal(WorldValue.Of("1.02:03:04"), d.ToWorldValue(new TimeSpan(1, 2, 3, 4)));
        Assert.Equal(ValueKind.String, d.ToWorldValue(Guid.NewGuid()).Kind);
        Assert.Throws<ArgumentException>(() => d.ToParameterValue(WorldValue.List()));
    }

    // ---- Through world objects, runtimes and events ----

    [Fact]
    public void QueryObject_RunsPublishesAndRecordsStatus()
    {
        var (_, query) = _f.CreateObjects();
        var label = _f.World.Create<LabelObject>("Out");
        query.SetBehavior("Completed", """World.Find<LabelObject>("Out").Text = Event.Data!.ToString();""");

        var result = _f.Run(ct => query.RunAsync(ct));

        Assert.Equal(3, result.RowCount);
        Assert.Same(result, query.Result);
        Assert.Equal(3, query.RowCount);
        Assert.NotNull(query.LastRunAt);
        Assert.Equal("", query.LastError);
        Assert.True(_f.Dispatcher.RunUntil(() => label.Text.StartsWith("{elapsedMs:"), TimeSpan.FromSeconds(30)));
        Assert.Contains("rows: 3", label.Text);
        Assert.Contains("truncated: false", label.Text);
    }

    [Fact]
    public void RunningAQuery_DoesNotMakeTheWorldDirty()
    {
        var (_, query) = _f.CreateObjects();
        var persistent = _f.World.PersistentRevision;

        _f.Run(ct => query.RunAsync(ct));

        Assert.Equal(3, query.RowCount);
        Assert.Equal(persistent, _f.World.PersistentRevision); // status fields are runtime-only
    }

    [Fact]
    public void QueryObject_SavedAndOverriddenParameters()
    {
        var (_, query) = _f.CreateObjects("SELECT customer FROM orders WHERE status = @status ORDER BY id");
        query.SetParameter("status", "open");

        Assert.Equal(2, _f.Run(ct => query.RunAsync(ct)).RowCount);
        Assert.Equal(1, _f.Run(ct => query.RunAsync(new Dictionary<string, object?> { ["status"] = "shipped" }, ct)).RowCount);
        Assert.Equal(WorldValue.Of("open"), query.Parameters["status"]); // override was for that run only
    }

    [Fact]
    public void BadSql_RaisesFailed_AndRecordsLastError()
    {
        var (_, query) = _f.CreateObjects("SELECT nope FROM nowhere");
        var label = _f.World.Create<LabelObject>("Out");
        query.SetBehavior("Failed", """World.Find<LabelObject>("Out").Text = "failed";""");

        Assert.ThrowsAny<Exception>(() => _f.Run(ct => query.RunAsync(ct)));

        Assert.Contains("no such table", query.LastError);
        Assert.True(_f.Dispatcher.RunUntil(() => label.Text == "failed", TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void MissingConnectionOrSecret_GiveActionableErrors()
    {
        var orphan = _f.World.Create<LiteQueryObject>("Orphan");
        orphan.Sql = "SELECT 1";
        var noConnection = Assert.Throws<InvalidOperationException>(() => _f.Run(ct => orphan.RunAsync(ct)));
        Assert.Contains("has no connection", noConnection.Message);

        var (connection, query) = _f.CreateObjects();
        connection.ConnectionString = "not-set";
        var noSecret = Assert.Throws<InvalidOperationException>(() => _f.Run(ct => query.RunAsync(ct)));
        Assert.Contains("Secret 'not-set'", noSecret.Message);
        Assert.Contains("Tools → Secrets", noSecret.Message);
    }

    [Fact]
    public void ReadOnlyIsTheDefault_AndProtectsTheDatabase()
    {
        var (connection, query) = _f.CreateObjects("DELETE FROM orders");
        Assert.True(connection.ReadOnly);

        Assert.Throws<SqlReadOnlyException>(() => _f.Run(ct => query.RunAsync(ct)));
        Assert.Equal(3, _f.Scalar("SELECT COUNT(*) FROM orders"));
    }

    [Fact]
    public void TestConnection_ReportsServer_AndRecordsVersion()
    {
        var (connection, _) = _f.CreateObjects();

        var message = _f.Run(ct => connection.TestAsync(ct));

        Assert.StartsWith("Connected to SQLite in", message);
        Assert.Contains("(read-only)", message);
        Assert.StartsWith("SQLite 3.", connection.ServerVersion);
    }

    [Fact]
    public void Schema_ListsTablesViewsAndColumns_EvenOnAReadWriteConnection()
    {
        _f.Execute("CREATE VIEW open_orders AS SELECT id, customer FROM orders WHERE status = 'open'");
        var (connection, _) = _f.CreateObjects();
        connection.ReadOnly = false;

        var schema = _f.Run(ct => connection.GetSchemaAsync(ct));

        Assert.False(schema.Truncated);
        Assert.Equal(["main.open_orders", "main.orders"], schema.Tables.Select(t => t.DisplayName));
        Assert.True(schema.Tables[0].IsView);
        var orders = schema.Tables[1];
        Assert.False(orders.IsView);
        Assert.Equal(["id", "customer", "total", "status"], orders.Columns.Select(c => c.Name));
        Assert.Equal("TEXT", orders.Columns[1].DataType);
        Assert.Equal("lite.query", _f.World.GetRuntime<SqlConnectionRuntime>(connection.Id).QueryTypeKey);
    }

    [Fact]
    public void SampleQuery_QuotesIdentifiers_AndRuns()
    {
        _f.Execute("CREATE TABLE \"odd \"\"name\"\"\" (v INTEGER); INSERT INTO \"odd \"\"name\"\"\" VALUES (1), (2), (3);");
        var sql = new SqliteDialect().SampleQuery("main", "odd \"name\"", 2);

        Assert.Equal("SELECT * FROM \"main\".\"odd \"\"name\"\"\" LIMIT 2", sql);
        Assert.Equal(2, Query(sql).RowCount);
    }

    [Fact]
    public void ConnectionTypes_DeclareTheSqlConnectionCapability()
    {
        Assert.Contains(SqlTypes.ConnectionCapability, _f.World.Types.Get("lite.connection").Capabilities);
        Assert.DoesNotContain(SqlTypes.ConnectionCapability, _f.World.Types.Get("lite.query").Capabilities);
    }

    [Fact]
    public void Actions_AreRegistered_ForBothTypes()
    {
        Assert.Equal(["test"], _f.Catalog.ActionsFor("lite.connection").Select(a => a.Id));
        Assert.Equal(["run"], _f.Catalog.ActionsFor("lite.query").Select(a => a.Id));
        Assert.True(_f.World.Types.Get("lite.connection").Properties["connectionString"].Secret);
    }

    [Fact]
    public async Task Scripts_UseTheSharedHandleTypes()
    {
        _f.CreateObjects();
        var task = _f.Session.Workspace.RunAsync("""
            var q = World.Find<SqlQueryObject>("Open orders");
            var result = await q.RunAsync(CancellationToken);
            var db = World.Find<SqlConnectionObject>("Orders DB");
            var adHoc = await db.QueryAsync("SELECT COUNT(*) AS n FROM orders WHERE total > @min", new Dictionary<string, object?> { ["min"] = 50 });
            $"{result.RowCount} rows, {adHoc.GetValue(0, "n")} big"
            """, null, _ => { });
        Assert.True(_f.Dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromSeconds(60)));

        var outcome = await task;
        Assert.True(outcome.Outcome == WorkspaceOutcome.Completed, $"{outcome.Outcome} {outcome.Exception} {string.Join("; ", outcome.Diagnostics)}");
        Assert.Equal("3 rows, 1 big", outcome.ReturnValue);
    }

    [Fact]
    public async Task Completion_ListsAnExtensionHandlesMembers()
    {
        using var service = new ObjectWorld.Scripting.Language.ScriptLanguageService(new ScriptCompiler(_f.Catalog.ScriptAssemblies, _f.Catalog.ScriptImports));
        var document = service.Open<WorkspaceGlobals>();
        const string text = "var q = World.Find<SqlQueryObject>(\"Open orders\");\nq.";
        var list = await service.GetCompletionsAsync(document, text, text.Length, '.');
        Assert.Contains(list.Items, i => i.DisplayText == "SetParameter");
        Assert.Contains(list.Items, i => i.DisplayText == "Sql");
    }

    [Fact]
    public async Task SetParameter_OffersTheQuerysParameterNames()
    {
        var (_, query) = _f.CreateObjects("SELECT * FROM orders WHERE status = @status AND total > @min");
        query.SetParameter("saved", 1);
        using var service = new ObjectWorld.Scripting.Language.ScriptLanguageService(new ScriptCompiler(_f.Catalog.ScriptAssemblies, _f.Catalog.ScriptImports));
        var document = service.Open<WorkspaceGlobals>();
        var context = new ObjectWorld.Scripting.Language.WorldCompletionContext(_f.World.CaptureSnapshot(), _f.World.Types, _f.World.Handles, []);

        var text = $"var q = World.Find<SqlQueryObject>(\"{query.Name}\");\nq.SetParameter(\"\", 1);";
        var list = await service.GetCompletionsAsync(document, text, text.IndexOf("(\"\"", StringComparison.Ordinal) + 2, world: context);

        Assert.Equal(["min", "saved", "status"], list.Items.Select(i => i.DisplayText));
        Assert.Equal("used in the SQL", await service.GetDescriptionAsync(document, text, list.Items[0]));
    }
}
