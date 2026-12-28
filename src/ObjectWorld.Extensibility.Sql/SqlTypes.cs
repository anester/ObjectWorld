using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using static ObjectWorld.Core.Schema.PropertyDefinition;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>The property schemas shared by every SQL connector's connection and query types.</summary>
public static class SqlTypes
{
    public const string Completed = "Completed";
    public const string Failed = "Failed";

    /// <summary>Capability of every SQL connector's connection type; its runtime is a <see cref="SqlConnectionRuntime"/>.</summary>
    public const string ConnectionCapability = "sql-connection";

    public static ObjectTypeDefinition Connection(string key, string displayName, SqlDialect dialect) =>
        new(key, displayName, isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("connectionString", ValueKind.String, WorldValue.Of(""), validator: MaxLength(SecretNames.MaxLength))
            {
                Secret = true,
                Description = "Name of the secret holding the connection string. Add secrets under Tools → Secrets; prefer a login that can only read.",
            },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = $"Keep data safe from queries that write. {dialect.ReadOnlyGuarantee}",
            },
            new PropertyDefinition("allowProcedures", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Let queries call procedures while readOnly is on. A procedure can commit by itself, so what it changes can stay: turn this on only for procedures you trust.",
            },
            new PropertyDefinition("environment", ValueKind.String, WorldValue.Of(""), validator: MaxLength(100))
            {
                Description = "Which one this is, such as Development or Production. Record explorers and data pages always show it. With production, they ask before anything that is heavy for the server.",
            },
            new PropertyDefinition("environmentColor", ValueKind.String, WorldValue.Of(""), validator: MaxLength(30))
            {
                DisplayName = "Environment colour",
                Description = "The colour it is shown in: a name such as firebrick, or #RRGGBB. Empty is gray.",
            },
            new PropertyDefinition("commandTimeoutSec", ValueKind.Int, WorldValue.Of(30L), validator: Range(1, 3600)) { Description = "Seconds a query may run before it is cancelled, 1 to 3600." },
            new PropertyDefinition("maxRows", ValueKind.Int, WorldValue.Of(100_000L), validator: Range(1, 1_000_000))
            {
                Description = "Results are cut off after this many rows and marked truncated.",
            },
            new PropertyDefinition("serverVersion", ValueKind.String, WorldValue.Of(""), persisted: false)
            {
                Description = "Reported by the last successful Test connection.",
            },
        ])
        {
            Category = "Data",
            Capabilities = [ConnectionCapability, DataSources.ConnectionCapability],
            Icon = "Database",
        };

    public static ObjectTypeDefinition Query(string key, string displayName, string connectionKey) =>
        new(key, displayName, isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("sql", ValueKind.String, WorldValue.Of(""), validator: MaxLength(1_000_000))
            {
                Multiline = true,
                Description = "The query. Reference parameters as @name; their values come from 'parameters', never from string concatenation.",
            },
            new PropertyDefinition("parameters", ValueKind.Map, WorldValue.Map([]))
            {
                Description = "Parameter values by name, used as @name in the SQL. Also settable from a script: query.SetParameter(\"status\", \"open\").",
            },
            .. DataSources.AutoRefreshProperties,
            new PropertyDefinition("lastRunAt", ValueKind.DateTime, WorldValue.Null, allowNull: true, persisted: false) { Description = "When the query last ran; not saved." },
            new PropertyDefinition("rowCount", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Rows in the last result; not saved." },
            new PropertyDefinition("elapsedMs", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "How long the last run took, in milliseconds; not saved." },
            new PropertyDefinition("lastError", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The last error, or empty after a success; not saved." },
        ],
        [Completed, Failed])
        {
            Category = "Data",
            Capabilities = [DataSources.Capability],
            Icon = "DatabaseSearch",
            ReferenceSlots = [new("connection") { Description = "The connection to run against.", TargetTypes = [connectionKey] }],
        };

    /// <summary>
    /// Registers a connector's connection and query types (<c>{prefix}.connection</c>, <c>{prefix}.query</c>)
    /// with the shared runtimes, the Test connection and Run actions, and script imports.
    /// </summary>
    /// <param name="scriptNamespace">The connector's namespace, so scripts can name its handle types.</param>
    public static void RegisterConnector<TConnection, TQuery>(
        IExtensionBuilder builder,
        SqlDialect dialect,
        string prefix,
        string displayPrefix,
        Func<WorldRuntime, ObjectId, TConnection> connectionHandle,
        Func<WorldRuntime, ObjectId, TQuery> queryHandle,
        string scriptNamespace)
        where TConnection : SqlConnectionObject
        where TQuery : SqlQueryObject
    {
        builder.AddType(Connection($"{prefix}.connection", $"{displayPrefix} connection", dialect))
            .WithHandle(connectionHandle)
            .WithRuntime(context => new SqlConnectionRuntime(context, dialect, $"{prefix}.query"))
            .WithAction<TConnection>("test", "Test connection", async (connection, ct) => await connection.TestAsync(ct));

        builder.AddType(Query($"{prefix}.query", $"{displayPrefix} query", $"{prefix}.connection"))
            .WithHandle(queryHandle)
            .WithRuntime(context => new SqlQueryRuntime(context))
            .WithAction<TQuery>("run", "Run", async (query, ct) => (await query.RunAsync(ct)).ToString());

        builder.AddScriptImport("ObjectWorld.Extensibility.Sql");
        builder.AddScriptImport(scriptNamespace);
    }
}
