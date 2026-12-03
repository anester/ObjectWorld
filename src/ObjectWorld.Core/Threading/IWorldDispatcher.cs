namespace ObjectWorld.Core.Threading;

/// <summary>
/// The single logical owner of world state. All mutations run on it; background work posts to it.
/// The desktop implements this over the Avalonia UI dispatcher; tests use <see cref="ManualDispatcher"/>.
/// </summary>
public interface IWorldDispatcher
{
    /// <summary>True when the caller is running on the owner.</summary>
    bool CheckAccess();

    /// <summary>Queues work to run on the owner. Safe to call from any thread.</summary>
    void Post(Action action);
}
