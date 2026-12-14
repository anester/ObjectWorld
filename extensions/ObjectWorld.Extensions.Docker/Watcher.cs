using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Docker;

/// <summary>
/// Restarts its work when the object's settings or the trust change; nothing runs in an untrusted
/// world.
/// </summary>
public abstract class EngineWatcherRuntime : ObjectRuntime
{
    private readonly object _gate = new();
    private readonly string[] _settings;
    private CancellationTokenSource? _work;
    private EngineRuntime? _engine;
    private bool _disposed;

    protected EngineWatcherRuntime(ObjectRuntimeContext context, params string[] settings) : base(context)
    {
        _settings = settings;
        context.Services.TrustChanged += OnTrustChanged;
    }

    /// <summary>Call last in the constructor.</summary>
    protected void Restart()
    {
        lock (_gate)
        {
            _work?.Cancel();
            _work = null;
            if (_disposed || !Context.Services.IsTrusted || Context.WorldClosing.IsCancellationRequested)
                return;
            _work = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
            var token = _work.Token;
            _ = Task.Run(() => LoopAsync(token), token);
        }
    }

    /// <summary>One look at the engine; called again after the returned pause, until the settings change.</summary>
    protected abstract Task<TimeSpan> RunAsync(IDockerApi api, ObjectSnapshot settings, CancellationToken cancellationToken);

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        string? reported = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            var pause = TimeSpan.FromSeconds(5);
            try
            {
                var engine = EngineRuntime.Of(Context.World);
                if (!ReferenceEquals(engine, _engine))
                {
                    if (_engine is not null)
                        _engine.Reset -= Restart;
                    (_engine = engine).Reset += Restart;
                }
                if (Context.World.TryGetSnapshot(Context.Id) is not { } settings)
                    return;
                pause = await RunAsync(engine.Api, settings, cancellationToken).ConfigureAwait(false);
                reported = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Once, not every few seconds while it lasts.
                if (!Context.WorldClosing.IsCancellationRequested && reported != ex.Message)
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "docker", reported = ex.Message, Context.World.WorldId, Context.Id);
            }
            try
            {
                await Task.Delay(pause, Context.Services.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Any(_settings.Contains))
        {
            OnSettingsChanged();
            Restart();
        }
    }

    protected virtual void OnSettingsChanged()
    {
    }

    private void OnTrustChanged(object? sender, EventArgs e) => Restart();

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        if (_engine is not null)
            _engine.Reset -= Restart;
        lock (_gate)
        {
            _disposed = true;
            _work?.Cancel();
            _work = null;
        }
        return ValueTask.CompletedTask;
    }
}
