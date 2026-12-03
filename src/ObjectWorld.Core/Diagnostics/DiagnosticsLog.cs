namespace ObjectWorld.Core.Diagnostics;

public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record DiagnosticEntry(
    DateTimeOffset Timestamp,
    DiagnosticSeverity Severity,
    string Category,
    string Message,
    Guid? WorldId = null,
    ObjectId? ObjectId = null,
    string? Slot = null,
    string? ExceptionSummary = null);

/// <summary>Thread-safe, bounded structured log. Oldest entries are discarded first.</summary>
public sealed class DiagnosticsLog(int capacity = 1000, TimeProvider? timeProvider = null)
{
    private readonly Queue<DiagnosticEntry> _entries = new();
    private readonly Lock _lock = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    /// <summary>Raised after an entry is added, on the thread that logged it.</summary>
    public event Action<DiagnosticEntry>? EntryAdded;

    public DiagnosticEntry Log(
        DiagnosticSeverity severity,
        string category,
        string message,
        Guid? worldId = null,
        ObjectId? objectId = null,
        string? slot = null,
        Exception? exception = null)
    {
        var entry = new DiagnosticEntry(
            _time.GetUtcNow(), severity, category, message, worldId, objectId, slot,
            exception is null ? null : $"{exception.GetType().Name}: {exception.Message}");

        lock (_lock)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > Capacity)
                _entries.Dequeue();
        }

        // A failing log observer must never break the code that logged.
        try { EntryAdded?.Invoke(entry); } catch { }
        return entry;
    }

    public IReadOnlyList<DiagnosticEntry> Entries
    {
        get
        {
            lock (_lock)
                return [.. _entries];
        }
    }

    public void Clear()
    {
        lock (_lock)
            _entries.Clear();
    }
}
