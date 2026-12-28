using System.Data;
using System.Data.Common;
using System.Globalization;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>What differs between SQL databases: driver, read-only strategy, version query and type mapping.</summary>
public abstract class SqlDialect
{
    /// <summary>Display name, e.g. "SQL Server".</summary>
    public abstract string Name { get; }

    public abstract DbConnection CreateConnection(string connectionString);

    /// <summary>A query returning one row, one column describing the server, e.g. <c>SELECT @@VERSION</c>.</summary>
    public abstract string ServerVersionQuery { get; }

    /// <summary>
    /// Starts the transaction a read-only query runs in. The base implementation opens an ordinary
    /// transaction that <see cref="SqlExecutor"/> always rolls back; dialects that can make the
    /// server refuse writes (PostgreSQL) do so here.
    /// </summary>
    public virtual async Task<DbTransaction> BeginReadOnlyAsync(DbConnection connection, CancellationToken cancellationToken) =>
        await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

    /// <summary>How the server reads SQL text, for <see cref="SqlReadOnlyCheck"/>, which every read-only query passes first.</summary>
    public virtual SqlTextRules TextRules => new();

    /// <summary>
    /// Whether the transaction of a read-only query is still open after it. When it isn't, the query
    /// ended it, and what it did after that was kept.
    /// </summary>
    public virtual Task<bool> IsTransactionOpenAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(transaction.Connection is not null);

    /// <summary>How strongly <c>readOnly</c> is enforced, for the inspector and documentation.</summary>
    public virtual string ReadOnlyGuarantee =>
        "Only statements that read are sent, in a transaction that is always rolled back.";

    /// <summary>Parameter placeholder prefix used in SQL text; both supported drivers accept <c>@name</c>.</summary>
    public virtual string ParameterPrefix => "@";

    /// <summary>
    /// Lists user tables and views with their columns, one row per column, as
    /// <c>table_schema, table_name, table_type, column_name, data_type</c>, ordered by table then column position.
    /// Then, where known: length, precision, scale, nullable (0 or 1) and computed (0 or 1).
    /// </summary>
    public virtual string SchemaQuery => """
        SELECT c.TABLE_SCHEMA, c.TABLE_NAME, t.TABLE_TYPE, c.COLUMN_NAME, c.DATA_TYPE, c.CHARACTER_MAXIMUM_LENGTH,
               NULL, NULL, CASE c.IS_NULLABLE WHEN 'NO' THEN 0 ELSE 1 END
        FROM INFORMATION_SCHEMA.COLUMNS c
        JOIN INFORMATION_SCHEMA.TABLES t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
        WHERE c.TABLE_SCHEMA NOT IN ('information_schema', 'INFORMATION_SCHEMA', 'pg_catalog', 'sys')
        ORDER BY c.TABLE_SCHEMA, c.TABLE_NAME, c.ORDINAL_POSITION
        """;

    /// <summary>
    /// Lists keys and indexes, one row per column, as <c>schema, table, key name, kind, column</c>, with the columns of
    /// each in order. The kind is PRIMARY, UNIQUE, or INDEX for one that isn't unique or covers only some rows. Null: not known.
    /// </summary>
    public virtual string? KeysQuery => null;

    /// <summary>
    /// Lists foreign keys, one row per column, as <c>name, schema, table, column, target schema, target table, target
    /// column</c>, with the columns of each in order. Null: not known.
    /// </summary>
    public virtual string? ForeignKeysQuery => null;

    /// <summary>Returns one sentence per row about what the catalog leaves out, such as tables this login may not read; null for none.</summary>
    public virtual string? CatalogNotesQuery => null;

