using System.Diagnostics;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>
/// Runtime of a connection object: resolves the connection string secret when needed and runs
/// queries. Holds no open connection; each query takes one from the driver's pool, so nothing goes stale.
/// </summary>
public sealed class SqlConnectionRuntime(ObjectRuntimeContext context, SqlDialect dialect, string queryTypeKey) : ObjectRuntime(context)
{
    public SqlDialect Dialect { get; } = dialect;

    /// <summary>Current settings. Resolves the secret on every call, so a changed secret applies immediately.</summary>
    public SqlSettings Settings()
    {
        var snapshot = Context.World.GetSnapshot(Context.Id);
        var name = snapshot.GetProperty("connectionString").AsString();
        var label = $"{Dialect.Name} connection '{snapshot.Name ?? snapshot.TypeKey}'";
        return new SqlSettings(
            Context.Services.Secrets.GetRequired(name, label),
            snapshot.GetProperty("readOnly").AsBool(),
            (int)snapshot.GetProperty("commandTimeoutSec").AsInt(),
            (int)snapshot.GetProperty("maxRows").AsInt(),
            snapshot.GetProperty("allowProcedures").AsBool());
    }

    /// <summary>Opens a connection, asks the server for its version, and records it.</summary>
    public async Task<string> TestAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var settings = Settings();
        var stopwatch = Stopwatch.StartNew();
        await using var connection = Dialect.CreateConnection(settings.ConnectionString);
        await connection.OpenAsync(linked.Token).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = Dialect.ServerVersionQuery;
        command.CommandTimeout = settings.CommandTimeoutSeconds;
        var version = (await command.ExecuteScalarAsync(linked.Token).ConfigureAwait(false))?.ToString() ?? "unknown";
        var firstLine = version.Split('\n', 2)[0].Trim();
        Self.SetProperty("serverVersion", firstLine);
        return $"Connected to {Dialect.Name} in {stopwatch.ElapsedMilliseconds} ms ({(settings.ReadOnly ? "read-only" : "read-write")}): {firstLine}";
    }

    /// <summary>Column rows read at most by <see cref="GetSchemaAsync"/>; larger databases are marked truncated.</summary>
    public const int MaxSchemaColumns = 50_000;

    /// <summary>The query type that runs on this connection, e.g. <c>mssql.query</c>.</summary>
    public string QueryTypeKey { get; } = queryTypeKey;

    private (SqlSettings Settings, SqlSchema Schema)? _catalog;

    /// <summary>Reads the catalog: tables, views, columns, keys, indexes and foreign keys. Always read-only, whatever the connection's setting.</summary>
    public async Task<SqlSchema> GetSchemaAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var settings = Settings();
        var schema = await SqlCatalog.ReadAsync(Dialect, settings, Context.Services.Time, linked.Token).ConfigureAwait(false);
        _catalog = (settings, schema);
        return schema;
    }

    /// <summary>The catalog as last read by this connection, or read now. It stays until <see cref="GetSchemaAsync"/> reads it again.</summary>
    public async Task<SqlSchema> GetCachedSchemaAsync(CancellationToken cancellationToken)
    {
        EnsureTrusted();
        return _catalog is { } known && known.Settings.ConnectionString == Settings().ConnectionString
            ? known.Schema
            : await GetSchemaAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether <see cref="GetCachedSchemaAsync"/> would answer without reading anything.</summary>
    public bool HasCachedSchema => _catalog is not null && Context.Services.IsTrusted;

    /// <summary>False in a world that isn't trusted, or in safe mode: built queries are refused then.</summary>
    public bool IsTrusted => Context.Services.IsTrusted;

    /// <summary>What a person called this database, such as Development.</summary>
    public string Environment => Context.World.GetSnapshot(Context.Id).GetProperty("environment").AsString().Trim();

    /// <summary>Whether it is marked as the production database: anything heavy asks first.</summary>
    public bool IsProduction => string.Equals(Environment, "production", StringComparison.OrdinalIgnoreCase);

    private void EnsureTrusted()
    {
        if (!IsTrusted)
            throw new InvalidOperationException("This world isn't trusted, so it doesn't query databases. Trust it first.");
    }

    /// <summary>Built queries that run at once on one connection; more wait their turn.</summary>
    public const int MaxConcurrentSelects = 4;

    private readonly SemaphoreSlim _selects = new(MaxConcurrentSelects);

    /// <summary>Runs a built query: always read-only, a few at a time, and stopped on the server when cancelled.</summary>
    /// <param name="timeoutSeconds">A shorter time limit than the connection's.</param>
    public Task<SqlRowSet> SelectAsync(SqlSelect select, CancellationToken cancellationToken, int? timeoutSeconds = null) =>
        InTurnAsync((settings, ct) => SqlExecutor.SelectAsync(Dialect,
            timeoutSeconds is { } seconds ? settings with { CommandTimeoutSeconds = Math.Min(seconds, settings.CommandTimeoutSeconds) } : settings, select, ct), cancellationToken);

    /// <summary>Runs a person's own SELECT, with the same care as a built one.</summary>
    public Task<SqlTextRows> ReadTextAsync(string sql, IReadOnlyList<(string Name, SqlColumnInfo Column, object? Value)> parameters, int limit, CancellationToken cancellationToken) =>
        InTurnAsync((settings, ct) => SqlExecutor.ReadTextAsync(Dialect, settings, sql, parameters, Math.Min(limit, settings.MaxRows), ct), cancellationToken);

    private async Task<T> InTurnAsync<T>(Func<SqlSettings, CancellationToken, Task<T>> run, CancellationToken cancellationToken)
    {
        EnsureTrusted();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        await _selects.WaitAsync(linked.Token).ConfigureAwait(false);
        try { return await run(Settings(), linked.Token).ConfigureAwait(false); }
        finally { _selects.Release(); }
    }

    public async Task<SqlQueryOutcome> QueryAsync(string sql, IReadOnlyDictionary<string, WorldValue> parameters, CancellationToken cancellationToken, int? maxRows = null)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var settings = Settings();
        if (maxRows is { } cap)
            settings = settings with { MaxRows = Math.Min(cap, settings.MaxRows) };
        return await SqlExecutor.QueryAsync(Dialect, settings, sql, parameters, Context.Services.Time, linked.Token).ConfigureAwait(false);
    }
}

