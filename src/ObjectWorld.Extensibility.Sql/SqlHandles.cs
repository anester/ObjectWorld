using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using System.Text.RegularExpressions;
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

    /// <summary>Keeps queries from writing while this is on.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>Lets queries call procedures while <see cref="ReadOnly"/> is on. A procedure can change data for good.</summary>
    public bool AllowProcedures
    {
        get => GetBool("allowProcedures");
        set => Set("allowProcedures", WorldValue.Of(value));
    }

    /// <summary>Which one this is, such as Development or Production; pages show it.</summary>
    public string Environment
    {
        get => GetString("environment");
        set => Set("environment", WorldValue.Of(value));
    }

    /// <summary>The colour the environment is shown in: a name, or #RRGGBB.</summary>
    public string EnvironmentColor
    {
        get => GetString("environmentColor");
        set => Set("environmentColor", WorldValue.Of(value));
    }

    /// <summary>Seconds a query may run before it is cancelled.</summary>
    public long CommandTimeoutSeconds
    {
        get => GetInt("commandTimeoutSec");
        set => Set("commandTimeoutSec", WorldValue.Of(value));
    }

    /// <summary>Results are cut off after this many rows.</summary>
    public long MaxRows
    {
        get => GetInt("maxRows");
        set => Set("maxRows", WorldValue.Of(value));
    }

    /// <summary>Reported by the last test; empty before.</summary>
    public string ServerVersion => GetString("serverVersion");

    /// <summary>Connects and returns the server's version.</summary>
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
    /// <summary>The statement; use @name for parameters.</summary>
    public string Sql
    {
        get => GetString("sql");
        set => Set("sql", WorldValue.Of(value));
    }

    /// <summary>Parameter values by name.</summary>
    public IReadOnlyDictionary<string, WorldValue> Parameters =>
        GetProperty("parameters") is MapValue map ? map.Entries : new Dictionary<string, WorldValue>();

    /// <summary>Sets one saved parameter value (<c>@name</c> in the SQL).</summary>
    public void SetParameter([CompletionNames(typeof(SqlParameterNames))] string name, object? value)
    {
        var entries = Parameters.ToDictionary(StringComparer.Ordinal);
        entries[name] = WorldValue.FromObject(value);
        Set("parameters", WorldValue.Map(entries));
    }

    /// <summary>The connection this query runs on.</summary>
    public ObjectId? Connection => TryGetReference("connection");

    /// <summary>Rows in the last result.</summary>
    public long RowCount => GetInt("rowCount");
    /// <summary>How long the last run took, in milliseconds.</summary>
    public long ElapsedMs => GetInt("elapsedMs");
    /// <summary>The last error, or empty after a success.</summary>
    public string LastError => GetString("lastError");
    /// <summary>When the query last ran, or null.</summary>
    public DateTimeOffset? LastRunAt => GetProperty("lastRunAt") is DateTimeValue t ? t.Value : null;

    /// <summary>The latest result, or null if it has not run since the world was opened.</summary>
    public DataResult? Result => World.GetRuntime<SqlQueryRuntime>(Id).Current;

    /// <summary>Runs the query and publishes its result.</summary>
    public Task<DataResult> RunAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlQueryRuntime>(Id).RunAsync(null, cancellationToken);

    /// <summary>Runs with some parameters overridden for this run only.</summary>
    public Task<DataResult> RunAsync(IReadOnlyDictionary<string, object?> parameters, CancellationToken cancellationToken = default) =>
        World.GetRuntime<SqlQueryRuntime>(Id).RunAsync(parameters.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value)), cancellationToken);
}

/// <summary>
/// The parameter names the code editor offers in <c>query.SetParameter("…")</c>: the saved parameters
/// and every <c>@name</c> in the query's SQL.
/// </summary>
public sealed partial class SqlParameterNames : ICompletionNameSource
{
    public IEnumerable<CompletionName> GetNames(ObjectSnapshot target)
    {
        var saved = target.Properties.TryGetValue("parameters", out var p) && p is MapValue map ? map.Entries : null;
        var names = new SortedSet<string>(saved?.Keys ?? [], StringComparer.Ordinal);
        if (target.Properties.TryGetValue("sql", out var sql) && sql is StringValue text)
            foreach (Match match in ParameterPattern().Matches(text.Value))
                names.Add(match.Groups[1].Value);
        return names.Select(n => new CompletionName(n, saved is not null && saved.ContainsKey(n) ? "saved parameter" : "used in the SQL"));
    }

    [GeneratedRegex(@"(?<!@)@([A-Za-z_][A-Za-z0-9_]*)")]
    private static partial Regex ParameterPattern();
}
