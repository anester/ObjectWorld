using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Hosting;

/// <summary>Asks the user for a file of a mount: its name, the mount to look in, and what cancels it. The path, or null.</summary>
public delegate Task<string?> MountPicker(string name, IMountSource mount, CancellationToken cancellationToken);

/// <summary>
/// The mounts a world, or an App object in it, declares, each with the folder it has on this computer now (Spec 42 §4, §6). It follows the
/// declaration and the user's choices while the world is open.
/// </summary>
public sealed class DeclaredMounts : IMountProvider, IDisposable
{
    private readonly WorldRuntime _world;
    private readonly ObjectId? _app;
    private readonly MountChoices _choices;
    private readonly Func<IEnumerable<string>> _own;
    private readonly MountPicker? _picker;
    private readonly TestMountKind? _test;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Slot> _slots = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<MountDeclaration> _declared = [];
    private bool _disposed;

    /// <param name="app">The App object of the world that declares them; null for the world's own.</param>
    /// <param name="own">ObjectWorld's own folders, which can't be mounted.</param>
    /// <param name="test">Stand-ins instead of the folders, while an author tests.</param>
    public DeclaredMounts(WorldRuntime world, ObjectId? app, MountChoices choices, Func<IEnumerable<string>> own, MountPicker? picker = null, TestMountKind? test = null)
    {
        (_world, _app, _choices, _own, _picker, _test) = (world, app, choices, own, picker, test);
        _world.Changed += OnWorldChanged;
        _choices.Changed += Reread;
        Reread();
    }

    public Guid Owner => _app?.Value ?? _world.WorldId;

    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_gate)
                return [.. _declared.Select(m => m.Name)];
        }
    }

    public IMountSource? Find(string name)
    {
        lock (_gate)
            return !_disposed && _declared.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) ? _slots[name] : null;
    }

    public Task<string?> PickAsync(string name, CancellationToken cancellationToken) =>
        _picker is { } pick && Find(name) is { } mount ? pick(name, mount, cancellationToken)
            : throw new InvalidOperationException("Choosing a file needs a window to ask in.");

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.ObjectId == (_app ?? _world.RootId) && (change.Kind == WorldChangeKind.Deleted || change.Kind == WorldChangeKind.PropertiesChanged && change.ChangedKeys.Contains(PropertyKeys.Mounts)))
            Reread();
    }

    private void Reread()
    {
        if (_world.IsClosed)
            return;
        var declared = MountDeclarations.Parse(_world.TryGetSnapshot(_app ?? _world.RootId)?.GetProperty(PropertyKeys.Mounts).AsStringOrNull(), out _);
        List<Slot> changed = [];
        lock (_gate)
        {
            if (_disposed)
                return;
            _declared = declared;
            foreach (var mount in declared)
            {
                if (!_slots.TryGetValue(mount.Name, out var slot))
                    _slots.Add(mount.Name, slot = new Slot(_own));
                if (slot.Use(_choices.Find(_world.WorldId, _app?.Value, mount.Name), mount.FileTypes, _test))
                    changed.Add(slot);
            }
            // A script may still hold one that is no longer declared: it has nothing behind it.
            changed.AddRange(_slots.Where(s => !declared.Any(m => string.Equals(m.Name, s.Key, StringComparison.OrdinalIgnoreCase)) && s.Value.Use(null, "", null)).Select(s => s.Value));
        }
        foreach (var slot in changed)
            slot.Tell();
    }

    public void Dispose()
    {
        _world.Changed -= OnWorldChanged;
        _choices.Changed -= Reread;
        lock (_gate)
        {
            _disposed = true;
            foreach (var slot in _slots.Values)
                slot.Dispose();
        }
    }

    /// <summary>One name, whatever folder is behind it now.</summary>
    private sealed class Slot(Func<IEnumerable<string>> own) : IMountSource
    {
        private volatile IMountSource? _source;
        private (string? Folder, string Types, TestMountKind? Test) _uses;

        public event Action? Changed;

        /// <summary>True when that is another folder than before, or lists other types.</summary>
        public bool Use(string? folder, string types, TestMountKind? test)
        {
            if (_uses == (folder, types, test))
                return false;
            _uses = (folder, types, test);
            Drop();
            IMountSource? source = folder is null ? null : new GuardedMountSource(folder, types, own);
            if (test is { } kind)
                source = TestMounts.Create(kind, source, types);
            if (source is null)
                return true;
            source.Changed += Tell;
            _source = source;
            _ = source.CheckAsync(CancellationToken.None);
            return true;
        }

        public void Tell() => Changed?.Invoke();
        public bool IsAvailable => _source?.IsAvailable == true;
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => _source?.CheckAsync(cancellationToken) ?? Task.FromResult(false);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) => _source?.ListAsync(folder, cancellationToken) ?? Nothing(cancellationToken);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => _source?.SearchAsync(text, cancellationToken) ?? Nothing(cancellationToken);
        public Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) => _source?.FindAsync(path, cancellationToken) ?? Task.FromResult<MountEntry?>(null);

        public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
        {
            stream = null;
            return _source?.TryOpenRead(path, out stream) == true;
        }

        private static async IAsyncEnumerable<IReadOnlyList<MountEntry>> Nothing([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
                throw new MountException("No folder is chosen for it on this computer yet.");
            yield break;
        }

        private void Drop()
        {
            if (_source is not { } old)
                return;
            _source = null;
            old.Changed -= Tell;
            old.Dispose();
        }

        public void Dispose() => Drop();
    }
}
