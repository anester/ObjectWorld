using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>Asks GitHub every so often, more slowly when the rate limit gets low.</summary>
public abstract class GitHubPollingRuntime(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
{
    public const int MinInterval = 10;

    private ConnectionRuntime? _connection;

    // GitHub renews the limit within the hour; a longer wait means a clock is wrong.
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    protected DateTimeOffset Now => Context.Services.Time.GetUtcNow();

    /// <summary>Asks once and publishes. Returns how many requests that was.</summary>
    protected abstract Task<int> PollAsync(GitHubApi api, ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken);

    /// <summary>
    /// The pause before asking again: the interval, or longer so what is left of the limit lasts until
    /// it is renewed.
    /// </summary>
    public static TimeSpan Pace(RateLimit? limit, DateTimeOffset now, TimeSpan interval, int requests)
    {
        if (limit is null || requests <= 0 || limit.Reset <= now)
            return interval;
        var left = limit.Reset - now < MaxWait ? limit.Reset - now : MaxWait;
        if (limit.Remaining < requests)
            return left + TimeSpan.FromSeconds(1);
        var spread = left * requests / limit.Remaining;
        // The interval asked for may itself be longer than that.
        return spread > interval ? spread : interval;
    }

    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            var settings = Context.World.TryGetSnapshot(Context.Id) ?? throw new InvalidOperationException("The object is gone.");
            var api = Connection().Api;
            var requests = await PollAsync(api, settings, stream, cancellationToken).ConfigureAwait(false);
            var interval = TimeSpan.FromSeconds(Math.Max(MinInterval, settings.Properties.ContainsKey("intervalSeconds") ? settings.GetProperty("intervalSeconds").AsInt() : 60));
            var pause = Pace(api.RateLimit, Now, interval, requests);
            Report(api.RateLimit, interval, pause);
            await Task.Delay(pause, Context.Services.Time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The source says how it stands with the limit.
    private void Report(RateLimit? limit, TimeSpan interval, TimeSpan pause)
    {
        if (limit is null || Context.World.TryGetSnapshot(Context.Id) is not { } snapshot || !snapshot.Properties.ContainsKey("rateLimit"))
            return;
        var text = $"{limit.Remaining} of {limit.Limit} requests left" +
            (pause > interval ? $"; slowed to every {Math.Ceiling(pause.TotalSeconds):0} s" : "");
        if (snapshot.GetProperty("rateLimit").AsString() != text)
            _ = Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue> { ["rateLimit"] = WorldValue.Of(text) }));
    }

    protected ConnectionRuntime Connection()
    {
        var connection = ConnectionRuntime.Of(Context.World);
        if (!ReferenceEquals(connection, _connection))
        {
            if (_connection is not null)
                _connection.Reset -= OnReset;
            (_connection = connection).Reset += OnReset;
        }
        return connection;
    }

    private void OnReset()
    {
        if (State != LiveState.Off)
            Connect();
    }

    public override ValueTask DisposeAsync()
    {
        if (_connection is not null)
            _connection.Reset -= OnReset;
        return base.DisposeAsync();
    }
}
