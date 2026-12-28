using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace ObjectWorld.Core.Mounts;

/// <summary>
/// A real folder as a mount. A path is parsed (<see cref="MountPath"/>), each name on the way is looked at (links, junctions, hidden and
/// system ones lead nowhere), and what was opened is asked where it really is before anyone gets it, so that a swap in between gives nothing.
/// </summary>
public sealed class FolderMountSource : IMountSource
{
    /// <summary>Entries of a page.</summary>
    public const int PageSize = 500;

    private const FileAttributes Skipped = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Device;
    private const string Gone = "The mounted folder isn't available.";

    private readonly string _root;
    private readonly HashSet<string> _types;
    private readonly Lock _gate = new();
    private readonly Timer _tell;
    private FileSystemWatcher? _watcher;
    private volatile bool _isAvailable;
    private volatile bool _disposed;

    /// <param name="folder">A full path.</param>
    /// <param name="fileTypes">Such as <c>mp3; ogg</c>. Other files aren't listed and don't open. Empty for all.</param>
    public FolderMountSource(string folder, string fileTypes = "")
    {
        if (!Path.IsPathFullyQualified(folder))
            throw new ArgumentException("A mounted folder needs a full path.", nameof(folder));
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _types = ParseTypes(fileTypes);
        _tell = new Timer(_ => Changed?.Invoke());
    }

    /// <inheritdoc/>
    public event Action? Changed;

    /// <inheritdoc/>
    public bool IsAvailable => _isAvailable;

    /// <summary>The extensions in a text such as <c>mp3; .ogg</c>, without their dots.</summary>
    public static HashSet<string> ParseTypes(string fileTypes) =>
        new(fileTypes.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t => t.TrimStart('*').TrimStart('.')).Where(t => t.Length > 0),
            StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.Run(Check, cancellationToken).WaitAsync(cancellationToken);

    private bool Check()
    {
        var there = Directory.Exists(_root);
        var changed = there != _isAvailable;
        _isAvailable = there;
        lock (_gate)
        {
            if (!there || _disposed)
            {
                _watcher?.Dispose();
                _watcher = null;
            }
            else if (_watcher is null)
                _watcher = Watch();
        }
        if (changed)
            Changed?.Invoke();
        return there;
    }

