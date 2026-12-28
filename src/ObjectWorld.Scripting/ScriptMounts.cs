using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <summary>A session's mounts, and what its scripts want to hear about them. The host gives the mounts; the session ends it.</summary>
public sealed class MountPort(ScriptingSession session, IMountProvider provider) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Owner, string Mount), Listener> _listeners = [];
    private bool _disposed;

    internal IMountProvider Provider => session.Trusted ? provider : throw new InvalidOperationException("Mounts are only available to scripts in a trusted world.");

    /// <summary>Like the bus: the same behavior asking again replaces what it asked in an earlier run, so handlers don't pile up.</summary>
    internal void Listen(string owner, object run, string mount, IMountSource source, Action handler)
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            if (!_listeners.TryGetValue((owner, mount), out var listener) || listener.Run != run)
            {
                listener?.Stop();
                _listeners[(owner, mount)] = listener = new Listener(run, source, () => Tell(owner, mount));
            }
            listener.Handlers.Add(handler);
        }
    }

    internal void Forget(string owner, string mount, Action handler)
    {
        lock (_gate)
            if (_listeners.TryGetValue((owner, mount), out var listener))
                listener.Handlers.Remove(handler);
    }

    private void Tell(string owner, string mount)
    {
        Action[] handlers;
        lock (_gate)
            handlers = _disposed || !_listeners.TryGetValue((owner, mount), out var listener) ? [] : [.. listener.Handlers];
        if (handlers.Length == 0)
            return;
        session.Scheduler.TryEnqueue($"Mount {mount} changed", _ =>
        {
            if (!session.BehaviorsActive || session.World.IsClosed)
                return Task.CompletedTask;
            foreach (var handler in handlers)
            {
                try { handler(); }
                catch (Exception ex) when (!session.World.IsClosed)
                {
                    session.World.Diagnostics.Log(DiagnosticSeverity.Error, "mounts", $"A handler of Mounts[\"{mount}\"].Changed failed: {ex.Message}", session.World.WorldId);
                }
                catch (WorldClosedException) { }
            }
            return Task.CompletedTask;
        });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var listener in _listeners.Values)
                listener.Stop();
            _listeners.Clear();
        }
        (provider as IDisposable)?.Dispose();
    }

    private sealed class Listener
    {
        private readonly IMountSource _source;
        private readonly Action _tell;

        public Listener(object run, IMountSource source, Action tell)
        {
            (Run, _source, _tell) = (run, source, tell);
            _source.Changed += _tell;
        }

        public object Run { get; }
        public List<Action> Handlers { get; } = [];
        public void Stop() => _source.Changed -= _tell;
    }
}

/// <summary>
/// The <c>Mounts</c> global (Spec 42 §6): the folders of this computer that this world, or this app, asks for by name, read-only.
/// <c>Mounts["Music"].SearchAsync("queen")</c>. Files are found by looking or by asking the user, never by a typed path, because nobody
/// knows what is in the folder of another user.
/// </summary>
public sealed class ScriptMounts
{
    private readonly MountPort? _port;
    private readonly string _owner;

    internal ScriptMounts(MountPort? port, string owner) => (_port, _owner) = (port, owner);

    /// <summary>Mounts in a place that has none.</summary>
    public static readonly ScriptMounts None = new(null, "");

    private MountPort Port => _port ?? throw new InvalidOperationException("Mounts aren't available here.");

    /// <summary>The names that are declared, in the settings of the world or the app.</summary>
    public IReadOnlyList<string> Names => Port.Provider.Names;

    /// <summary>A declared mount. Whether it has a folder now is its <see cref="Mount.IsAvailable"/>.</summary>
    public Mount this[string name] =>
        Port.Provider is var provider && provider.Find(name) is { } source ? new Mount(this, Port, _owner, provider.Names.First(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)), source)
            : throw new KeyNotFoundException($"No mount named '{name}' is declared here. Add it under Mounts in the settings of the world, or of the app.");

    /// <summary>
    /// Finds the file or folder of a saved <see cref="MountItem.Reference"/>. False when it is gone, when the mount has no folder now, and
    /// for a reference that isn't this world's or app's own.
    /// </summary>
    public bool TryResolve(string? reference, [NotNullWhen(true)] out MountItem? item)
    {
        item = null;
        var provider = Port.Provider;
        if (!MountReference.TryRead(reference, provider.Owner, out var name, out var path) || path.Length == 0 || provider.Find(name) is not { } source)
            return false;
        try
        {
            using var limit = new CancellationTokenSource(Mount.Patience);
            if (source.FindAsync(path, limit.Token).GetAwaiter().GetResult() is not { } entry)
                return false;
            item = new MountItem(source, provider.Owner, name, entry);
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException) { return false; }
    }
}

/// <summary>A folder of the computer that a world or app asked for by name. What is in it is different for everyone, and can change at any time.</summary>
public sealed class Mount
{
    /// <summary>How long a drive that doesn't answer may hold up a script.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly object _run;
    private readonly MountPort _port;
    private readonly string _behavior;
    private readonly IMountSource _source;

    internal Mount(object run, MountPort port, string behavior, string name, IMountSource source) =>
        (_run, _port, _behavior, Name, _source) = (run, port, behavior, name, source);

    public string Name { get; }

