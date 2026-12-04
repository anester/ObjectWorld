using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>
/// Script handle for any SQL connector's connection (each connector registers a subclass).
/// <c>World.Find&lt;SqlConnectionObject&gt;("Orders DB")</c> works for SQL Server and PostgreSQL alike.
/// </summary>
public class SqlConnectionObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The name of the secret holding the connection string (not the string itself).</summary>
    public string ConnectionString
    {
        get => GetString("connectionString");
        set => Set("connectionString", WorldValue.Of(value));
    }

    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    public long CommandTimeoutSeconds
    {
        get => GetInt("commandTimeoutSec");
        set => Set("commandTimeoutSec", WorldValue.Of(value));
    }

    public long MaxRows
    {
        get => GetInt("maxRows");
        set => Set("maxRows", WorldValue.Of(value));
    }

    public string ServerVersion => GetString("serverVersion");

    public Task<string> TestAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlConnectionRuntime>(Id).TestAsync(cancellationToken);

    /// <summary>Lists the database's tables and views with their columns (always read-only).</summary>
    public Task<SqlSchema> GetSchemaAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlConnectionRuntime>(Id).GetSchemaAsync(cancellationToken);

    /// <summary>Runs ad-hoc SQL on this connection without a query object. Parameters: name → value.</summary>
    public async Task<DataResult> QueryAsync(string sql, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken cancellationToken = default)
    {
        var values = (parameters ?? new Dictionary<string, object?>()).ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value));
        return (await World.GetRuntime<SqlConnectionRuntime>(Id).QueryAsync(sql, values, cancellationToken)).Result;
    }
}

/// <summary>Script handle for any SQL connector's query (each connector registers a subclass).</summary>
public class SqlQueryObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Sql
    {
        get => GetString("sql");
        set => Set("sql", WorldValue.Of(value));
    }

    public IReadOnlyDictionary<string, WorldValue> Parameters =>
        GetProperty("parameters") is MapValue map ? map.Entries : new Dictionary<string, WorldValue>();

    /// <summary>Sets one saved parameter value (<c>@name</c> in the SQL).</summary>
    public void SetParameter(string name, object? value)
    {
        var entries = Parameters.ToDictionary(StringComparer.Ordinal);
        entries[name] = WorldValue.FromObject(value);
        Set("parameters", WorldValue.Map(entries));
    }

    /// <summary>The connection this query runs on.</summary>
    public ObjectId? Connection => TryGetReference("connection");

    public long RowCount => GetInt("rowCount");
    public long ElapsedMs => GetInt("elapsedMs");
    public string LastError => GetString("lastError");
    public DateTimeOffset? LastRunAt => GetProperty("lastRunAt") is DateTimeValue t ? t.Value : null;

    /// <summary>The latest result, or null if it has not run since the world was opened.</summary>
    public DataResult? Result => World.GetRuntime<SqlQueryRuntime>(Id).Current;

    public Task<DataResult> RunAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlQueryRuntime>(Id).RunAsync(null, cancellationToken);

    /// <summary>Runs with some parameters overridden for this run only.</summary>
    public Task<DataResult> RunAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlQueryRuntime>(Id).RunAsync(parameters.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value)), cancellationToken);
}
