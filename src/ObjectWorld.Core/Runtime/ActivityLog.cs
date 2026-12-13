namespace ObjectWorld.Core;

/// <summary>A change made to something outside the world (Spec 19 §1). Never holds secret values.</summary>
public sealed record ActivityEntry(DateTimeOffset At, string What, string Where, bool Succeeded, string Problem = "");

/// <summary>This world's changes to the outside; the host also writes them to a file. Any thread.</summary>
public sealed class ActivityLog
{
    private const int Kept = 1000;
    private readonly object _gate = new();
    private readonly Queue<ActivityEntry> _entries = new();

    public event Action<ActivityEntry>? Recorded;

    public IReadOnlyList<ActivityEntry> Entries
    {
        get
        {
            lock (_gate)
                return [.. _entries];
        }
    }

    public void Record(string what, string where, bool succeeded, string problem = "")
    {
        var entry = new ActivityEntry(DateTimeOffset.UtcNow, what, where, succeeded, problem);
        lock (_gate)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > Kept)
                _entries.Dequeue();
        }
        Recorded?.Invoke(entry);
    }
}
