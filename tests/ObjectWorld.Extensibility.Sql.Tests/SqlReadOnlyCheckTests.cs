using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Sql.Tests;

/// <summary>Spec 44.1: what a read-only connection sends to the server, and what it refuses.</summary>
public sealed class SqlReadOnlyCheckTests
{
    /// <summary>No semicolon needed between statements, names in brackets, procedures by their bare name.</summary>
    private static readonly SqlTextRules Loose = new() { BracketNames = true, ProcedureWords = ["EXEC", "EXECUTE"], BareProcedureCalls = true };

    /// <summary>Semicolons needed, strings between dollar signs and with backslashes.</summary>
    private static readonly SqlTextRules Dollar = new() { StatementsNeedSemicolons = true, DollarStrings = true, EscapeStrings = true };

    private static SqlReadOnlyException Refused(string sql, SqlTextRules rules, bool allowProcedures = false) =>
        Assert.Throws<SqlReadOnlyException>(() => SqlReadOnlyCheck.Check(sql, rules, allowProcedures));

    [Theory]
    [InlineData("SELECT * FROM orders")]
    [InlineData("  select 1 ; select 2 ; ")]
    [InlineData(";WITH o AS (SELECT * FROM orders) SELECT * FROM o")]
    [InlineData("(SELECT 1) UNION (SELECT 2)")]
    [InlineData("VALUES (1), (2)")]
    [InlineData("SELECT 'COMMIT; DELETE FROM orders'")]
    [InlineData("SELECT 'it''s; DROP TABLE orders'")]
    [InlineData("SELECT \"delete\", o.update, \"a\"\"; COMMIT\" FROM orders o")]
    [InlineData("SELECT 1 -- COMMIT; DELETE FROM orders\r\n + 1")]
    [InlineData("SELECT 1 /* COMMIT /* nested */ DELETE */ + 1")]
    [InlineData("SELECT updated, deleted_at, inserted FROM orders WHERE id = @update")]
    [InlineData("SELECT * FROM a INNER MERGE JOIN b ON a.id = b.id")]
    [InlineData("SELECT 1.5e3, .5, 0xFF, 12")]
    [InlineData("SELECT name FROM größen WHERE straße = 'ü'")]
    public void Reading_IsAllowed_InEveryDialect(string sql)
    {
        SqlReadOnlyCheck.Check(sql, Loose, allowProcedures: false);
        SqlReadOnlyCheck.Check(sql, Dollar, allowProcedures: false);
    }

    [Theory]
    [InlineData("DECLARE @n int = 1; SET @n = 2; SELECT @n")]
    [InlineData("DECLARE @n int = 1 SET @n = 2 SELECT @n")]
    [InlineData("SELECT [delete], [a]]; COMMIT] FROM [update]")]
    [InlineData("SELECT * FROM orders ORDER BY id OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY")]
    [InlineData("SELECT * FROM orders WITH (NOLOCK) OPTION (USE HINT('X'), MERGE JOIN)")]
    [InlineData(@"SELECT 'C:\' AS folder")]
    public void Reading_IsAllowed_WithoutSemicolons(string sql) => SqlReadOnlyCheck.Check(sql, Loose, allowProcedures: false);

    [Theory]
    [InlineData("EXPLAIN SELECT 1")]
    [InlineData("EXPLAIN (COSTS off, FORMAT json) SELECT 1")]
    [InlineData("EXPLAIN VERBOSE WITH a AS (SELECT 1) SELECT * FROM a")]
    [InlineData("SELECT $$COMMIT; DELETE$$, $a$ $$ ; DROP $a$")]
    [InlineData(@"SELECT E'it\'s; COMMIT', E'\\'")]
    [InlineData("SELECT comment, start, call, lock FROM orders WHERE id = @id AND tags[1] = $1")]
    [InlineData("SELECT a::text, a->>'delete' FROM orders")]
    public void Reading_IsAllowed_WithSemicolons(string sql) => SqlReadOnlyCheck.Check(sql, Dollar, allowProcedures: false);

    [Theory]
    [InlineData("COMMIT; DELETE FROM orders", "COMMIT")]
    [InlineData("SELECT 1; COMMIT; DELETE FROM orders", "COMMIT")]
    [InlineData("SELECT 1;/**/cOmMiT\t;DELETE FROM orders", "COMMIT")]
    [InlineData("/* a */ -- b\n ROLLBACK", "ROLLBACK")]
    [InlineData("END", "END")]
    [InlineData("BEGIN", "BEGIN")]
    [InlineData("SAVEPOINT a", "SAVEPOINT")]
    [InlineData("INSERT INTO orders VALUES (1)", "INSERT")]
    [InlineData("(DELETE FROM orders)", "DELETE")]
    [InlineData("WITH gone AS (DELETE FROM orders RETURNING *) SELECT * FROM gone", "DELETE")]
    [InlineData("WITH o AS (SELECT 1) UPDATE orders SET total = 0", "UPDATE")]
    [InlineData("WITH o AS (SELECT 1) MERGE INTO orders USING o ON 1 = 1", "MERGE")]
    [InlineData("SELECT * INTO copy FROM orders", "INTO")]
    [InlineData("SELECT * FROM orders FOR UPDATE", "UPDATE")]
    [InlineData("SELECT 1.DELETE FROM orders", "DELETE")]
    [InlineData("SELECT 1DELETE FROM orders", "DELETE")]
    [InlineData("SELECT 1eDELETE FROM orders", "DELETE")]
    [InlineData("SELECT ''DELETE FROM orders", "DELETE")]
    [InlineData("SELECT $DELETE FROM orders", "DELETE")]
    [InlineData("SELECT 1 ＤＥＬＥＴＥ FROM orders", "DELETE")]
    [InlineData("DROP TABLE orders", "DROP")]
    [InlineData("TRUNCATE TABLE orders", "TRUNCATE")]
    [InlineData("SET TRANSACTION READ WRITE", "SET")]
    [InlineData("EXPLAIN ANALYZE SELECT 1", "ANALYZE")]
    [InlineData("EXPLAIN (COSTS off, ANALYZE) SELECT 1", "ANALYZE")]
    [InlineData("EXPLAIN DROP TABLE orders", "DROP")]
    [InlineData("PREPARE a AS SELECT 1", "PREPARE")]
    [InlineData("'a'", "a")]
    public void Writing_IsRefused_InEveryDialect(string sql, string word)
    {
        Assert.Contains(word, Refused(sql, Loose).Message, StringComparison.Ordinal);
        Assert.Contains(word, Refused(sql, Dollar).Message, StringComparison.Ordinal);
        Refused(sql, Loose, allowProcedures: word != "PREPARE"); // allowing procedures allows nothing else
    }

