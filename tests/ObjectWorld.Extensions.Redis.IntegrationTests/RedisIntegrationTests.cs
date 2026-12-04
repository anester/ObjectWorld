using System.Runtime.Loader;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;
using Testcontainers.Redis;

namespace ObjectWorld.Extensions.Redis.IntegrationTests;

/// <summary>
/// Starts a Redis container, or uses an existing server when <c>OBJECTWORLD_TEST_REDIS</c> holds a
/// configuration string (tests use unique key prefixes, so a shared server is fine).
/// </summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private const string EnvironmentVariable = "OBJECTWORLD_TEST_REDIS";
    private RedisContainer? _container;

    public string? Configuration { get; private set; }
    public string? UnavailableReason { get; private set; }

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } external)
        {
            Configuration = external;
            return;
        }

        try
        {
            _container = new RedisBuilder("redis:7-alpine").Build();
            await _container.StartAsync().WaitAsync(TimeSpan.FromMinutes(3));
            Configuration = _container.GetConnectionString();
        }
        catch (Exception ex)
        {
            UnavailableReason = $"Docker is not available ({ex.GetType().Name}). Start Docker Desktop, or set {EnvironmentVariable}, to run these tests.";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

/// <summary>
/// E6 "done when": HGETALL and SCAN results become grid-ready tables, disallowed commands are rejected,
/// against a real Redis. The extension is loaded from a copied folder into its own context.
/// </summary>
public sealed class RedisIntegrationTests(RedisFixture redis) : IClassFixture<RedisFixture>, IDisposable
{
    private static readonly Lazy<ExtensionSource> Connector = new(() =>
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var repo = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var build = Path.Combine(repo, "extensions", "ObjectWorld.Extensions.Redis", "bin", output.Parent.Name, output.Name);
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "redis", Guid.NewGuid().ToString("N"), "objectworld.redis");
        foreach (var file in Directory.EnumerateFiles(build, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(build, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private readonly ManualDispatcher _dispatcher = new();
    private readonly string _prefix = "ow" + Guid.NewGuid().ToString("N")[..8] + ":";
    private WorldRuntime? _world;
    private ScriptingSession? _session;
    private ObjectRuntimeManager? _runtimes;

    private WorldRuntime World => _world ??= Start();

    private WorldRuntime Start()
    {
        if (redis.UnavailableReason is { } reason)
            Assert.Skip(reason);
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector.Value]);
        var secrets = new InMemorySecretStore();
        secrets.Set("cache", redis.Configuration!);
        var world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _session = new ScriptingSession(world, new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports), trusted: true, secrets: secrets);
        _runtimes = new ObjectRuntimeManager(world, catalog, _session.Behaviors.Events, new ExtensionServices(world.Diagnostics, TimeProvider.System, secrets));
        var connection = world.Create("redis.connection", "Cache");
        connection.SetProperty("configuration", "cache");
        var command = world.Create("redis.command", "Cmd");
        command.SetReference("connection", connection);
        return world;
    }

    private async Task<object?> Script(string code)
    {
        var task = _session!.Workspace.RunAsync(code.Replace("PREFIX", _prefix), null, _ => { });
        Assert.True(_dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromMinutes(1)), "Timed out.");
        var result = await task;
        if (result.Outcome == WorkspaceOutcome.Threw)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(result.Exception!);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    /// <summary>Seeds data through the connector itself, with writes allowed only for the seed.</summary>
    private Task Seed() => Script("""
        var cache = World.Find<RedisConnectionObject>("Cache");
        cache.ReadOnly = false;
        await cache.ExecuteAsync("HSET", "PREFIXuser:1", "name", "Ada", "city", "London");
        await cache.ExecuteAsync("ZADD", "PREFIXboard", "10", "ada", "7.5", "bob");
        for (var i = 0; i < 30; i++) await cache.ExecuteAsync("SET", $"PREFIXitem:{i}", i.ToString());
        await cache.ExecuteAsync("EXPIRE", "PREFIXitem:0", "600");
        cache.ReadOnly = true;
        "seeded"
        """);

    private DataResult RunCommand(string command, params string[] args)
    {
        var cmd = World.Find("Cmd");
        cmd.SetProperty("command", command);
        cmd.SetProperty("args", WorldValue.List(args.Select(a => WorldValue.Of(a.Replace("PREFIX", _prefix)))));
        Script("""(await World.Find<RedisCommandObject>("Cmd").RunAsync(CancellationToken)).RowCount""").GetAwaiter().GetResult();
        return World.GetRuntime<IDataSource>(cmd.Id).Current!;
    }

    [Fact]
    public void Extension_LoadsInItsOwnContext_AndCompilesInScripts()
    {
        Assert.IsType<ExtensionLoadContext>(AssemblyLoadContext.GetLoadContext(Connector.Value.Assembly!));
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector.Value]);
        Assert.Equal(ExtensionStatus.Registered, catalog.Extensions.Single(e => e.Id == "objectworld.redis").Status);

        var compiled = new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports).Compile<WorkspaceGlobals>(
            """var c = World.Create<RedisConnectionObject>("C"); var t = await c.HashGetAllAsync("k"); t.RowCount""");
        Assert.True(compiled.Succeeded, compiled.FormatErrors());
    }

    [Fact]
    public async Task TestConnection_ReportsVersionAndLatency()
    {
        _ = World;
        var message = (string)(await Script("""await World.Find<RedisConnectionObject>("Cache").TestAsync(CancellationToken)"""))!;

        Assert.StartsWith("Connected to Redis 7.", message);
        Assert.Contains("read-only", message);
    }

    [Fact]
    public async Task HGetAll_PublishesAFieldValueTable()
    {
        _ = World;
        await Seed();

        var table = RunCommand("HGETALL", "PREFIXuser:1");

        Assert.Equal(["field", "value"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.Contains(Enumerable.Range(0, 2), r => table.GetValue(r, "field").AsString() == "city" && table.GetValue(r, "value").AsString() == "London");
        Assert.Equal(2L, World.Find("Cmd").GetProperty("rowCount").AsInt());
    }

    [Fact]
    public async Task ZRangeWithScores_PublishesMemberScoreTable()
    {
        _ = World;
        await Seed();

        var table = RunCommand("ZRANGE", "PREFIXboard", "0", "-1", "WITHSCORES");

        Assert.Equal(["member", "score"], table.Columns.Select(c => c.Name));
        Assert.Equal(WorldValue.Of("bob"), table.GetValue(0, "member"));
        Assert.Equal(WorldValue.Of(7.5), table.GetValue(0, "score"));
    }

    [Fact]
    public async Task Scan_IteratesByPattern_DescribesKeys_AndCaps()
    {
        _ = World;
        await Seed();
        World.Find("Cmd").SetProperty("describeKeys", true);
        World.Find("Cmd").SetProperty("maxRows", 10L);

        var table = RunCommand("SCAN", "PREFIXitem:*");

        Assert.Equal(["key", "type", "ttlSeconds"], table.Columns.Select(c => c.Name));
        Assert.Equal(10, table.RowCount);
        Assert.True(table.Truncated);
        Assert.All(Enumerable.Range(0, 10), r => Assert.Equal("string", table.GetValue(r, "type").AsString()));

        World.Find("Cmd").SetProperty("maxRows", 1000L);
        var all = RunCommand("SCAN", "PREFIXitem:*");
        Assert.Equal(30, all.RowCount);
        Assert.False(all.Truncated);
        var expiring = Enumerable.Range(0, 30).Single(r => all.GetValue(r, "key").AsString() == $"{_prefix}item:0");
        Assert.InRange(all.GetValue(expiring, "ttlSeconds").AsInt(), 1, 600);
    }

    [Fact]
    public async Task ReadOnly_RefusesWritesBeforeTheyReachRedis()
    {
        _ = World;
        await Seed();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Script("""await World.Find<RedisConnectionObject>("Cache").ExecuteAsync("DEL", "PREFIXuser:1")"""));
        Assert.Contains("read-only", refused.Message);

        Assert.Equal(2, RunCommand("HGETALL", "PREFIXuser:1").RowCount); // still there
    }

    [Fact]
    public async Task Keys_IsRefused_EvenWhenWritable()
    {
        _ = World;
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Script("""
            var cache = World.Find<RedisConnectionObject>("Cache");
            cache.ReadOnly = false;
            await cache.ExecuteAsync("KEYS", "*")
            """));
        Assert.Contains("Use SCAN", refused.Message);
    }

    [Fact]
    public async Task Shortcuts_GetAndScan()
    {
        _ = World;
        await Seed();
        var value = await Script("""await World.Find<RedisConnectionObject>("Cache").GetAsync("PREFIXitem:7")""");
        var count = await Script("""(await World.Find<RedisConnectionObject>("Cache").ScanAsync("PREFIXitem:*")).RowCount""");

        Assert.Equal("7", value);
        Assert.Equal(30, count);
    }

    [Fact]
    public async Task BadCommand_RecordsLastError()
    {
        _ = World;
        World.Find("Cmd").SetProperty("command", "HGETALL");
        World.Find("Cmd").SetProperty("args", WorldValue.List()); // missing key argument

        await Assert.ThrowsAnyAsync<Exception>(() => Script("""await World.Find<RedisCommandObject>("Cmd").RunAsync(CancellationToken)"""));
        Assert.Contains("wrong number of arguments", World.Find("Cmd").GetProperty("lastError").AsString(), StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        _world?.Close();
        _session?.Shutdown(TimeSpan.FromSeconds(5));
        _runtimes?.ShutdownAsync().GetAwaiter().GetResult();
    }
}
