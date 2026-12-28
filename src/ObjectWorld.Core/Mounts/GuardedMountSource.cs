using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace ObjectWorld.Core.Mounts;

/// <summary>
/// A folder that a user chose, read only while <see cref="MountRules"/> allow it: the folder may become a link to somewhere else, and the
/// file that says which one it is can be edited. It is looked for again while it isn't there, so that it comes back by itself.
/// </summary>
public sealed class GuardedMountSource : IMountSource
{
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);

    /// <summary>How long an answer of the rules counts, so that reading many files doesn't ask for each.</summary>
    private const long AnswerCounts = 1_000;

    private readonly string _folder;
    private readonly Func<IEnumerable<string>> _own;
    private readonly FolderMountSource _source;
    private readonly Timer _look;
    private long _allowedAt = long.MinValue;
    private volatile bool _isAvailable;
    private volatile bool _disposed;

    /// <param name="own">ObjectWorld's own folders, which can't be mounted.</param>
    public GuardedMountSource(string folder, string fileTypes, Func<IEnumerable<string>> own)
    {
        (_folder, _own, _source) = (folder, own, new FolderMountSource(folder, fileTypes));
        _look = new Timer(_ => _ = CheckAsync(CancellationToken.None));
        _source.Changed += OnSourceChanged;
    }

    /// <inheritdoc/>
    public event Action? Changed;

    /// <inheritdoc/>
    public bool IsAvailable => _isAvailable;

    /// <summary>Why the folder can't be read, or null. It looks at the disk.</summary>
    private string? Refusal()
    {
        if (_disposed)
            return "The mounted folder isn't available.";
        if (Environment.TickCount64 - Interlocked.Read(ref _allowedAt) is >= 0 and < AnswerCounts)
            return null;
        var refused = MountRules.Refuse(_folder, _own());
        if (refused is null)
            Interlocked.Exchange(ref _allowedAt, Environment.TickCount64);
        return refused;
    }

    /// <inheritdoc/>
    public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.Run(async () =>
    {
        var there = Refusal() is null && await _source.CheckAsync(CancellationToken.None).ConfigureAwait(false);
        Now(there);
        return there;
    }, CancellationToken.None).WaitAsync(cancellationToken);

    private void OnSourceChanged()
    {
        if (!_source.IsAvailable)
            Interlocked.Exchange(ref _allowedAt, long.MinValue);
        if (_source.IsAvailable == _isAvailable)
            Changed?.Invoke(); // something in it
        else
            Now(_source.IsAvailable);
    }

    private void Now(bool there)
    {
        if (_disposed)
            return;
        var changed = there != _isAvailable;
        _isAvailable = there;
        try { _look.Change(there ? Timeout.InfiniteTimeSpan : LookAgain, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { return; }
        if (changed)
            Changed?.Invoke();
    }

    private async IAsyncEnumerable<IReadOnlyList<MountEntry>> Allowed(IAsyncEnumerable<IReadOnlyList<MountEntry>> pages, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (await Task.Run(Refusal, CancellationToken.None).WaitAsync(cancellationToken).ConfigureAwait(false) is { } refused)
        {
            Now(false);
            throw new MountException(refused);
        }
        if (!_isAvailable)
            await CheckAsync(cancellationToken).ConfigureAwait(false); // so that it is watched from now on
        await foreach (var page in pages.WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return page;
    }

    /// <inheritdoc/>
    public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) => Allowed(_source.ListAsync(folder, cancellationToken), cancellationToken);

    /// <inheritdoc/>
    public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => Allowed(_source.SearchAsync(text, cancellationToken), cancellationToken);

    /// <inheritdoc/>
    public async Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) =>
        await Task.Run(Refusal, CancellationToken.None).WaitAsync(cancellationToken).ConfigureAwait(false) is null
            ? await _source.FindAsync(path, cancellationToken).ConfigureAwait(false) : null;

    /// <inheritdoc/>
    public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        return Refusal() is null && _source.TryOpenRead(path, out stream);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _source.Changed -= OnSourceChanged;
        _look.Dispose();
        _source.Dispose();
    }
}
