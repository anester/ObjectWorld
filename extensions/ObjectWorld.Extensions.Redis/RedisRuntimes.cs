using System.Diagnostics;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using StackExchange.Redis;

namespace ObjectWorld.Extensions.Redis;

public sealed record RedisTableOutcome(DataResult Result, TimeSpan Elapsed);

/// <summary>
/// Holds one <see cref="ConnectionMultiplexer"/> (designed to be shared and long-lived), created on
/// first use and rebuilt when the configuration secret, database or settings change.
/// </summary>
public sealed class RedisConnectionRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ConnectionMultiplexer? _multiplexer;
    private string? _configuration;

    private (string Configuration, int Database, bool ReadOnly) Settings()
    {
        var snapshot = Context.World.GetSnapshot(Context.Id);
        var label = $"Redis connection '{snapshot.Name ?? snapshot.TypeKey}'";
        return (Context.Services.Secrets.GetRequired(snapshot.GetProperty("configuration").AsString(), label),
            (int)snapshot.GetProperty("database").AsInt(),
            snapshot.GetProperty("readOnly").AsBool());
    }

    private async Task<(IDatabase Database, ConnectionMultiplexer Multiplexer, bool ReadOnly)> ConnectAsync(CancellationToken cancellationToken)
    {
        var (configuration, database, readOnly) = Settings();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_multiplexer is null || _configuration != configuration || !_multiplexer.IsConnected)
            {
                if (_multiplexer is not null)
                    await _multiplexer.DisposeAsync().ConfigureAwait(false);
                _multiplexer = null;
                var options = ConfigurationOptions.Parse(configuration);
                options.AbortOnConnectFail = true; // surface a wrong host or password now, not as later timeouts
                _multiplexer = await ConnectionMultiplexer.ConnectAsync(options).WaitAsync(cancellationToken).ConfigureAwait(false);
                _configuration = configuration;
            }
            return (_multiplexer.GetDatabase(database), _multiplexer, readOnly);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string> TestAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var (database, multiplexer, readOnly) = await ConnectAsync(linked.Token).ConfigureAwait(false);
        var latency = await database.PingAsync().WaitAsync(linked.Token).ConfigureAwait(false);
        var server = multiplexer.GetServers().FirstOrDefault();
        var version = server is null ? "unknown" : $"Redis {server.Version}";
        Self.SetProperty("serverVersion", version);
        return $"Connected to {version} (ping {latency.TotalMilliseconds:0.#} ms, {(readOnly ? "read-only" : "read-write")})";
    }

    /// <summary>Runs one command and returns its reply as a world value.</summary>
    public async Task<WorldValue> ExecuteAsync(string command, IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var (database, _, readOnly) = await ConnectAsync(linked.Token).ConfigureAwait(false);
        Guard(command, readOnly);
        if (string.Equals(command, "SCAN", StringComparison.OrdinalIgnoreCase))
            return (await ScanAsync(database, RedisCommands.ScanPattern(args), 10_000, false, linked.Token).ConfigureAwait(false)).ToWorldValue(10_000);
        var reply = await database.ExecuteAsync(command, [.. args.Cast<object>()]).WaitAsync(linked.Token).ConfigureAwait(false);
        return RedisCommands.ToWorldValue(reply);
    }

    /// <summary>Runs one command and returns its reply as a table (see <see cref="RedisCommands.ToTable"/>).</summary>
    public async Task<RedisTableOutcome> TableAsync(string command, IReadOnlyList<string> args, int maxRows, bool describeKeys, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var stopwatch = Stopwatch.StartNew();
        var (database, _, readOnly) = await ConnectAsync(linked.Token).ConfigureAwait(false);
        Guard(command, readOnly);

        DataResult result;
        if (string.Equals(command, "SCAN", StringComparison.OrdinalIgnoreCase))
            result = await ScanAsync(database, RedisCommands.ScanPattern(args), maxRows, describeKeys, linked.Token).ConfigureAwait(false);
        else
        {
            var reply = await database.ExecuteAsync(command, [.. args.Cast<object>()]).WaitAsync(linked.Token).ConfigureAwait(false);
            result = RedisCommands.ToTable(command, args, reply, Context.Services.Time.GetUtcNow(), maxRows);
        }
        return new RedisTableOutcome(result, stopwatch.Elapsed);
    }

    private static void Guard(string command, bool readOnly)
    {
        if (RedisCommands.Refusal(command, readOnly) is { } refusal)
            throw new InvalidOperationException(refusal);
    }

    /// <summary>SCAN iterated by the client (never KEYS) until the pattern is exhausted or maxRows is reached.</summary>
    private async Task<DataResult> ScanAsync(IDatabase database, string pattern, int maxRows, bool describeKeys, CancellationToken cancellationToken)
    {
        var columns = describeKeys
            ? new[] { new DataColumn("key", ValueKind.String), new DataColumn("type", ValueKind.String), new DataColumn("ttlSeconds", ValueKind.Null) }
            : [new DataColumn("key", ValueKind.String)];
        var builder = new DataResultBuilder(columns, maxRows);
        var server = database.Multiplexer.GetServers().FirstOrDefault(s => s.IsConnected)
            ?? throw new InvalidOperationException("No connected Redis server to scan.");

        await foreach (var key in server.KeysAsync(database.Database, pattern, pageSize: 250).WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (builder.IsFull)
            {
                builder.AddRow([.. columns.Select(_ => WorldValue.Null)]); // marks truncated
                break;
            }
            if (!describeKeys)
            {
                builder.AddRow(WorldValue.Of(key.ToString()));
                continue;
            }
            var type = await database.KeyTypeAsync(key).ConfigureAwait(false);
            var ttl = await database.KeyTimeToLiveAsync(key).ConfigureAwait(false);
            builder.AddRow(WorldValue.Of(key.ToString()), WorldValue.Of(type.ToString().ToLowerInvariant()),
                ttl is { } t ? WorldValue.Of((long)t.TotalSeconds) : WorldValue.Null);
        }
        return builder.Build(Context.Services.Time.GetUtcNow());
    }

    public override async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_multiplexer is not null)
                await _multiplexer.DisposeAsync().ConfigureAwait(false);
            _multiplexer = null;
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>Runtime of a command object: runs it on the referenced connection and publishes the table.</summary>
public sealed class RedisCommandRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context), IRefreshable
{
    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<DataResult> RunAsync(CancellationToken cancellationToken)
    {
        var snapshot = Context.World.GetSnapshot(Context.Id);
        var self = Self;
        try
        {
            if (!snapshot.References.TryGetValue("connection", out var connectionId))
                throw new InvalidOperationException("This command has no connection. Set its 'connection' reference, e.g. cmd.SetReference(\"connection\", redis).");
            var connection = Context.World.GetRuntime<RedisConnectionRuntime>(connectionId);
            var args = snapshot.GetProperty("args") is ListValue list ? list.Items.Select(i => i.ToString() ?? "").ToList() : [];

            var outcome = await connection.TableAsync(
                snapshot.GetProperty("command").AsString().Trim(), args,
                (int)snapshot.GetProperty("maxRows").AsInt(), snapshot.GetProperty("describeKeys").AsBool(),
                cancellationToken).ConfigureAwait(false);

            Publish(outcome.Result);
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["lastRunAt"] = WorldValue.Of(Context.Services.Time.GetUtcNow()),
                ["rowCount"] = WorldValue.Of((long)outcome.Result.RowCount),
                ["elapsedMs"] = WorldValue.Of((long)outcome.Elapsed.TotalMilliseconds),
                ["lastError"] = WorldValue.Of(""),
            }));
            Context.Events.Raise(Context.Id, "Completed", WorldValue.FromObject(new Dictionary<string, object?>
            {
                ["rows"] = outcome.Result.RowCount,
                ["elapsedMs"] = (long)outcome.Elapsed.TotalMilliseconds,
                ["truncated"] = outcome.Result.Truncated,
            }));
            return outcome.Result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.World.IsClosed)
        {
            try { self.SetProperty("lastError", ex.Message); } catch (WorldException) { }
            Context.Events.Raise(Context.Id, "Failed", WorldValue.FromObject(new Dictionary<string, object?> { ["message"] = ex.Message }));
            throw;
        }
    }
}
