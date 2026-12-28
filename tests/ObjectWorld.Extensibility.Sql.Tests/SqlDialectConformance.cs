using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>
/// What every dialect must do (Spec 44 §1), whatever its database. SQLite passes it on every build; SQL Server and
/// PostgreSQL run the same class in the integration tests, when there is a server. A new dialect derives from it too.
/// </summary>
public abstract class SqlDialectConformance : IDisposable
{
    /// <summary>Names that would break SQL made by gluing text together.</summary>
    public static TheoryData<string> OddNames => ["Order Lines", "a\"b", "a]b", "a'b", "a;b--", "select", "größe", "注文", "x/*y", "a`b"];

    private readonly List<string> _tables = [];
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];

    protected abstract SqlDialect Dialect { get; }

    /// <summary>A database the tests may create tables in. Skips the test when there is none.</summary>
    protected abstract string ConnectionString { get; }

    /// <summary>The schema where a new table lands: <c>main</c>, <c>dbo</c>, <c>public</c>.</summary>
    protected abstract string Schema { get; }

    /// <summary>Column types that can be keys, each with values as text, written the way <see cref="SqlExactValue.Text"/> shows them.</summary>
    protected abstract IReadOnlyList<(string Type, string[] Values)> KeyTypes { get; }

    /// <summary>A reading query that takes the server half a minute or more; null when the driver can't be interrupted.</summary>
    protected abstract string? SlowQuery { get; }

    private SqlSettings Settings => new(ConnectionString, ReadOnly: true, 60, 1000);

    private static readonly SqlColumnInfo Number = new("n", "int");

    private string Q(string name) => Dialect.QuoteIdentifier(name);

    private string NewTable(string name, string definition)
    {
        name = $"{name} {_run}";
        Execute($"CREATE TABLE {Q(name)} ({definition})");
        _tables.Insert(0, name);
        return name;
    }

    private void Execute(string sql, params (SqlColumnInfo Column, object Value)[] values)
    {
        using var connection = Dialect.CreateConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (column, value) in values)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = $"{Dialect.ParameterPrefix}p{command.Parameters.Count}";
            Dialect.SetExactValue(parameter, column, value);
            command.Parameters.Add(parameter);
        }
        command.ExecuteNonQuery();
    }

    private Task<SqlSchema> Catalog() => SqlCatalog.ReadAsync(Dialect, Settings, TimeProvider.System, TestContext.Current.CancellationToken);

    private Task<SqlRowSet> Select(SqlSelect select) => SqlExecutor.SelectAsync(Dialect, Settings, select, TestContext.Current.CancellationToken);

    public virtual void Dispose()
    {
        foreach (var table in _tables)
            Execute($"DROP TABLE {Q(table)}");
        GC.SuppressFinalize(this);
    }

    [Theory]
    [MemberData(nameof(OddNames))]
    public async Task OddNames_WorkEverywhereANameGoes(string name)
    {
        _ = ConnectionString;
        var table = NewTable(name, $"{Q(name)} int NOT NULL PRIMARY KEY");
        Execute($"INSERT INTO {Q(table)} VALUES (1)");

        var info = (await Catalog()).Find(Schema, table)!;
        Assert.Equal([name], info.PrimaryKey!.Columns);
        var column = Assert.Single(info.Columns);
        var key = new SqlSelectColumn(0, column);
        var one = SqlExactValue.Parse(Dialect, column, "1");

        var rows = await Select(new SqlSelect(Schema, table, [key])
        {
            Joins = [new SqlJoin(Schema, table, 0, [(name, name)])],
            Conditions = [new SqlCondition(1, column, SqlComparison.Equal, one)],
            OrderBy = [(key, true)],
        });
        Assert.Single(rows.Rows);
        Assert.Equal(name, rows.ToDataResult(Dialect, TimeProvider.System).Columns[0].Name);
    }

    [Fact]
    public async Task EveryKeyType_GoesThereAndBack_Exactly()
    {
        _ = ConnectionString;
        var tables = KeyTypes.Select((t, i) => (Name: NewTable($"key{i}", $"k {t.Type} NOT NULL PRIMARY KEY"), t.Type, t.Values)).ToList();
        var schema = await Catalog();
        foreach (var (name, type, values) in tables)
        {
            var column = schema.Find(Schema, name)!.Columns[0];
            Assert.False(column.Nullable, type);
            foreach (var text in values)
                Execute($"INSERT INTO {Q(name)} VALUES ({Dialect.ParameterExpression(column, Dialect.ParameterPrefix + "p0")})", (column, SqlExactValue.Parse(Dialect, column, text).Value));

            var select = new SqlSelect(Schema, name, [new SqlSelectColumn(0, column)]);
            var all = await Select(select);
            Assert.Equal(values.Order(StringComparer.Ordinal), Enumerable.Range(0, all.Rows.Count).Select(i => all.Exact(i, 0)!.Text).Order(StringComparer.Ordinal));
            for (var i = 0; i < all.Rows.Count; i++)
            {
                // As read, and as someone would type it: both find the row again, and no other.
                var exact = all.Exact(i, 0)!;
                foreach (var key in new[] { exact, SqlExactValue.Parse(Dialect, column, exact.Text) })
                {
                    var found = await Select(select with { Conditions = [new SqlCondition(0, column, SqlComparison.Equal, key)] });
                    Assert.True(found.Rows.Count == 1 && found.Exact(0, 0)!.Equals(exact), $"{type}: {exact.Text} found {found.Rows.Count} rows.");
                }
            }
        }
    }

    [Fact]
    public async Task Catalog_AndJoins_KeepSeveralColumnsInOrder()
    {
        _ = ConnectionString;
        var lines = NewTable("Lines", $"a int NOT NULL, b int NOT NULL, note varchar(20), PRIMARY KEY (b, a)");
        var parcels = NewTable("Parcels", $"id int NOT NULL PRIMARY KEY, line int, ord int, code varchar(10) NOT NULL UNIQUE, CONSTRAINT {Q("fk " + _run)} FOREIGN KEY (line, ord) REFERENCES {Q(lines)} (b, a)");
        Execute($"INSERT INTO {Q(lines)} VALUES (1, 2, 'x'), (2, 1, 'y')");
        Execute($"INSERT INTO {Q(parcels)} VALUES (10, 1, 2, 'p'), (11, NULL, NULL, 'q')");

        var schema = await Catalog();
        Assert.DoesNotContain(schema.Notes, n => n.Contains("could not", StringComparison.Ordinal));
        Assert.Equal(["b", "a"], schema.Find(Schema, lines)!.PrimaryKey!.Columns);
        var table = schema.Find(Schema, parcels)!;
        Assert.Contains(table.Indexes, i => i.IsUnique && i.Columns.SequenceEqual(["code"]));
        Assert.True(table.Columns.Single(c => c.Name == "line").Nullable);
        var link = Assert.Single(schema.ForeignKeys, k => k.Table == parcels);
        Assert.Equal((Schema, lines), (link.TargetSchema, link.TargetTable));
        Assert.Equal(["line", "ord"], link.Columns);
        Assert.Equal(["b", "a"], link.TargetColumns);

        var note = new SqlSelectColumn(1, schema.Find(Schema, lines)!.Columns.Single(c => c.Name == "note"));
        var id = new SqlSelectColumn(0, table.Columns.Single(c => c.Name == "id"));
        var join = new SqlJoin(Schema, lines, 0, [.. link.Columns.Zip(link.TargetColumns)]);
        var select = new SqlSelect(Schema, parcels, [id, note]) { Joins = [join], OrderBy = [(id, false)] };
        Assert.Equal("y", Assert.Single((await Select(select)).Rows)[1]);

        var both = await Select(select with { Joins = [join with { Optional = true }] });
        Assert.Equal(["y", null], both.Rows.Select(r => r[1]));
        Assert.Null(both.Exact(1, 1));
    }

    [Fact]
    public async Task Limits_AndConditions()
    {
        _ = ConnectionString;
        var name = NewTable("Many", "n int NOT NULL PRIMARY KEY, t varchar(20)");
        Execute($"INSERT INTO {Q(name)} VALUES (1, 'a%b'), (2, 'axb'), (3, 'a_c'), (4, NULL), (5, 'A!d')");
        var columns = (await Catalog()).Find(Schema, name)!.Columns;
        var n = new SqlSelectColumn(0, columns[0]);
        var select = new SqlSelect(Schema, name, [n]) { OrderBy = [(n, true)] };

        async Task<string> Where(int column, SqlComparison comparison, params string[] values) => string.Join(",", (await Select(select with
        {
            Conditions = [new SqlCondition(0, columns[column], comparison, [.. values.Select(v => SqlExactValue.Parse(Dialect, columns[column], v))])],
        })).Rows.Select(r => Convert.ToInt64(r[0])));

        Assert.Equal((2, true), await Page(2));
        Assert.Equal((5, false), await Page(5));
        Assert.Equal("1", await Where(1, SqlComparison.StartsWith, "a%"));
        Assert.Equal("3", await Where(1, SqlComparison.StartsWith, "a_"));
        Assert.Equal("5", await Where(1, SqlComparison.StartsWith, "A!"));
        Assert.Equal("4", await Where(1, SqlComparison.IsNull));
        Assert.Equal("5,4", await Where(0, SqlComparison.Greater, "3"));
        Assert.Equal("3,1", await Where(0, SqlComparison.Equal, "1", "3"));
        Assert.Equal("5,4,2", await Where(0, SqlComparison.NotEqual, "1", "3"));
        Assert.Equal("", await Where(1, SqlComparison.Equal, "' OR '1'='1"));

        async Task<(int, bool)> Page(int limit)
        {
            var rows = await Select(select with { Limit = limit });
            return (rows.Rows.Count, rows.Truncated);
        }
    }

    [Fact]
    public async Task ReadOnly_CannotBeEscaped()
    {
        _ = ConnectionString;
        var name = NewTable("Safe", "n int");
        Execute($"INSERT INTO {Q(name)} VALUES (1)");
        foreach (var sql in new[]
        {
            $"DELETE FROM {Q(name)}", $"COMMIT; DELETE FROM {Q(name)}", $"SELECT 1; /* x */ cOmMiT --\n; DELETE FROM {Q(name)}",
            $"WITH a AS (SELECT 1 AS b) DELETE FROM {Q(name)}", $"SELECT * INTO b FROM {Q(name)}", "CALL p()", "EXEC p", "p",
        })
        {
            await Assert.ThrowsAsync<SqlReadOnlyException>(() => SqlExecutor.QueryAsync(Dialect, Settings, sql, new Dictionary<string, WorldValue>(), TimeProvider.System, TestContext.Current.CancellationToken));
        }
        Assert.Single((await Select(new SqlSelect(Schema, name, [new SqlSelectColumn(0, Number)]))).Rows);
    }

    [Fact]
    public async Task Cancel_StopsTheServer()
    {
        _ = ConnectionString;
        if (SlowQuery is null)
        {
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SqlExecutor.SelectAsync(Dialect, Settings, new SqlSelect(Schema, "none", [new SqlSelectColumn(0, Number)]), cancelled.Token));
            return;
        }
        using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<Exception>(() => SqlExecutor.QueryAsync(Dialect, Settings, SlowQuery, new Dictionary<string, WorldValue>(), TimeProvider.System, soon.Token));
        Assert.True(soon.IsCancellationRequested);
    }
}
