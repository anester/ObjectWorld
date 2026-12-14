namespace ObjectWorld.Core.Logs;

/// <summary>
/// The latest lines of a log, safe from any thread. Every line has a number that only goes up, so a
/// reader can ask for what is new. Only the last <see cref="Capacity"/> lines are kept.
/// </summary>
public sealed class LogBuffer
{
    public const int Capacity = 10_000;

    /// <summary>Longer lines are cut off.</summary>
    public const int MaxLineLength = 4_000;

    private readonly object _gate = new();
    private readonly string[] _lines = new string[Capacity];
    private long _first;
    private long _next;

    /// <summary>Raised on an arbitrary thread after lines are added or cleared.</summary>
    public event Action? Changed;

    public int Count
    {
        get
        {
            lock (_gate)
                return (int)(_next - _first);
        }
    }

    /// <summary>Adds text, one line per line break in it.</summary>
    public void Append(string text) => AppendRange([text]);

    public void AppendRange(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var added = false;
        lock (_gate)
        {
            foreach (var text in texts)
            {
                foreach (var raw in (text ?? "").Split('\n'))
                {
                    var line = raw.TrimEnd('\r');
                    _lines[_next++ % Capacity] = line.Length > MaxLineLength ? line[..MaxLineLength] : line;
                    if (_next - _first > Capacity)
                        _first++;
                    added = true;
                }
            }
        }
        if (added)
            Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_lines);
            _first = _next;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// The kept lines numbered <paramref name="from"/> and later. <c>First</c> is the number of the first
    /// one returned and <c>Oldest</c> of the oldest still kept; <c>Next</c> is what to ask for next time.
    /// </summary>
    public (long Oldest, long First, long Next, IReadOnlyList<string> Lines) Read(long from = 0)
    {
        lock (_gate)
        {
            var first = Math.Clamp(from, _first, _next);
            var lines = new string[_next - first];
            for (var i = 0; i < lines.Length; i++)
                lines[i] = _lines[(first + i) % Capacity];
            return (_first, first, _next, lines);
        }
    }
}

/// <summary>A runtime that a log viewer can follow, e.g. a pod's log (SDK 1.8).</summary>
public interface ILogSource
{
    LogBuffer Log { get; }
}

/// <summary>One of the logs a source can follow, e.g. one container of a pod.</summary>
public sealed record LogChoice(string Key, string Label);

/// <summary>
/// A log source with several logs to pick from (SDK 1.9). A log viewer offers them when there is more
/// than one. Picking changes nothing but what is followed.
/// </summary>
public interface ILogChoices : ILogSource
{
    IReadOnlyList<LogChoice> Choices { get; }

    /// <summary>The key of the one being followed, or "" when not known.</summary>
    string Chosen { get; }

    void Choose(string key);

    /// <summary>Raised on any thread when <see cref="Choices"/> or <see cref="Chosen"/> change.</summary>
    event Action? ChoicesChanged;
}
