using System.Collections.Concurrent;

namespace ObjectWorld.Core.Threading;

/// <summary>
/// Deterministic dispatcher: the creating thread is the owner, and posted work runs only when
/// <see cref="RunPending"/> is called on it. Intended for tests and headless hosts.
/// </summary>
/// <remarks>
/// Async tests must not <c>await</c> an incomplete task between using this dispatcher and writing to
/// the world: the test may resume on another thread, where writes marshal to an owner nobody pumps
/// and block forever. Pump with <see cref="RunUntil"/> until the task completes, then await it.
/// </remarks>
public sealed class ManualDispatcher : IWorldDispatcher
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly SemaphoreSlim _posted = new(0);
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;

    public void Post(Action action)
    {
        _queue.Enqueue(action);
        _posted.Release();
    }

    /// <summary>
    /// Pumps posted work on the owner thread until <paramref name="condition"/> holds, sleeping while
    /// idle. Used to drive background work (e.g. scripts) that marshals writes back to the owner.
    /// </summary>
    /// <returns>False if the timeout elapsed first.</returns>
    public bool RunUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            RunPending();
            if (condition())
                return true;
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return false;
            // Wake on new work, or periodically so conditions set by other threads are re-checked.
            _posted.Wait(remaining < TimeSpan.FromMilliseconds(20) ? remaining : TimeSpan.FromMilliseconds(20));
        }
    }

    public int PendingCount => _queue.Count;

    /// <summary>Runs queued work, including work queued while running, until the queue is empty.</summary>
    /// <returns>The number of work items executed.</returns>
    public int RunPending(int maxItems = int.MaxValue)
    {
        if (!CheckAccess())
            throw new InvalidOperationException("RunPending must be called on the dispatcher's owner thread.");

        var count = 0;
        while (count < maxItems && _queue.TryDequeue(out var action))
        {
            action();
            count++;
        }
        return count;
    }
}