    [Theory]
    [InlineData("SELECT 1 COMMIT DELETE FROM orders", "COMMIT")]
    [InlineData("SELECT 1 DROP TABLE orders", "DROP")]
    [InlineData("SELECT 1 SET IMPLICIT_TRANSACTIONS OFF", "SET")]
    [InlineData("DECLARE @x int EXEC p", "EXEC")]
    [InlineData("SELECT * FROM OPENQUERY(other, 'DELETE FROM orders')", "OPENQUERY")]
    [InlineData("SELECT NEXT VALUE FOR numbers", "NEXT VALUE")]
    [InlineData("SELECT 1 AS a DISABLE TRIGGER t ON orders", "DISABLE TRIGGER")]
    [InlineData("SELECT * FROM a..DELETE FROM orders", "DELETE")]
    public void Writing_IsRefused_WithoutSemicolons(string sql, string word) =>
        Assert.Contains(word, Refused(sql, Loose).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("SELECT 'a")]
    [InlineData("SELECT [a")]
    [InlineData("SELECT 1 /* a /* b */ DELETE")]
    [InlineData("SELECT 1 -- a\rDELETE FROM orders")]
    [InlineData("SELECT 1 -- a\u2028DELETE FROM orders")]
    [InlineData("SELECT 1\0DELETE FROM orders")]
    [InlineData("SELECT 1\u200BDELETE FROM orders")]
    [InlineData("SELECT `a`")]
    public void WhatServersCouldReadDifferently_IsRefused(string sql) => Assert.Contains("can't be checked", Refused(sql, Loose).Message);

    [Theory]
    [InlineData(@"SELECT '\'; COMMIT; DELETE FROM orders; --'")]
    [InlineData("SELECT $a$ COMMIT")]
    [InlineData("SELECT 1 @$$ ' $$; COMMIT; DELETE FROM orders --'")]
    [InlineData("SELECT @a$$ ' $$; COMMIT; DELETE FROM orders --'")]
    public void DollarAndBackslashStrings_CannotHideAStatement(string sql) => Refused(sql, Dollar);

    [Theory]
    [InlineData("EXEC dbo.report 1")]
    [InlineData("execute report")]
    [InlineData("dbo.report 1, 2")]
    [InlineData("[dbo].[report]")]
    [InlineData("DECLARE @r int; EXEC @r = report")]
    public void Procedures_NeedThePermission(string sql)
    {
        Assert.Contains("allowProcedures", Refused(sql, Loose).Message);
        SqlReadOnlyCheck.Check(sql, Loose, allowProcedures: true);
    }

    [Fact]
    public void Procedures_AreCalledByName_AndOnlyAsTheDialectDoes()
    {
        Refused("EXEC ('DELETE FROM orders')", Loose, allowProcedures: true);
        Refused("SELECT 1; report", Loose, allowProcedures: true);

        Assert.Contains("allowProcedures", Refused("CALL report()", Dollar).Message);
        SqlReadOnlyCheck.Check("CALL report()", Dollar, allowProcedures: true);
        Refused("report", Dollar, allowProcedures: true);
        Refused("EXECUTE report", Dollar, allowProcedures: true);
    }

    [Fact]
    public void NoStatement_IsRefused() => Refused(" ; -- nothing", Loose);

    // ---- The second guard: the transaction ----

    private sealed class EndsTransaction(bool reportsIt) : SqliteDialect
    {
        public override async Task<bool> IsTransactionOpenAsync(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction, CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "COMMIT";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return !reportsIt;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // then the rollback finds out
    public async Task TransactionThatEnded_IsAnError(bool reportsIt)
    {
        using var f = new SqliteFixture();
        var error = await Assert.ThrowsAsync<SqlReadOnlyException>(() => SqlExecutor.QueryAsync(new EndsTransaction(reportsIt),
            new SqlSettings(f.ConnectionString, ReadOnly: true, 30, 100), "SELECT 1", new Dictionary<string, WorldValue>(), TimeProvider.System, CancellationToken.None));
        Assert.Contains("ended the transaction", error.Message);
    }

    [Fact]
    public void Connection_AllowsProcedures_OnlyWhenAsked()
    {
        using var f = new SqliteFixture();
        var (connection, query) = f.CreateObjects("CALL report()");
        Assert.False(connection.AllowProcedures);
        Assert.Throws<SqlReadOnlyException>(() => f.Run(ct => query.RunAsync(ct)));
        Assert.Contains("allowProcedures", query.LastError);

        connection.AllowProcedures = true;
        Assert.ThrowsAny<System.Data.Common.DbException>(() => f.Run(ct => query.RunAsync(ct))); // sent; SQLite has no procedures
    }
}
