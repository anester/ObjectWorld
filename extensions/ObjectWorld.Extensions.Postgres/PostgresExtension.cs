using System.Data;
using System.Data.Common;
using Npgsql;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Postgres.PostgresExtension))]

namespace ObjectWorld.Extensions.Postgres;

public sealed class PostgresExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
            SqlTypes.RegisterConnector(builder, new PostgresDialect(), "pg", "PostgreSQL",
                (world, id) => new PgConnectionObject(world, id),
                (world, id) => new PgQueryObject(world, id),
                "ObjectWorld.Extensions.Postgres");
        builder.AddHelpResources(typeof(PostgresExtension).Assembly);
    }
}

public sealed class PostgresDialect : SqlDialect
{
    public override string Name => "PostgreSQL";

    public override string ServerVersionQuery => "SELECT version()";

    public override string ReadOnlyGuarantee => "Only statements that read are sent, in a READ ONLY transaction in which the server refuses writes too.";

    public override SqlTextRules TextRules { get; } = new() { StatementsNeedSemicolons = true, DollarStrings = true, EscapeStrings = true };

    public override DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);

    private const string Readable = "c.relkind IN ('r', 'p', 'v', 'm', 'f') AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\\_%'";

    public override string SchemaQuery => $"""
        SELECT n.nspname::text, c.relname::text, CASE WHEN c.relkind IN ('v', 'm') THEN 'VIEW' ELSE 'BASE TABLE' END, a.attname::text,
               format_type(b.oid, NULL),
               CASE WHEN b.typname IN ('varchar', 'bpchar') AND m.typmod > 0 THEN m.typmod - 4 END,
               CASE WHEN b.typname = 'numeric' AND m.typmod > 0 THEN ((m.typmod - 4) >> 16) & 65535 END,
               CASE WHEN b.typname = 'numeric' AND m.typmod > 0 THEN (m.typmod - 4) & 2047
                    WHEN b.typname IN ('time', 'timetz', 'timestamp', 'timestamptz') AND m.typmod >= 0 THEN m.typmod END,
               CASE WHEN a.attnotnull THEN 0 ELSE 1 END, CASE WHEN a.attgenerated <> '' THEN 1 ELSE 0 END
        FROM pg_catalog.pg_class c
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
        JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
        JOIN pg_catalog.pg_type b ON b.oid = CASE WHEN t.typtype = 'd' THEN t.typbasetype ELSE t.oid END
        CROSS JOIN LATERAL (SELECT CASE WHEN t.typtype = 'd' THEN t.typtypmod ELSE a.atttypmod END AS typmod) m
        WHERE {Readable} AND has_table_privilege(c.oid, 'SELECT')
        ORDER BY n.nspname, c.relname, a.attnum
        """;

    public override string? KeysQuery => $"""
        SELECT n.nspname::text, c.relname::text, i.relname::text,
               CASE WHEN x.indisprimary THEN 'PRIMARY' WHEN x.indisunique AND x.indpred IS NULL THEN 'UNIQUE' ELSE 'INDEX' END, a.attname::text
        FROM pg_catalog.pg_index x
        JOIN pg_catalog.pg_class c ON c.oid = x.indrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_catalog.pg_class i ON i.oid = x.indexrelid
        CROSS JOIN LATERAL unnest(x.indkey) WITH ORDINALITY AS k(attnum, place)
        JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
        WHERE {Readable} AND x.indisvalid AND x.indexprs IS NULL AND k.place <= x.indnkeyatts AND has_table_privilege(c.oid, 'SELECT')
        ORDER BY n.nspname, c.relname, i.relname, k.place
        """;

    public override string? ForeignKeysQuery => $"""
        SELECT f.conname::text, n.nspname::text, c.relname::text, a.attname::text, rn.nspname::text, rc.relname::text, ra.attname::text
        FROM pg_catalog.pg_constraint f
        JOIN pg_catalog.pg_class c ON c.oid = f.conrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        JOIN pg_catalog.pg_class rc ON rc.oid = f.confrelid
        JOIN pg_catalog.pg_namespace rn ON rn.oid = rc.relnamespace
        CROSS JOIN LATERAL unnest(f.conkey, f.confkey) WITH ORDINALITY AS k(source, target, place)
        JOIN pg_catalog.pg_attribute a ON a.attrelid = f.conrelid AND a.attnum = k.source
        JOIN pg_catalog.pg_attribute ra ON ra.attrelid = f.confrelid AND ra.attnum = k.target
        WHERE f.contype = 'f' AND f.conparentid = 0 AND {Readable}
              AND has_table_privilege(c.oid, 'SELECT') AND has_table_privilege(rc.oid, 'SELECT')
        ORDER BY n.nspname, c.relname, f.conname, k.place
        """;

    public override string? CatalogNotesQuery => $"""
        SELECT 'Left out, because this login may not read them: ' || count(*) || ' tables and views.'
        FROM pg_catalog.pg_class c
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        WHERE {Readable} AND NOT has_table_privilege(c.oid, 'SELECT')
        HAVING count(*) > 0
        """;

    /// <summary>A number without a declared size, or with more digits than a .NET decimal holds.</summary>
    private bool TravelsAsText(SqlColumnInfo column) =>
        KindOf(column) == SqlValueKind.Other || (column.DataType == "numeric" && (column.Precision is null || SqlExactValue.IsWide(column)));

    /// <summary>PostgreSQL's money is text in the format of the server's language.</summary>
    public override SqlValueKind KindOf(SqlColumnInfo column) => column.DataType == "money" ? SqlValueKind.Other : base.KindOf(column);

    public override string SelectExpression(SqlColumnInfo column, string name) => TravelsAsText(column) ? $"{name}::text" : name;

    /// <summary>Types the driver doesn't know are compared as text.</summary>
    public override string ConditionExpression(SqlColumnInfo column, string name) => KindOf(column) == SqlValueKind.Other ? $"{name}::text" : name;

    /// <summary>Compared as <c>text</c>, a <c>character</c> column would lose the spaces at its end.</summary>
    public override string ParameterExpression(SqlColumnInfo column, string parameter) =>
        column.DataType == "character" ? $"CAST({parameter} AS bpchar)"
        : column.DataType == "numeric" && TravelsAsText(column) ? $"CAST({parameter} AS numeric)"
        : parameter;

    public override void SetExactValue(DbParameter parameter, SqlColumnInfo column, object value)
    {
        if (TravelsAsText(column))
            parameter.Value = value is string text ? text : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        else
            base.SetExactValue(parameter, column, value);
    }

    public override string Literal(SqlColumnInfo column, object value) =>
        value is byte[] bytes ? $"'\\x{Convert.ToHexString(bytes)}'::bytea" : base.Literal(column, value);

    public override async Task LimitLockWaitAsync(DbConnection connection, DbTransaction transaction, int seconds, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SET LOCAL lock_timeout = '{seconds}s'";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The server rejects writes in a READ ONLY transaction, so read-only is enforced by PostgreSQL itself.</summary>
    public override async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SET TRANSACTION READ ONLY";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return transaction;
    }

    /// <summary>Asks the server: once the transaction has ended, a new one isn't read-only.</summary>
    public override async Task<bool> IsTransactionOpenAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW transaction_read_only";
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is "on";
    }
}

public sealed class PgConnectionObject(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);

public sealed class PgQueryObject(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);