    /// <summary>Quotes an identifier so any name, including one with quotes in it, is safe in SQL text.</summary>
    public virtual string QuoteIdentifier(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>A query that returns the first <paramref name="rows"/> rows of a table.</summary>
    public virtual string SampleQuery(string schema, string table, int rows) =>
        $"SELECT * FROM {QuoteIdentifier(schema)}.{QuoteIdentifier(table)} LIMIT {rows}";

    /// <summary>Limits a query's rows: the beginning (given as <c>SELECT</c> or <c>SELECT DISTINCT</c>) and the end of its text.</summary>
    public virtual (string Select, string End) LimitRows(string select, long rows) => (select, $"\nLIMIT {rows.ToString(CultureInfo.InvariantCulture)}");

    /// <summary>What a column holds. Override for type names that mean something else here.</summary>
    public virtual SqlValueKind KindOf(SqlColumnInfo column) => SqlExactValue.CommonKind(column.DataType);

    /// <summary>How a built query selects a column. Where the driver would lose digits or fail, make it text here.</summary>
    /// <param name="name">The quoted name; the only part that isn't constant text.</param>
    public virtual string SelectExpression(SqlColumnInfo column, string name) => name;

    /// <summary>How a built query compares a column.</summary>
    public virtual string ConditionExpression(SqlColumnInfo column, string name) => name;

    /// <summary>How a built query compares with a parameter, for types the driver can't send as they are.</summary>
    public virtual string ParameterExpression(SqlColumnInfo column, string parameter) => parameter;

    /// <summary>Gives a parameter the type of its column and an exact value.</summary>
    public virtual void SetExactValue(DbParameter parameter, SqlColumnInfo column, object value)
    {
        SqlExactValue.SetType(parameter, column, KindOf(column));
        parameter.Value = value;
    }

    /// <summary>Writes a value into text that people see and copy. The application itself never sends such text.</summary>
    public virtual string Literal(SqlColumnInfo column, object value)
    {
        var text = new SqlExactValue(column, value).Text;
        var quoted = "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
        return KindOf(column) switch
        {
            SqlValueKind.Text => column.DataType.StartsWith("n", StringComparison.OrdinalIgnoreCase) ? "N" + quoted : quoted,
            SqlValueKind.Binary => text,
            SqlValueKind.Byte or SqlValueKind.Int16 or SqlValueKind.Int32 or SqlValueKind.Int64 or SqlValueKind.Decimal => text,
            SqlValueKind.Bool => $"CAST('{(text.ToLowerInvariant() is "true" or "1" ? 1 : 0)}' AS {column.DataType})",
            _ => $"CAST({quoted} AS {column.DataType})",
        };
    }

    /// <summary>Has the server give up on a locked row after some seconds, for the rest of this transaction. Nothing by default.</summary>
    public virtual Task LimitLockWaitAsync(DbConnection connection, DbTransaction transaction, int seconds, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Converts one non-null cell to a world value. Override for provider-specific types.</summary>
    public virtual WorldValue ToWorldValue(object value) => value switch
    {
        bool b => WorldValue.Of(b),
        byte or sbyte or short or ushort or int or uint or long => WorldValue.Of(Convert.ToInt64(value, CultureInfo.InvariantCulture)),
        ulong u => u <= long.MaxValue ? WorldValue.Of((long)u) : WorldValue.Of(u.ToString(CultureInfo.InvariantCulture)),
        float f => WorldValue.Of((double)f),
        double d => double.IsFinite(d) ? WorldValue.Of(d) : WorldValue.Of(d.ToString(CultureInfo.InvariantCulture)),
        // Decimals become doubles when that is exact enough to round-trip; otherwise text, so no digits are lost.
        decimal m => (decimal)(double)m == m ? WorldValue.Of((double)m) : WorldValue.Of(m.ToString(CultureInfo.InvariantCulture)),
        string s => WorldValue.Of(s),
        char c => WorldValue.Of(c.ToString()),
        Guid g => WorldValue.Of(g.ToString("D")),
        DateTimeOffset dto => WorldValue.Of(dto),
        // Naive date-times (no zone) are treated as UTC, as documented.
        DateTime dt => WorldValue.Of(new DateTimeOffset(dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : DateTime.SpecifyKind(dt, DateTimeKind.Utc))),
        DateOnly date => WorldValue.Of(new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)),
        TimeOnly time => WorldValue.Of(time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)),
        TimeSpan span => WorldValue.Of(span.ToString("c", CultureInfo.InvariantCulture)),
        byte[] bytes => WorldValue.Of($"<binary {bytes.Length} bytes>"),
        Array array => WorldValue.List(array.Cast<object?>().Take(ValueLimits.MaxCollectionCount).Select(e => e is null or DBNull ? WorldValue.Null : ToWorldValue(e))),
        _ => WorldValue.Of(value.ToString()),
    };

    /// <summary>Converts a parameter value to what the driver expects.</summary>
    public virtual object ToParameterValue(WorldValue value) => value switch
    {
        NullValue => DBNull.Value,
        BoolValue b => b.Value,
        IntValue i => i.Value,
        DoubleValue d => d.Value,
        StringValue s => s.Value,
        DateTimeValue t => t.Value,
        _ => throw new ArgumentException($"{value.Kind} values cannot be used as SQL parameters."),
    };
}
