using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Data;

/// <summary>Where a live data source stands.</summary>
public enum LiveState
{
    /// <summary>Not running.</summary>
    Off,

    /// <summary>Trying to connect, with nothing to show yet.</summary>
    Connecting,

    /// <summary>Connected: results arrive as things change.</summary>
    Live,

    /// <summary>The connection is lost; the last result is shown while it reconnects.</summary>
    Stale,

    /// <summary>It couldn't connect; it keeps trying.</summary>
    Failed,
}

/// <summary>A data source that pushes new results as they happen (SDK 1.8).</summary>
public interface ILiveDataSource : IDataSource
{
    LiveState State { get; }

    /// <summary>Why it is stale or failed, or null.</summary>
    string? Problem { get; }

    /// <summary>Raised on an arbitrary thread when <see cref="State"/> or <see cref="Problem"/> changes.</summary>
    event EventHandler? StateChanged;
}

/// <summary>One connection of a live data source. Calls made after it has been replaced do nothing.</summary>
public interface ILiveStream
{
    /// <summary>The connection is up; call it when there may be nothing to publish for a while.</summary>
    void Connected();

    /// <summary>A new result. Results arriving faster than viewers can use are coalesced.</summary>
    void Publish(DataResult result);
}

/// <summary>
/// Base for live data sources (a watch, a log tail): implement <see cref="StreamAsync"/>. The base
/// reconnects when it ends or throws, tracks <see cref="State"/>, publishes at most a few times a
/// second, and stops when the world stops being trusted. Declare <see cref="DataSources.LiveProperties"/>
/// on the type so the host starts it, restarts it when its settings change, and shows its state.
/// </summary>
public abstract class LiveDataSourceRuntime : DataSourceRuntime, ILiveDataSource, IRefreshable
{
    /// <summary>The shortest time between two published results.</summary>
    public static readonly TimeSpan PublishInterval = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    private readonly object _gate = new();
    private Connection? _connection;
    private bool _disposed;

    protected LiveDataSourceRuntime(ObjectRuntimeContext context)
        : base(context) => context.Services.TrustChanged += OnTrustChanged;

    public LiveState State { get; private set; }

    public string? Problem { get; private set; }

    public event EventHandler? StateChanged;

    /// <summary>
    /// Connects with the object's current settings and publishes until the connection ends. Returning
    /// or throwing both mean it was lost. Called off the world dispatcher.
    /// </summary>
    protected abstract Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken);

    /// <summary>Starts, or restarts with new settings. Does nothing in an untrusted world.</summary>
    public void Connect()
    {
        Connection? previous;
        Connection next;
        lock (_gate)
        {
            if (_disposed || !Context.Services.IsTrusted || Context.WorldClosing.IsCancellationRequested)
                return;
            previous = _connection;
            _connection = next = new Connection(this, CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing));
        }
        previous?.Stop();
        SetState(next, LiveState.Connecting, null);
        _ = Task.Run(() => RunAsync(next));
    }

    public void Disconnect()
    {
        Connection? previous;
        lock (_gate)
        {
            previous = _connection;
            _connection = null;
        }
        previous?.Stop();
        SetState(null, LiveState.Off, null);
    }

    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken)
    {
        Connect();
        return Task.CompletedTask;
    }

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        if (!Context.Services.IsTrusted)
            Disconnect();
    }

    private async Task RunAsync(Connection connection)
    {
        var token = connection.Token;
        var failures = 0;
        while (!token.IsCancellationRequested)
        {
            string? problem = null;
            connection.WasLive = false;
            try
            {
                await StreamAsync(connection, token).ConfigureAwait(false);
                problem = "The connection ended.";
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                problem = ex.Message;
                if (failures == 0 || connection.WasLive)
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "live", $"Lost the live data: {ex.Message}", Context.World.WorldId, Context.Id);
            }

            if (token.IsCancellationRequested)
                return;
            failures = connection.WasLive ? 1 : failures + 1;
            SetState(connection, connection.HasData ? LiveState.Stale : LiveState.Failed, problem);
            try
            {
                await Task.Delay(RetryDelays[Math.Min(failures, RetryDelays.Length) - 1], Context.Services.Time, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void SetState(Connection? connection, LiveState state, string? problem)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(connection, _connection) || (State == state && Problem == problem))
                return;
            State = state;
            Problem = problem;
        }

        var world = Context.World;
        if (!world.IsClosed && world.TryGetSnapshot(Context.Id) is { } snapshot &&
            snapshot.Properties.ContainsKey(DataSources.StateProperty))
        {
            var values = new Dictionary<string, WorldValue> { [DataSources.StateProperty] = WorldValue.Of(state.ToString().ToLowerInvariant()) };
            if (snapshot.Properties.ContainsKey(DataSources.ProblemProperty))
                values[DataSources.ProblemProperty] = WorldValue.Of(problem ?? "");
            _ = world.SubmitAsync(new SetPropertiesCommand(Context.Id, values));
        }

        foreach (var handler in StateChanged?.GetInvocationList().Cast<EventHandler>() ?? [])
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Context.Services.Diagnostics.Log(DiagnosticSeverity.Error, "live", "A live data subscriber threw.", world.WorldId, Context.Id, exception: ex);
            }
        }
    }

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        Connection? previous;
        lock (_gate)
        {
            _disposed = true;
            previous = _connection;
            _connection = null;
        }
        previous?.Stop();
        return base.DisposeAsync();
    }

    private sealed class Connection(LiveDataSourceRuntime owner, CancellationTokenSource cancel) : ILiveStream
    {
        private readonly object _gate = new();
        private ITimer? _timer;
        private DataResult? _waiting;
        private DateTimeOffset _published = DateTimeOffset.MinValue;
        private bool _stopped;

        public CancellationToken Token { get; } = cancel.Token;

        /// <summary>Whether this connection has published anything since it began, over all its attempts.</summary>
        public bool HasData { get; private set; }

        /// <summary>Whether the current attempt got through.</summary>
        public bool WasLive { get; set; }

        public void Connected()
        {
            WasLive = true;
            owner.SetState(this, LiveState.Live, null);
        }

        public void Publish(DataResult result)
        {
            Connected();
            HasData = true;
            lock (_gate)
            {
                if (_stopped)
                    return;
                var time = owner.Context.Services.Time;
                var wait = _published == DateTimeOffset.MinValue ? TimeSpan.Zero : PublishInterval - (time.GetUtcNow() - _published);
                if (wait > TimeSpan.Zero)
                {
                    var armed = _waiting is not null;
                    _waiting = result;
                    if (!armed)
                    {
                        _timer ??= time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                        _timer.Change(wait, Timeout.InfiniteTimeSpan);
                    }
                    return;
                }
                Send(result);
            }
        }

        private void Flush()
        {
            lock (_gate)
            {
                if (_stopped || _waiting is not { } result)
                    return;
                Send(result);
            }
        }

        // Under the lock, so results reach viewers in order.
        private void Send(DataResult result)
        {
            _waiting = null;
            _published = owner.Context.Services.Time.GetUtcNow();
            owner.Publish(result);
        }

        public void Stop()
        {
            lock (_gate)
            {
                _stopped = true;
                _waiting = null;
                _timer?.Dispose();
            }
            cancel.Cancel();
        }
    }
}