/// <summary>
/// Runtime of a query object: runs its SQL on the referenced connection, publishes the result to any
/// bound viewer, records runtime-only status, and raises Completed or Failed.
/// </summary>
public sealed class SqlQueryRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context), IRefreshable
{
    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken) => RunAsync(null, cancellationToken);

    /// <summary>Forgets the result, e.g. because the query runs on another database now.</summary>
    public void Clear() => Publish(null);

    public async Task<DataResult> RunAsync(IReadOnlyDictionary<string, WorldValue>? overrides, CancellationToken cancellationToken)
    {
        var snapshot = Context.World.GetSnapshot(Context.Id);
        var self = Self;
        try
        {
            if (!snapshot.References.TryGetValue("connection", out var connectionId))
                throw new InvalidOperationException("This query has no connection. Set its 'connection' reference, e.g. query.SetReference(\"connection\", db).");
            var connection = Context.World.GetRuntime<SqlConnectionRuntime>(connectionId);

            var parameters = new Dictionary<string, WorldValue>(StringComparer.Ordinal);
            if (snapshot.GetProperty("parameters") is MapValue stored)
            {
                foreach (var (name, value) in stored.Entries)
                    parameters[name] = value;
            }
            foreach (var (name, value) in overrides ?? new Dictionary<string, WorldValue>())
                parameters[name] = value;

            var outcome = await connection.QueryAsync(snapshot.GetProperty("sql").AsString(), parameters, cancellationToken).ConfigureAwait(false);
            Publish(outcome.Result);
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["lastRunAt"] = WorldValue.Of(Context.Services.Time.GetUtcNow()),
                ["rowCount"] = WorldValue.Of((long)outcome.Result.RowCount),
                ["elapsedMs"] = WorldValue.Of((long)outcome.Elapsed.TotalMilliseconds),
                ["lastError"] = WorldValue.Of(""),
            }));
            Context.Events.Raise(Context.Id, SqlTypes.Completed, WorldValue.FromObject(new Dictionary<string, object?>
            {
                ["rows"] = outcome.Result.RowCount,
                ["elapsedMs"] = (long)outcome.Elapsed.TotalMilliseconds,
                ["truncated"] = outcome.Result.Truncated,
            }));
            return outcome.Result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.World.IsClosed)
        {
            try
            {
                self.SetProperty("lastError", ex.Message);
            }
            catch (WorldException)
            {
                // The object went away while the query ran.
            }
            Context.Events.Raise(Context.Id, SqlTypes.Failed, WorldValue.FromObject(new Dictionary<string, object?> { ["message"] = ex.Message }));
            throw;
        }
    }
}
