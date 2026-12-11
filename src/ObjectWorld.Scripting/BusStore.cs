namespace ObjectWorld.Scripting;

/// <summary>A message kept for a standard queue (Spec 14 §1, §6).</summary>
public sealed record StoredMessage(
    long Id, string Queue, string Data, DateTimeOffset Time, string? SenderId, string? SenderName, int Failures, string? Error, int Depth = 0);

/// <summary>
/// The durable store of one host world (Spec 14 §6): messages that wait for a subscriber, and the
/// ones that failed too often. Messages being handled stay stored until the handler succeeds, so a
/// world that closes mid-handling loses nothing.
/// </summary>
public interface IBusStore : IDisposable
{
    StoredMessage Add(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0);

    /// <summary>Messages that haven't failed for good, oldest first.</summary>
    IReadOnlyList<StoredMessage> Waiting(string queue);

    int WaitingCount(string queue);

    IReadOnlyList<StoredMessage> Failed(string queue);

    void Remove(long id);

    /// <summary>Counts a failure; after <paramref name="maxFailures"/> the message moves to the Failed list. Returns true if it did.</summary>
    bool RecordFailure(long id, string error, int maxFailures);

    /// <summary>Moves a failed message back to the end of the waiting ones, with no failures counted.</summary>
    void Retry(long id);

    void DeleteQueue(string queue);

    // Streams (Spec 14 §1): a window of messages with offsets that only go up. Reading removes nothing.
    StoredMessage AppendStream(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0);

    /// <summary>The messages with an offset of at least <paramref name="from"/> (in <c>Id</c>), oldest first, at most <paramref name="limit"/>.</summary>
    IReadOnlyList<StoredMessage> ReadStream(string queue, long from, int limit);

    /// <summary>The offset the next message gets.</summary>
    long NextOffset(string queue);

    /// <summary>Drops messages past the newest <paramref name="keepCount"/> and those older than <paramref name="oldest"/>.</summary>
    void TrimStream(string queue, int keepCount, DateTimeOffset oldest);

    // App storage (Spec 14 §4): named JSON values per scope (an app, or the world itself).
    string? GetValue(string scope, string key);

    void SetValue(string scope, string key, string json);

    bool RemoveValue(string scope, string key);

    IReadOnlyList<string> Keys(string scope);

    /// <summary>The characters used by a scope's keys and values.</summary>
    long ValueSize(string scope);

    void DeleteScope(string scope);
}

/// <summary>A store that lives only as long as the process, for worlds with no data folder and for tests.</summary>
public sealed class InMemoryBusStore : IBusStore
{
    private readonly Lock _gate = new();
    private readonly List<(StoredMessage Message, bool Failed)> _items = [];
    private long _next;

    public StoredMessage Add(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0)
    {
        lock (_gate)
        {
            var message = new StoredMessage(++_next, queue, data, time, sender?.InstanceId.ToString(), sender?.AppTitle, 0, null, depth);
            _items.Add((message, false));
            return message;
        }
    }

    public IReadOnlyList<StoredMessage> Waiting(string queue) => Select(queue, failed: false);

    public int WaitingCount(string queue) => Select(queue, failed: false).Count;

    public IReadOnlyList<StoredMessage> Failed(string queue) => Select(queue, failed: true);

    private List<StoredMessage> Select(string queue, bool failed)
    {
        lock (_gate)
            return [.. _items.Where(i => i.Failed == failed && i.Message.Queue == queue).Select(i => i.Message)];
    }

    public void Remove(long id)
    {
        lock (_gate)
            _items.RemoveAll(i => i.Message.Id == id);
    }

    public bool RecordFailure(long id, string error, int maxFailures)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Message.Id == id);
            if (index < 0)
                return false;
            var message = _items[index].Message with { Failures = _items[index].Message.Failures + 1, Error = error };
            var failed = message.Failures >= maxFailures;
            _items[index] = (message, failed);
            return failed;
        }
    }

    public void Retry(long id)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Message.Id == id && i.Failed);
            if (index < 0)
                return;
            var message = _items[index].Message with { Failures = 0, Error = null, Id = ++_next };
            _items.RemoveAt(index);
            _items.Add((message, false));
        }
    }

    public void DeleteQueue(string queue)
    {
        lock (_gate)
            {
                _items.RemoveAll(i => i.Message.Queue == queue);
                _stream.RemoveAll(m => m.Queue == queue);
                _streamNext.Remove(queue);
            }
    }

    private readonly Dictionary<(string Scope, string Key), string> _values = [];

    public string? GetValue(string scope, string key)
    {
        lock (_gate)
            return _values.GetValueOrDefault((scope, key));
    }

    public void SetValue(string scope, string key, string json)
    {
        lock (_gate)
            _values[(scope, key)] = json;
    }

    public bool RemoveValue(string scope, string key)
    {
        lock (_gate)
            return _values.Remove((scope, key));
    }

    public IReadOnlyList<string> Keys(string scope)
    {
        lock (_gate)
            return [.. _values.Keys.Where(k => k.Scope == scope).Select(k => k.Key).Order(StringComparer.Ordinal)];
    }

    public long ValueSize(string scope)
    {
        lock (_gate)
            return _values.Where(v => v.Key.Scope == scope).Sum(v => (long)v.Key.Key.Length + v.Value.Length);
    }

    public void DeleteScope(string scope)
    {
        lock (_gate)
            foreach (var key in _values.Keys.Where(k => k.Scope == scope).ToList())
                _values.Remove(key);
    }

    private readonly List<StoredMessage> _stream = [];
    private readonly Dictionary<string, long> _streamNext = [];

    public StoredMessage AppendStream(string queue, string data, DateTimeOffset time, BusSender? sender, int depth = 0)
    {
        lock (_gate)
        {
            var offset = _streamNext.GetValueOrDefault(queue);
            _streamNext[queue] = offset + 1;
            var message = new StoredMessage(offset, queue, data, time, sender?.InstanceId.ToString(), sender?.AppTitle, 0, null, depth);
            _stream.Add(message);
            return message;
        }
    }

    public IReadOnlyList<StoredMessage> ReadStream(string queue, long from, int limit)
    {
        lock (_gate)
            return [.. _stream.Where(m => m.Queue == queue && m.Id >= from).Take(limit)];
    }

    public long NextOffset(string queue)
    {
        lock (_gate)
            return _streamNext.GetValueOrDefault(queue);
    }

    public void TrimStream(string queue, int keepCount, DateTimeOffset oldest)
    {
        lock (_gate)
        {
            var mine = _stream.Where(m => m.Queue == queue).ToList();
            foreach (var m in mine.Take(Math.Max(0, mine.Count - keepCount)).Concat(mine.Where(m => m.Time < oldest)).Distinct())
                _stream.Remove(m);
        }
    }

    public void Dispose()
    {
    }
}
