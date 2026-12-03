using System.Collections.Concurrent;

namespace ObjectWorld.Core.Threading;

/// <summary>
/// Deterministic dispatcher: the creating thread is the owner, and posted work runs only when
/// <see cref="RunPending"/> is called on it. Intended for tests and headless hosts.
/// </summary>
public sealed class ManualDispatcher : IWorldDispatcher
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;

    public void Post(Action action) => _queue.Enqueue(action);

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
