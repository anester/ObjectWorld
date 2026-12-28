using System.Data.Common;
using Microsoft.Data.Sqlite;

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

    public override Task LimitLockWaitAsync(DbConnection connection, DbTransaction transaction, int seconds, CancellationToken cancellationToken) =>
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
