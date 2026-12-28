using System.Data.Common;
using System.Data.SqlTypes;
using Microsoft.Data.SqlClient;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.MsSql.MsSqlExtension))]

namespace ObjectWorld.Extensions.MsSql;

public sealed class MsSqlExtension : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
            SqlTypes.RegisterConnector(builder, new MsSqlDialect(), "mssql", "SQL Server",
                (world, id) => new MsSqlConnectionObject(world, id),
                (world, id) => new MsSqlQueryObject(world, id),
                "ObjectWorld.Extensions.MsSql");
        builder.AddHelpResources(typeof(MsSqlExtension).Assembly);
    }
}

/// <summary>
/// SQL Server cannot make a session refuse writes, so the check of the text is the main guard; the
/// transaction that is always rolled back (the base behavior) is the second.
/// </summary>
public sealed class MsSqlDialect : SqlDialect
{
    public override string Name => "SQL Server";

    public override string ServerVersionQuery => "SELECT @@VERSION";

    public override SqlTextRules TextRules { get; } = new() { BracketNames = true, ProcedureWords = ["EXEC", "EXECUTE"], BareProcedureCalls = true };

    public override DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);

    public override string SchemaQuery => """
        SELECT s.name, o.name, CASE o.type WHEN 'V' THEN 'VIEW' ELSE 'BASE TABLE' END, c.name, COALESCE(t.name, TYPE_NAME(c.user_type_id)),
               CASE WHEN t.name NOT IN ('char', 'varchar', 'binary', 'varbinary', 'nchar', 'nvarchar') OR c.max_length = -1 THEN NULL
                    WHEN t.name IN ('nchar', 'nvarchar') THEN c.max_length / 2 ELSE c.max_length END,
               CASE WHEN t.name IN ('decimal', 'numeric') THEN c.precision END,
               CASE WHEN t.name IN ('decimal', 'numeric', 'datetime2', 'datetimeoffset', 'time') THEN c.scale END,
               c.is_nullable, c.is_computed
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.columns c ON c.object_id = o.object_id
        LEFT JOIN sys.types t ON t.user_type_id = c.system_type_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
        ORDER BY s.name, o.name, c.column_id
        """;

    public override string? KeysQuery => """
        SELECT s.name, o.name, i.name,
               CASE WHEN i.is_primary_key = 1 THEN 'PRIMARY' WHEN i.is_unique = 1 AND i.has_filter = 0 THEN 'UNIQUE' ELSE 'INDEX' END, c.name
        FROM sys.indexes i
        JOIN sys.objects o ON o.object_id = i.object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal > 0
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND i.is_hypothetical = 0 AND i.is_disabled = 0
        ORDER BY s.name, o.name, i.index_id, ic.key_ordinal
        """;

    public override string? ForeignKeysQuery => """
        SELECT f.name, s.name, o.name, c.name, rs.name, ro.name, rc.name
        FROM sys.foreign_keys f
        JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
        JOIN sys.objects o ON o.object_id = f.parent_object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        JOIN sys.columns c ON c.object_id = k.parent_object_id AND c.column_id = k.parent_column_id
        JOIN sys.objects ro ON ro.object_id = f.referenced_object_id
        JOIN sys.schemas rs ON rs.schema_id = ro.schema_id
        JOIN sys.columns rc ON rc.object_id = k.referenced_object_id AND rc.column_id = k.referenced_column_id
        ORDER BY s.name, o.name, f.name, k.constraint_column_id
        """;

    public override string QuoteIdentifier(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    public override (string Select, string End) LimitRows(string select, long rows) => ($"{select} TOP ({rows})", "");

    /// <summary>What sys.types calls <c>timestamp</c> is a row version, not a time.</summary>
    public override SqlValueKind KindOf(SqlColumnInfo column) => column.DataType == "timestamp" ? SqlValueKind.Binary : base.KindOf(column);

    /// <summary>A .NET decimal holds 28 digits, and SQL Server's up to 38: the long ones travel as text.</summary>
    public override string SelectExpression(SqlColumnInfo column, string name) => SqlExactValue.IsWide(column) ? $"CONVERT(varchar(41), {name})" : name;

    public override void SetExactValue(DbParameter parameter, SqlColumnInfo column, object value)
    {
        base.SetExactValue(parameter, column, value);
        if (SqlExactValue.IsWide(column) && value is string digits)
            parameter.Value = SqlDecimal.Parse(digits);
    }

    public override async Task LimitLockWaitAsync(DbConnection connection, DbTransaction transaction, int seconds, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SET LOCK_TIMEOUT {seconds * 1000}"; // the pool resets it for the next user
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public override string SampleQuery(string schema, string table, int rows) =>
        $"SELECT TOP ({rows}) * FROM {QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";
}

public sealed class MsSqlConnectionObject(WorldRuntime world, ObjectId id) : SqlConnectionObject(world, id);

public sealed class MsSqlQueryObject(WorldRuntime world, ObjectId id) : SqlQueryObject(world, id);
