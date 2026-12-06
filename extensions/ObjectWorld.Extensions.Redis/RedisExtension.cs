using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using static ObjectWorld.Core.Schema.PropertyDefinition;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Redis.RedisExtension))]

namespace ObjectWorld.Extensions.Redis;

public sealed class RedisExtension : IObjectWorldExtension
{
    public const string ConnectionKey = "redis.connection";
    public const string CommandKey = "redis.command";

    public static ObjectTypeDefinition Connection { get; } = new(ConnectionKey, "Redis connection", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("configuration", ValueKind.String, WorldValue.Of(""), validator: MaxLength(SecretNames.MaxLength))
            {
                Secret = true,
                Description = "Name of the secret holding the StackExchange.Redis configuration, e.g. host:6379,password=…,ssl=true.",
            },
            new PropertyDefinition("database", ValueKind.Int, WorldValue.Of(0L), validator: Range(0, 15)) { Description = "Database number, 0 to 15." },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "Only send read commands (GET, HGETALL, SCAN, …). Other commands are refused before they reach the server.",
            },
            new PropertyDefinition("serverVersion", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "Reported by the last Test connection; not saved." },
        ])
    {
        Category = "Data",
        Icon = "Server",
        Capabilities = [DataSources.ConnectionCapability],
    };

    public static ObjectTypeDefinition Command { get; } = new(CommandKey, "Redis command", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("command", ValueKind.String, WorldValue.Of("SCAN"), validator: MaxLength(64))
            {
                Description = "Redis command name, e.g. GET, HGETALL, ZRANGE, SCAN.",
            },
            new PropertyDefinition("args", ValueKind.List, WorldValue.List())
            {
                Description = "Arguments, set from a script: cmd.Args = [\"user:*\"]. For SCAN, a pattern (or MATCH pattern).",
            },
            new PropertyDefinition("describeKeys", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "For SCAN: also fetch each key's type and TTL (one extra round trip per key).",
            },
            new PropertyDefinition("maxRows", ValueKind.Int, WorldValue.Of(10_000L), validator: Range(1, 1_000_000)) { Description = "Rows of the result table are cut off after this many." },
            .. DataSources.AutoRefreshProperties,
            new PropertyDefinition("lastRunAt", ValueKind.DateTime, WorldValue.Null, allowNull: true, persisted: false) { Description = "When the command last ran; not saved." },
            new PropertyDefinition("rowCount", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Rows in the last result; not saved." },
            new PropertyDefinition("elapsedMs", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "How long the last run took, in milliseconds; not saved." },
            new PropertyDefinition("lastError", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The last error, or empty after a success; not saved." },
        ],
        ["Completed", "Failed"])
    {
        Category = "Data",
        Icon = "Code",
        Capabilities = [DataSources.Capability],
        ReferenceSlots = [new("connection") { Description = "The Redis connection to run against.", TargetTypes = [ConnectionKey] }],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Connection)
            .WithHandle((world, id) => new RedisConnectionObject(world, id))
            .WithRuntime(context => new RedisConnectionRuntime(context))
            .WithAction<RedisConnectionObject>("test", "Test connection", async (c, ct) => await c.TestAsync(ct));
        builder.AddType(Command)
            .WithHandle((world, id) => new RedisCommandObject(world, id))
            .WithRuntime(context => new RedisCommandRuntime(context))
            .WithAction<RedisCommandObject>("run", "Run", async (c, ct) => (await c.RunAsync(ct)).ToString());
        builder.AddScriptImport("ObjectWorld.Extensions.Redis");
        builder.AddHelpResources(typeof(RedisExtension).Assembly);
    }
}

/// <summary>Script handle for a Redis connection, with shortcuts for common reads.</summary>
public sealed class RedisConnectionObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    private RedisConnectionRuntime Runtime => World.GetRuntime<RedisConnectionRuntime>(Id);

    /// <summary>The name of the secret holding the configuration string.</summary>
    public string Configuration
    {
        get => GetString("configuration");
        set => Set("configuration", WorldValue.Of(value));
    }

    /// <summary>Database number, 0 to 15.</summary>
    public long Database
    {
        get => GetInt("database");
        set => Set("database", WorldValue.Of(value));
    }

    /// <summary>Only read commands are sent while this is on.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>Reported by the last test; empty before.</summary>
    public string ServerVersion => GetString("serverVersion");

    /// <summary>Connects and returns a short description of the server.</summary>
    public Task<string> TestAsync(CancellationToken cancellationToken = default) => Runtime.TestAsync(cancellationToken);

    /// <summary>Runs any command (subject to readOnly) and returns its reply as a world value.</summary>
    public Task<WorldValue> ExecuteAsync(string command, params string[] args) => Runtime.ExecuteAsync(command, args, CancellationToken.None);

    /// <summary>The string value of a key, or null if it doesn't exist.</summary>
    public async Task<string?> GetAsync(string key) => (await Runtime.ExecuteAsync("GET", [key], CancellationToken.None)).AsStringOrNull();

    /// <summary>A hash's fields and values as a table.</summary>
    public async Task<DataResult> HashGetAllAsync(string key) => (await Runtime.TableAsync("HGETALL", [key], 100_000, false, CancellationToken.None)).Result;

    /// <summary>Keys matching a pattern as a table, optionally with each key's type and TTL.</summary>
    public async Task<DataResult> ScanAsync(string pattern = "*", int maxRows = 10_000, bool describeKeys = false) =>
        (await Runtime.TableAsync("SCAN", [pattern], maxRows, describeKeys, CancellationToken.None)).Result;
}

/// <summary>Script handle for a Redis command object; its runtime is a data source for grids.</summary>
public sealed class RedisCommandObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The command name, e.g. GET, HGETALL or SCAN.</summary>
    public string Command
    {
        get => GetString("command");
        set => Set("command", WorldValue.Of(value));
    }

    /// <summary>The command's arguments.</summary>
    public IReadOnlyList<string> Args
    {
        get => GetProperty("args") is ListValue list ? [.. list.Items.Select(i => i.ToString() ?? "")] : [];
        set => Set("args", WorldValue.List(value.Select(WorldValue.Of)));
    }

    /// <summary>For SCAN, also fetch each key's type and TTL.</summary>
    public bool DescribeKeys
    {
        get => GetBool("describeKeys");
        set => Set("describeKeys", WorldValue.Of(value));
    }

    /// <summary>Rows in the last result.</summary>
    public long RowCount => GetInt("rowCount");
    /// <summary>The last error, or empty after a success.</summary>
    public string LastError => GetString("lastError");

    /// <summary>The last result table, or null before the first run.</summary>
    public DataResult? Result => World.GetRuntime<RedisCommandRuntime>(Id).Current;

    /// <summary>Runs the command and publishes its result as a table.</summary>
    public Task<DataResult> RunAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<RedisCommandRuntime>(Id).RunAsync(cancellationToken);
}
