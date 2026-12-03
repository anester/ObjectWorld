using System.Threading.Channels;

namespace ObjectWorld.Scripting;

/// <summary>One queued unit of script work: a workspace run or a behavior invocation.</summary>
public sealed class ScriptJob
{
    private readonly CancellationTokenSource _cancellation;
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal ScriptJob(string description, Func<CancellationToken, Task> work, CancellationToken stop, TimeSpan? timeout)
    {
        Description = description;
        Work = work;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Token = _cancellation.Token;
        if (timeout is { } t)
            _cancellation.CancelAfter(t);
    }

    public string Description { get; }
    internal Func<CancellationToken, Task> Work { get; }

    /// <summary>Completes when the job has finished, been cancelled or failed. Never faults.</summary>
    public Task Completion => _completion.Task;

    public CancellationToken Token { get; }

    /// <summary>
    /// Requests cooperative cancellation. Script code must observe <c>CancellationToken</c>; code that
    /// ignores it keeps running and can only be stopped by ending the process.
    /// </summary>
    public void Cancel()
    {
        lock (_completion)
        {
            if (!_completion.Task.IsCompleted)
                _cancellation.Cancel();
        }
    }

    internal void Finish()
    {
        lock (_completion)
        {
            _completion.TrySetResult();
            _cancellation.Dispose();
        }
    }
}

/// <summary>
/// Runs script work one item at a time on a background worker, through a bounded queue.
/// Nothing here blocks the UI thread; script writes marshal to the world dispatcher.
/// </summary>
public sealed class ScriptScheduler : IDisposable
{
    private readonly Channel<ScriptJob> _queue;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private volatile ScriptJob? _current;

    public ScriptScheduler(int capacity = 256)
    {
        Capacity = capacity;
        _queue = Channel.CreateBounded<ScriptJob>(new BoundedChannelOptions(capacity) { SingleReader = true });
        _worker = Task.Run(RunAsync);
    }

    public int Capacity { get; }

    /// <summary>The job currently executing, if any.</summary>
    public ScriptJob? Current => _current;

    public bool IsStopped => _stop.IsCancellationRequested;

    /// <summary>Raised on the worker thread when a job starts or finishes.</summary>
    public event Action? StatusChanged;

    /// <returns>The queued job, or null if the queue is full or the scheduler has stopped.</returns>
    public ScriptJob? TryEnqueue(string description, Func<CancellationToken, Task> work, TimeSpan? timeout = null)
    {
        if (_stop.IsCancellationRequested)
            return null;
        var job = new ScriptJob(description, work, _stop.Token, timeout);
        if (_queue.Writer.TryWrite(job))
            return job;
        job.Finish();
        return null;
    }

    private async Task RunAsync()
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out var job))
                {
                    if (job.Token.IsCancellationRequested)
                    {
                        job.Finish();
                        continue;
                    }

                    _current = job;
                    RaiseStatus();
                    try
                    {
                        await job.Work(job.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Work items report their own outcomes; nothing may stop the worker loop.
                    }
                    finally
                    {
                        _current = null;
                        job.Finish();
                        RaiseStatus();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }

        while (_queue.Reader.TryRead(out var abandoned))
            abandoned.Finish();
    }

    private void RaiseStatus()
    {
        try { StatusChanged?.Invoke(); } catch { }
    }

    /// <summary>
    /// Stops intake, cancels queued and running work, and waits up to <paramref name="timeout"/>
    /// for the worker to finish.
    /// </summary>
    /// <returns>False if a running script did not stop in time; the host should offer a restart.</returns>
    public bool Shutdown(TimeSpan timeout)
    {
        _queue.Writer.TryComplete();
        _stop.Cancel();
        return _worker.Wait(timeout);
    }

    public void Dispose() => Shutdown(TimeSpan.FromSeconds(2));
}
