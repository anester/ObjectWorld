using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ObjectWorld.Scripting;

/// <summary>One queued unit of script work: a workspace run, a behavior invocation or an inspector action.</summary>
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
/// Runs script work on a single dedicated script thread, like a UI event loop: only one piece of
/// script code executes at a time, but an <c>await</c> (a query, an HTTP call, a delay) yields the
/// thread so other queued work can start. Jobs start in queue order through a bounded queue, and at
/// most <c>maxConcurrent</c> are in flight. Nothing here blocks the UI thread; script writes marshal
/// to the world dispatcher.
/// </summary>
/// <remarks>
/// Code that blocks synchronously (a busy loop, <c>Thread.Sleep</c>, <c>.Result</c>) still blocks the
/// script thread and therefore every other script, exactly as before.
/// </remarks>
public sealed class ScriptScheduler : IDisposable
{
    private readonly Channel<ScriptJob> _queue;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots;
    private readonly ConcurrentDictionary<ScriptJob, byte> _running = new();
    private readonly ScriptEventLoop _loop = new();
    private readonly Task _feeder;

    public ScriptScheduler(int capacity = 256, int maxConcurrent = 16)
    {
        Capacity = capacity;
        _slots = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        _queue = Channel.CreateBounded<ScriptJob>(new BoundedChannelOptions(capacity) { SingleReader = true });
        _feeder = Task.Run(FeedAsync);
    }

    public int Capacity { get; }

    /// <summary>A running job, if any. With several in flight (awaiting), the earliest started.</summary>
    public ScriptJob? Current => _running.Keys.FirstOrDefault();

    /// <summary>All jobs currently in flight, including those awaiting IO.</summary>
    public IReadOnlyCollection<ScriptJob> Running => [.. _running.Keys];

    public bool IsStopped => _stop.IsCancellationRequested;

    /// <summary>The managed thread ID that script code runs on.</summary>
    public int ScriptThreadId => _loop.ThreadId;

    /// <summary>Raised (on an arbitrary thread) when a job starts or finishes.</summary>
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

    private async Task FeedAsync()
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync(_stop.Token).ConfigureAwait(false))
            {
                while (_queue.Reader.TryRead(out var job))
                {
                    await _slots.WaitAsync(_stop.Token).ConfigureAwait(false);
                    _loop.Post(_ => Start(job), null);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }

        while (_queue.Reader.TryRead(out var abandoned))
            abandoned.Finish();
    }

    // On the script thread.
    private void Start(ScriptJob job)
    {
        if (job.Token.IsCancellationRequested)
        {
            job.Finish();
            _slots.Release();
            return;
        }

        _running[job] = 0;
        RaiseStatus();
        Task work;
        try
        {
            work = job.Work(job.Token);
        }
        catch (Exception ex)
        {
            work = Task.FromException(ex);
        }

        // Work items report their own outcomes; completion only tidies up.
        work.ContinueWith(completed =>
        {
            _running.TryRemove(job, out _);
            job.Finish();
            _slots.Release();
            RaiseStatus();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void RaiseStatus()
    {
        try { StatusChanged?.Invoke(); } catch { }
    }

    /// <summary>
    /// Stops intake, cancels queued and running work, and waits up to <paramref name="timeout"/> for
    /// running work to finish.
    /// </summary>
    /// <returns>False if a script did not stop in time; the host should offer a restart.</returns>
    public bool Shutdown(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        _queue.Writer.TryComplete();
        _stop.Cancel();
        foreach (var job in _running.Keys)
            job.Cancel();

        var remaining = deadline - DateTime.UtcNow;
        var fed = _feeder.Wait(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
        var finished = SpinWait.SpinUntil(() => _running.IsEmpty, Max(deadline - DateTime.UtcNow));
        var stopped = fed && finished && _loop.Stop(Max(deadline - DateTime.UtcNow));
        return stopped;
    }

    private static TimeSpan Max(TimeSpan t) => t > TimeSpan.Zero ? t : TimeSpan.Zero;

    public void Dispose() => Shutdown(TimeSpan.FromSeconds(2));

    /// <summary>A single-threaded synchronization context: continuations of script code come back to it.</summary>
    private sealed class ScriptEventLoop : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _work = new();
        private readonly Thread _thread;

        public ScriptEventLoop()
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "ObjectWorld script thread" };
            _thread.Start();
        }

        public int ThreadId => _thread.ManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _work.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // Stopped: late continuations run on the thread pool instead of being lost.
                ThreadPool.QueueUserWorkItem(_ => d(state));
            }
        }

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new NotSupportedException("Synchronous Send to the script thread would deadlock; use Post.");

        public override SynchronizationContext CreateCopy() => this;

        private void Run()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _work.GetConsumingEnumerable())
            {
                try
                {
                    callback(state);
                }
                catch
                {
                    // Script failures are reported by their jobs; nothing may stop the loop.
                }
            }
        }

        public bool Stop(TimeSpan timeout)
        {
            _work.CompleteAdding();
            return _thread.Join(timeout);
        }
    }
}
