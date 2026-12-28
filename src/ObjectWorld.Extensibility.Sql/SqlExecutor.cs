using System.Data.Common;
using System.Diagnostics;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

public sealed record SqlSettings(string ConnectionString, bool ReadOnly, int CommandTimeoutSeconds, int MaxRows, bool AllowProcedures = false);

public sealed record SqlQueryOutcome(DataResult Result, TimeSpan Elapsed);

/// <summary>The rows of a person's own SELECT, as the driver gave them.</summary>
public sealed record SqlTextRows(IReadOnlyList<SqlColumnInfo> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, bool Truncated);

/// <summary>
/// Runs one query: open a pooled connection, optionally inside a read-only transaction, bind real
/// parameters (never concatenated into SQL), read the first result set into a capped
/// <see cref="DataResult"/>, and honour cancellation throughout.
/// </summary>
public static class SqlExecutor
{
    public static async Task<SqlQueryOutcome> QueryAsync(
        SqlDialect dialect,
        SqlSettings settings,
        string sql,
        IReadOnlyDictionary<string, WorldValue> parameters,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = await RunAsync(dialect, settings, sql, command =>
        {
            foreach (var (name, value) in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name.StartsWith(dialect.ParameterPrefix, StringComparison.Ordinal) ? name : dialect.ParameterPrefix + name;
                parameter.Value = dialect.ToParameterValue(value);
                command.Parameters.Add(parameter);
            }
        }, reader => ReadAsync(dialect, reader, settings.MaxRows, time, cancellationToken), lockWaitSeconds: null, cancellationToken).ConfigureAwait(false);
        return new SqlQueryOutcome(result, stopwatch.Elapsed);
    }

    /// <summary>How long a built query waits for a row that someone else has locked.</summary>
    public const int LockWaitSeconds = 5;

    /// <summary>Runs a built query. Always read-only, whatever the settings say, and it doesn't wait long for locks.</summary>
    public static Task<SqlRowSet> SelectAsync(SqlDialect dialect, SqlSettings settings, SqlSelect select, CancellationToken cancellationToken)
    {
        select = select with { Limit = Math.Min(select.Limit, settings.MaxRows) };
        var (sql, parameters) = select.ToSql(dialect);
        return RunAsync(dialect, settings with { ReadOnly = true, AllowProcedures = false }, sql, command =>
        {
            foreach (var (name, column, value) in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                dialect.SetExactValue(parameter, column, value);
                command.Parameters.Add(parameter);
            }
        }, reader => SqlRowSet.ReadAsync(select, reader, cancellationToken), LockWaitSeconds, cancellationToken);
    }

    /// <summary>
    /// Runs a person's own SELECT with typed parameters, and gives the values as the driver did. Always read-only.
    /// </summary>
    /// <param name="parameters">Names without prefix; a null value is NULL.</param>
    public static Task<SqlTextRows> ReadTextAsync(
        SqlDialect dialect, SqlSettings settings, string sql, IReadOnlyList<(string Name, SqlColumnInfo Column, object? Value)> parameters, int limit, CancellationToken cancellationToken) =>
        RunAsync(dialect, settings with { ReadOnly = true }, sql, command =>
        {
            foreach (var (name, column, value) in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = dialect.ParameterPrefix + name;
                if (value is null)
                    parameter.Value = DBNull.Value;
                else
                    dialect.SetExactValue(parameter, column, value);
                command.Parameters.Add(parameter);
            }
        }, async reader =>
        {
            var columns = UniqueColumnNames(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)).Select((n, i) => new SqlColumnInfo(n, reader.GetDataTypeName(i))).ToList();
            var rows = new List<IReadOnlyList<object?>>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (rows.Count == limit)
                    return new SqlTextRows(columns, rows, true);
                var row = new object?[columns.Count];
                for (var i = 0; i < row.Length; i++)
                    row[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return new SqlTextRows(columns, rows, false);
        }, LockWaitSeconds, cancellationToken);

    private static async Task<T> RunAsync<T>(
        SqlDialect dialect,
        SqlSettings settings,
        string sql,
        Action<DbCommand> addParameters,
        Func<DbDataReader, Task<T>> read,
        int? lockWaitSeconds,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(sql))
            throw new InvalidOperationException("The query has no SQL.");
        if (settings.ReadOnly)
            SqlReadOnlyCheck.Check(sql, dialect.TextRules, settings.AllowProcedures);

        await using var connection = dialect.CreateConnection(settings.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        DbTransaction? transaction = settings.ReadOnly ? await dialect.BeginReadOnlyAsync(connection, cancellationToken).ConfigureAwait(false) : null;
        try
        {
            if (transaction is not null && lockWaitSeconds is { } seconds)
                await dialect.LimitLockWaitAsync(connection, transaction, seconds, cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = settings.CommandTimeoutSeconds;
            command.Transaction = transaction;
            addParameters(command);

            T result;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                result = await read(reader).ConfigureAwait(false);
            if (transaction is not null)
                await EndReadOnlyAsync(dialect, connection, transaction, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            if (transaction is not null)
            {
                // Read-only: never commit. After a success it is rolled back already, and this does nothing.
                try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) when (ex is DbException or InvalidOperationException) { /* connection already broken */ }
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>The second guard after <see cref="SqlReadOnlyCheck"/>: rolls back, and says so when there was nothing left to roll back.</summary>
    private static async Task EndReadOnlyAsync(SqlDialect dialect, DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var open = await dialect.IsTransactionOpenAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (open)
        {
            try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is DbException or InvalidOperationException)
            {
                // A lost connection is rolled back by the server.
                open = connection.State != System.Data.ConnectionState.Open;
            }
        }
        if (!open)
            throw new SqlReadOnlyException("This connection is read-only, but the query ended the transaction that protects the data. Anything it changed after that was kept: check the data, and the procedures and functions the query calls.");
    }

    /// <summary>Reads the first result set. Statements without a result set yield an empty result.</summary>
    public static async Task<DataResult> ReadAsync(SqlDialect dialect, DbDataReader reader, int maxRows, TimeProvider time, CancellationToken cancellationToken)
    {
        if (reader.FieldCount == 0)
            return new DataResultBuilder([]).Build(time.GetUtcNow());

        var names = UniqueColumnNames(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
        var builder = new DataResultBuilder(names.Select(n => new DataColumn(n, ValueKind.Null)), maxRows);
        var row = new WorldValue[reader.FieldCount];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (builder.IsFull)
            {
                builder.AddRow(row); // marks the result truncated
                break;
            }
            for (var i = 0; i < row.Length; i++)
                row[i] = await reader.IsDBNullAsync(i, cancellationToken).ConfigureAwait(false) ? WorldValue.Null : dialect.ToWorldValue(reader.GetValue(i));
            builder.AddRow(row);
        }
        return builder.Build(time.GetUtcNow());
    }

    /// <summary>Unnamed or repeated columns (e.g. <c>SELECT 1, 1</c>) get distinct names: column1, value, value_2.</summary>
    internal static List<string> UniqueColumnNames(IEnumerable<string> names)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (raw, index) in names.Select((n, i) => (n, i)))
        {
            var name = string.IsNullOrWhiteSpace(raw) ? $"column{index + 1}" : raw;
            var candidate = name;
            for (var n = 2; !seen.Add(candidate); n++)
                candidate = $"{name}_{n}";
            result.Add(candidate);
        }
        return result;
    }
}