    /// <summary>Null when this kind of drive can't be watched; Refresh is there for that.</summary>
    private FileSystemWatcher? Watch()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(_root) { IncludeSubdirectories = true };
            watcher.Created += (_, _) => Tell();
            watcher.Deleted += (_, _) => Tell();
            watcher.Renamed += (_, _) => Tell();
            watcher.Changed += (_, _) => Tell();
            watcher.Error += (_, _) => Task.Run(() =>
            {
                lock (_gate)
                {
                    _watcher?.Dispose();
                    _watcher = null;
                }
                Check();
                Tell();
            });
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher?.Dispose();
            return null;
        }
    }

    /// <summary>Many changes at once are told once.</summary>
    private void Tell()
    {
        try { _tell.Change(250, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>The real path of a mount path, when every step to it is a plain file or folder.</summary>
    private FileSystemInfo? Resolve(string path)
    {
        if (_disposed || !MountPath.TryParse(path, out var names))
            return null;
        FileSystemInfo at = new DirectoryInfo(_root);
        if (!at.Exists)
            return null;
        for (var i = 0; i < names.Length; i++)
        {
            if (at is not DirectoryInfo)
                return null;
            var next = Path.Combine(at.FullName, names[i]);
            // Whatever the name turned out to mean, it must be exactly one step down.
            if (!string.Equals(Path.GetFullPath(next), next, StringComparison.Ordinal) || !string.Equals(Path.GetFileName(next), names[i], StringComparison.Ordinal))
                return null;
            var attributes = File.GetAttributes(next);
            if ((attributes & Skipped) != 0)
                return null;
            at = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(next) : new FileInfo(next);
        }
        return at is FileInfo file && !IsWanted(file.Name) ? null : at;
    }

    private bool IsWanted(string file) => _types.Count == 0 || _types.Contains(Path.GetExtension(file).TrimStart('.'));

    /// <summary>Whether a folder that was resolved is still in the mount, also after links on the way were followed.</summary>
    private bool IsStillInside(string folder) =>
        RealPaths.OfFolder(_root) is { } root && RealPaths.OfFolder(folder) is { } real && RealPaths.IsInside(real, root);

    /// <inheritdoc/>
    public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        FileStream? opened = null;
        try
        {
            if (Resolve(path) is not FileInfo file)
                return false;
            opened = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (RealPaths.OfFolder(_root) is not { } root || RealPaths.Of(opened.SafeFileHandle) is not { } real || !RealPaths.IsInside(real, root)
                || (File.GetAttributes(opened.SafeFileHandle) & Skipped) != 0)
                return false;
            // A FileStream has a Name, which is the real path.
            stream = new MountStream(opened);
            opened = null;
            return true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return false;
        }
        finally
        {
            opened?.Dispose();
        }
    }

    /// <inheritdoc/>
    public Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            return Resolve(path) is { } found && IsStillInside(found is FileInfo file ? file.DirectoryName! : found.FullName) ? Entry(found, path) : null;
        }
        catch (Exception ex) when (IsExpected(ex)) { return null; }
    }, cancellationToken).WaitAsync(cancellationToken);

    private static MountEntry Entry(FileSystemInfo info, string path) =>
        new(path, path.Length == 0 ? "" : info.Name, info is DirectoryInfo, info is FileInfo file ? file.Length : 0, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));

    /// <inheritdoc/>
    public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) =>
        PagesAsync(add => Read(folder, add, _ => true, cancellationToken), cancellationToken);

    /// <inheritdoc/>
    public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => PagesAsync(add =>
    {
        var folders = new Queue<string>([""]);
        for (var isFirst = true; folders.TryDequeue(out var folder); isFirst = false)
        {
            try
            {
                Read(folder, add, entry =>
                {
                    if (entry.IsFolder)
                        folders.Enqueue(entry.Path);
                    return !entry.IsFolder && entry.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase);
                }, cancellationToken);
            }
            catch (Exception ex) when (!isFirst && IsExpected(ex))
            {
                // It went away meanwhile, or may not be read; the others are searched.
            }
        }
    }, cancellationToken);

    private void Read(string folder, Action<IReadOnlyList<MountEntry>> add, Func<MountEntry, bool> choose, CancellationToken cancellationToken)
    {
        if (Resolve(folder) is not DirectoryInfo at)
            throw new MountException(Directory.Exists(_root) ? "There is no such folder in the mount." : Gone);
        var page = new List<MountEntry>();
        foreach (var info in at.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = Skipped, IgnoreInaccessible = true }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!MountPath.IsName(info.Name) || (info is FileInfo && !IsWanted(info.Name)))
                continue;
            page.Add(Entry(info, folder.Length == 0 ? info.Name : $"{folder}/{info.Name}"));
            if (page.Count == PageSize)
                Give();
        }
        Give();

        // The folder could have been swapped for a link while it was read: then nothing of the page is given.
        void Give()
        {
            if (page.Count == 0)
                return;
            if (!IsStillInside(at.FullName))
                throw new MountException("There is no such folder in the mount.");
            if (page.Where(choose).ToList() is { Count: > 0 } chosen)
                add(chosen);
            page = [];
        }
    }

    /// <summary>Reads on another thread. Cancel lets go at once, also when a dead network drive doesn't answer.</summary>
    private static async IAsyncEnumerable<IReadOnlyList<MountEntry>> PagesAsync(Action<Action<IReadOnlyList<MountEntry>>> read, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var pages = Channel.CreateUnbounded<IReadOnlyList<MountEntry>>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        _ = Task.Run(() =>
        {
            try
            {
                read(page => pages.Writer.TryWrite(page));
                pages.Writer.Complete();
            }
            // Windows' own messages have the real path in them.
            catch (Exception ex) when (ex is not OperationCanceledException) { pages.Writer.Complete(ex as MountException ?? new MountException(Gone)); }
            catch (OperationCanceledException ex) { pages.Writer.Complete(ex); }
        }, CancellationToken.None);
        await foreach (var page in pages.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            yield return page;
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        lock (_gate)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
        _tell.Dispose();
    }

    /// <summary>A file's bytes and nothing else: no name, no handle, no writing, and no path in what goes wrong.</summary>
    private sealed class MountStream(FileStream file) : Stream
    {
        public override bool CanRead => file.CanRead;
        public override bool CanSeek => file.CanSeek;
        public override bool CanWrite => false;
        public override long Length => Try(() => file.Length);
        public override long Position { get => Try(() => file.Position); set => Try(() => file.Position = value); }
        public override int Read(byte[] buffer, int offset, int count) => Try(() => file.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer)
        {
            try { return file.Read(buffer); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new MountException("The file can't be read any more."); }
        }

        public override long Seek(long offset, SeekOrigin origin) => Try(() => file.Seek(offset, origin));
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                file.Dispose();
            base.Dispose(disposing);
        }

        private static T Try<T>(Func<T> read)
        {
            try { return read(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new MountException("The file can't be read any more."); }
        }
    }
}