    /// <summary>Whether there is a folder now that can be read. Always check it: the user may not have chosen one, or it is on a drive that is gone.</summary>
    public bool IsAvailable
    {
        get
        {
            if (_source.IsAvailable)
                return true;
            try
            {
                using var limit = new CancellationTokenSource(Patience);
                return _source.CheckAsync(limit.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException) { return false; }
        }
    }

    /// <summary>What is directly in the folder: files, and folders that can be listed in turn.</summary>
    /// <exception cref="MountException">The folder isn't available.</exception>
    public IAsyncEnumerable<MountItem> ListAsync(CancellationToken cancellationToken = default) => Items(_source, _port.Provider.Owner, Name, _source.ListAsync("", cancellationToken), cancellationToken);

    /// <summary>Files anywhere in the folder with this text in their name; all files for an empty text.</summary>
    /// <exception cref="MountException">The folder isn't available.</exception>
    public IAsyncEnumerable<MountItem> SearchAsync(string text = "", CancellationToken cancellationToken = default) => Items(_source, _port.Provider.Owner, Name, _source.SearchAsync(text ?? "", cancellationToken), cancellationToken);

    /// <summary>Asks the user to pick a file from the folder; null when they cancel.</summary>
    public async Task<MountItem?> PickAsync(CancellationToken cancellationToken = default)
    {
        var provider = _port.Provider;
        var path = await AlertCenter.WhileUserWaitsAsync(() => provider.PickAsync(Name, cancellationToken), cancellationToken).ConfigureAwait(false);
        return path is { Length: > 0 } && await _source.FindAsync(path, cancellationToken).ConfigureAwait(false) is { } entry ? new MountItem(_source, provider.Owner, Name, entry) : null;
    }

    /// <summary>Something in the folder changed, or it came or went. Not every drive tells. Asking again from the same behavior replaces its earlier handlers.</summary>
    public event Action? Changed
    {
        add
        {
            if (value is not null)
                _port.Listen(_behavior, _run, Name, _source, value);
        }
        remove
        {
            if (value is not null)
                _port.Forget(_behavior, Name, value);
        }
    }

    public override string ToString() => Name;

    internal static async IAsyncEnumerable<MountItem> Items(IMountSource source, Guid owner, string mount, IAsyncEnumerable<IReadOnlyList<MountEntry>> pages, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var page in pages.WithCancellation(cancellationToken).ConfigureAwait(false))
            foreach (var entry in page)
                yield return new MountItem(source, owner, mount, entry);
    }
}

/// <summary>A file or folder that was found in a mount, as it was then. Reading it can fail, so everything that opens it is a <c>Try…</c>.</summary>
public sealed class MountItem : IFileItem
{
    private readonly IMountSource _source;
    private readonly Guid _owner;
    private readonly string _mount;
    private readonly MountEntry _entry;

    internal MountItem(IMountSource source, Guid owner, string mount, MountEntry entry) => (_source, _owner, _mount, _entry) = (source, owner, mount, entry);

    public string Name => _entry.Name;

    /// <summary>Such as <c>.mp3</c>, in lower case; empty for a folder.</summary>
    public string Extension => IsFolder ? "" : Path.GetExtension(_entry.Name).ToLowerInvariant();

    public long Size => _entry.Size;
    public DateTimeOffset Modified => _entry.Modified;
    public bool IsFolder => _entry.IsFolder;

    /// <summary>
    /// A text to find it again with <c>Mounts.TryResolve</c>. Keep it in <c>App.Store</c> or <c>State</c>; a property that is saved with the
    /// world refuses it.
    /// </summary>
    public string Reference => MountReference.Write(_owner, _mount, _entry.Path);

    /// <summary>What is in it, when it is a folder; nothing for a file.</summary>
    /// <exception cref="MountException">The folder isn't available any more.</exception>
    public IAsyncEnumerable<MountItem> ListAsync(CancellationToken cancellationToken = default) =>
        Mount.Items(_source, _owner, _mount, IsFolder ? _source.ListAsync(_entry.Path, cancellationToken) : AsyncEnumerable.Empty<IReadOnlyList<MountEntry>>(), cancellationToken);

    bool IFileItem.IsMounted => true;

    IReadOnlyList<IFileItem> IFileItem.List()
    {
        using var limit = new CancellationTokenSource(Mount.Patience);
        try { return Task.Run(async () => await ListAsync(limit.Token).ToListAsync(limit.Token), limit.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { throw new IOException("The folder doesn't answer."); }
    }

    /// <summary>Opens a file to read; dispose the stream. False when it is gone, can't be read, or is a folder.</summary>
    public bool TryOpenRead([NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        return !IsFolder && _source.TryOpenRead(_entry.Path, out stream);
    }

    /// <summary>All of a small file. False also when it is larger than <paramref name="maxBytes"/>: read that with <see cref="TryOpenRead"/>.</summary>
    public bool TryReadBytes([NotNullWhen(true)] out byte[]? bytes, int maxBytes = ContentStoreExtensions.MaxWholeRead)
    {
        bytes = null;
        if (!TryOpenRead(out var stream))
            return false;
        using (stream)
        {
            try
            {
                using var all = new MemoryStream();
                var buffer = new byte[81920];
                while (stream.Read(buffer) is > 0 and var read)
                {
                    if (all.Length + read > maxBytes)
                        return false;
                    all.Write(buffer, 0, read);
                }
                bytes = all.ToArray();
                return true;
            }
            catch (IOException) { return false; }
        }
    }

    /// <summary>The text of a small file in UTF-8 or UTF-16. False when it can't be read or isn't text.</summary>
    public bool TryReadText([NotNullWhen(true)] out string? text, int maxBytes = ContentStoreExtensions.MaxWholeRead)
    {
        text = null;
        if (!TryReadBytes(out var bytes, maxBytes) || !TextFormat.TryRead(bytes, out var read, out _))
            return false;
        text = read;
        return true;
    }

    public override string ToString() => Name;
}
