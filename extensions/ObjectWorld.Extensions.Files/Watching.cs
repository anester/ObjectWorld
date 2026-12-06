using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Files;

/// <summary>
/// Collapses a burst of file-system events into one call, <see cref="Delay"/> after the last event
/// (spec 7 §8). The call gets the last event's path and change.
/// </summary>
public sealed class Debouncer(TimeSpan delay, TimeProvider time, Action<string, string> fire) : IDisposable
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(500);

    private readonly object _gate = new();
    private ITimer? _timer;
    private (string Path, string Change)? _last;
    private bool _disposed;

    public TimeSpan Delay { get; } = delay;

    public void Signal(string path, string change)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _last = (path, change);
            _timer ??= time.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire()
    {
        (string Path, string Change)? last;
        lock (_gate)
        {
            last = _disposed ? null : _last;
            _last = null;
        }
        if (last is { } e)
            fire(e.Path, e.Change);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
        }
    }
}

/// <summary>
/// One <see cref="FileSystemWatcher"/> for a File or Folder, debounced, and counted against the
/// world's limit of <see cref="MaxPerWorld"/> watchers. Disposing it releases its slot.
/// </summary>
public sealed class PathWatch : IDisposable
{
    public const int MaxPerWorld = 64;
    public const string LimitMessage = "Not watched: at most 64 files and folders can be watched per world.";

    private static readonly ConditionalWeakTable<WorldRuntime, StrongBox<int>> Counts = [];

    private readonly WorldRuntime _world;
    private readonly FileSystemWatcher _watcher;
    private readonly Debouncer _debouncer;
    private int _disposed;

    private PathWatch(WorldRuntime world, FileSystemWatcher watcher, Debouncer debouncer)
    {
        _world = world;
        _watcher = watcher;
        _debouncer = debouncer;
    }

    /// <summary>Watchers currently counted for a world; for tests.</summary>
    public static int CountFor(WorldRuntime world) => Counts.TryGetValue(world, out var box) ? Volatile.Read(ref box.Value) : 0;

    /// <summary>
    /// Starts watching <paramref name="directory"/> (only <paramref name="fileName"/> in it, if given).
    /// Returns null with <paramref name="error"/> set when the world is at its limit or the folder is missing.
    /// </summary>
    public static PathWatch? TryStart(WorldRuntime world, string directory, string? fileName, bool subdirectories,
        TimeProvider time, Action<string, string> changed, out string? error, TimeSpan? delay = null)
    {
        error = null;
        if (!Directory.Exists(directory))
        {
            error = $"Not watched: {directory} doesn't exist.";
            return null;
        }
        var count = Counts.GetValue(world, _ => new StrongBox<int>());
        if (Interlocked.Increment(ref count.Value) > MaxPerWorld)
        {
            Interlocked.Decrement(ref count.Value);
            error = LimitMessage;
            return null;
        }
        try
        {
            var debouncer = new Debouncer(delay ?? Debouncer.DefaultDelay, time, changed);
            var watcher = new FileSystemWatcher(directory, fileName ?? "*")
            {
                IncludeSubdirectories = subdirectories,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Created += (_, e) => debouncer.Signal(e.FullPath, "created");
            watcher.Changed += (_, e) => debouncer.Signal(e.FullPath, "changed");
            watcher.Deleted += (_, e) => debouncer.Signal(e.FullPath, "deleted");
            watcher.Renamed += (_, e) => debouncer.Signal(e.FullPath, "renamed");
            watcher.EnableRaisingEvents = true;
            return new PathWatch(world, watcher, debouncer);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Interlocked.Decrement(ref count.Value);
            error = $"Not watched: {ex.Message}";
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _debouncer.Dispose();
        if (Counts.TryGetValue(_world, out var count))
            Interlocked.Decrement(ref count.Value);
    }
}

/// <summary>
/// Keeps a runtime's <see cref="PathWatch"/> in line with its <c>watch</c> property, its path and the
/// world's trust: started when all allow it, replaced when the target changes, disposed otherwise.
/// </summary>
internal sealed class WatchController(
    ObjectRuntimeContext context,
    Func<(string Directory, string? FileName, bool Subdirectories)?> target,
    Action<string, string> changed,
    Action<string> reportError) : IDisposable
{
    private readonly object _gate = new();
    private PathWatch? _watch;
    private string? _key;
    private bool _disposed;

    /// <summary>Re-evaluates off the world dispatcher (it may stat the disk and report a status).</summary>
    public void UpdateInBackground() => _ = Task.Run(() =>
    {
        try
        {
            Update();
        }
        catch (Exception ex) when (ex is WorldException or ObjectDisposedException or InvalidOperationException) { }
    });

    public void Update()
    {
        var world = context.World;
        var watched = !world.IsClosed && context.Services.IsTrusted && world.TryGetSnapshot(context.Id)?.GetProperty("watch").AsBool() == true
            ? target()
            : null;
        var key = watched is { } t ? $"{t.Directory}|{t.FileName}|{t.Subdirectories}" : null;
        string? error = null;
        lock (_gate)
        {
            if (_disposed || (key == _key && (_watch is not null || key is null)))
                return;
            _watch?.Dispose();
            _watch = null;
            _key = key;
            if (watched is { } w)
                _watch = PathWatch.TryStart(world, w.Directory, w.FileName, w.Subdirectories, context.Services.Time, changed, out error);
        }
        if (error is not null)
            reportError(error);
    }

    public bool IsWatching
    {
        get
        {
            lock (_gate)
                return _watch is not null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _watch?.Dispose();
            _watch = null;
        }
    }
}
