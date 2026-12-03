using System.Data.Common;
using System.Diagnostics;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

public sealed record SqlSettings(string ConnectionString, bool ReadOnly, int CommandTimeoutSeconds, int MaxRows);

public sealed record SqlQueryOutcome(DataResult Result, TimeSpan Elapsed);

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
        if (string.IsNullOrWhiteSpace(sql))
            throw new InvalidOperationException("The query has no SQL.");

        var stopwatch = Stopwatch.StartNew();
        await using var connection = dialect.CreateConnection(settings.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        DbTransaction? transaction = settings.ReadOnly ? await dialect.BeginReadOnlyAsync(connection, cancellationToken).ConfigureAwait(false) : null;
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.CommandTimeout = settings.CommandTimeoutSeconds;
            command.Transaction = transaction;
            foreach (var (name, value) in parameters)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name.StartsWith(dialect.ParameterPrefix, StringComparison.Ordinal) ? name : dialect.ParameterPrefix + name;
                parameter.Value = dialect.ToParameterValue(value);
                command.Parameters.Add(parameter);
            }

            DataResult result;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                result = await ReadAsync(dialect, reader, settings.MaxRows, time, cancellationToken).ConfigureAwait(false);
            return new SqlQueryOutcome(result, stopwatch.Elapsed);
        }
        finally
        {
            if (transaction is not null)
            {
                // Read-only: never commit. Rolling back also covers dialects that cannot refuse writes.
                try { await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) when (ex is DbException or InvalidOperationException) { /* connection already broken */ }
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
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
    private static List<string> UniqueColumnNames(IEnumerable<string> names)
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
