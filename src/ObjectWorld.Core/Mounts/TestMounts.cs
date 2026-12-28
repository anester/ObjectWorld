using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;

namespace ObjectWorld.Core.Mounts;

/// <summary>What code gets instead of the real folders while its author tests it (Spec 42 §6, Test mounts).</summary>
public enum TestMountKind
{
    /// <summary>There is no folder.</summary>
    Missing,

    /// <summary>A folder with nothing in it.</summary>
    Empty,

    /// <summary>The real contents under made-up names, in another order each time.</summary>
    Scrambled,

    /// <summary>Files that are listed, and then don't open.</summary>
    Vanishing,
}

/// <summary>Makes the stand-ins. They read the real folder at most, through its own guards, and copy nothing.</summary>
public static class TestMounts
{
    public static string Describe(TestMountKind kind) => kind switch
    {
        TestMountKind.Missing => "No folder: IsAvailable is false.",
        TestMountKind.Empty => "A folder with nothing in it.",
        TestMountKind.Scrambled => "The real files under made-up names, in a new order each time.",
        _ => "Files that are listed, but fail to open.",
    };

    /// <param name="real">The folder chosen for the mount, or null when there is none: then there are small made-up files. The stand-in disposes it.</param>
    /// <param name="fileTypes">The types the mount lists.</param>
    public static IMountSource Create(TestMountKind kind, IMountSource? real, string fileTypes)
    {
        if (kind is TestMountKind.Missing or TestMountKind.Empty)
        {
            real?.Dispose();
            return new NothingMountSource(kind == TestMountKind.Empty);
        }
        var files = real ?? new MadeUpMountSource(fileTypes);
        return kind == TestMountKind.Scrambled ? new ScrambledMountSource(files) : new VanishingMountSource(files);
    }

    private static MountException Gone => new("The mounted folder isn't available.");

    private sealed class NothingMountSource(bool there) : IMountSource
    {
        public bool IsAvailable => there;
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(there);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) => Nothing(there && folder.Length == 0);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => Nothing(there);
        public Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) => Task.FromResult<MountEntry?>(null);

        public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
        {
            stream = null;
            return false;
        }

        private static async IAsyncEnumerable<IReadOnlyList<MountEntry>> Nothing(bool there)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            if (!there)
                throw Gone;
            yield break;
        }

        public event Action? Changed { add { } remove { } }
        public void Dispose() { }
    }

    private sealed class VanishingMountSource(IMountSource files) : IMountSource
    {
        public bool IsAvailable => files.IsAvailable;
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => files.CheckAsync(cancellationToken);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) => files.ListAsync(folder, cancellationToken);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => files.SearchAsync(text, cancellationToken);
        public Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) => files.FindAsync(path, cancellationToken);

        public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
        {
            stream = null;
            return false;
        }

        public event Action? Changed { add => files.Changed += value; remove => files.Changed -= value; }
        public void Dispose() => files.Dispose();
    }

    /// <summary>Every name on the way is made up, and leads to the real one only once it was listed here.</summary>
    private sealed class ScrambledMountSource(IMountSource files) : IMountSource
    {
        private static readonly string[] s_words = ["Amber", "Brücke", "Copper", "Driftwood", "Élan", "Fjord", "Gravel", "Harbour", "Indigo", "Juniper", "Kelp", "Lantern", "Meadow", "Niño", "Orchard", "Pebble"];

        private readonly Lock _gate = new();
        private readonly Dictionary<string, string> _shown = [];
        private readonly Dictionary<string, string> _real = [];

        public bool IsAvailable => files.IsAvailable;
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => files.CheckAsync(cancellationToken);

        private string? RealOf(string path)
        {
            lock (_gate)
                return path.Length == 0 ? "" : _real.GetValueOrDefault(path);
        }

        /// <summary>An entry of a folder, as it is shown: the same made-up name each time, so that a reference works while the test runs.</summary>
        private MountEntry Show(string folder, MountEntry entry)
        {
            lock (_gate)
            {
                if (!_shown.TryGetValue(entry.Path, out var path))
                {
                    do
                    {
                        var name = $"{s_words[Random.Shared.Next(s_words.Length)]} {s_words[Random.Shared.Next(s_words.Length)]} {Random.Shared.Next(100_000)}";
                        path = (folder.Length == 0 ? "" : folder + "/") + name + (entry.IsFolder ? "" : Path.GetExtension(entry.Name));
                    }
                    while (!_real.TryAdd(path, entry.Path));
                    _shown.Add(entry.Path, path);
                }
                return entry with { Path = path, Name = path[(path.LastIndexOf('/') + 1)..] };
            }
        }

        public async IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var real = RealOf(folder) ?? throw new MountException("There is no such folder.");
            await foreach (var page in files.ListAsync(real, cancellationToken).ConfigureAwait(false))
            {
                var shown = page.Select(e => Show(folder, e)).ToArray();
                Random.Shared.Shuffle(shown);
                yield return shown;
            }
        }

        public async IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // The names to look in are the made-up ones, which the folder doesn't know.
            var folders = new Queue<string>([""]);
            while (folders.TryDequeue(out var folder))
            {
                await using var pages = ListAsync(folder, cancellationToken).GetAsyncEnumerator(cancellationToken);
                while (true)
                {
                    try
                    {
                        if (!await pages.MoveNextAsync().ConfigureAwait(false))
                            break;
                    }
                    catch (MountException) when (folder.Length > 0) { break; } // it went meanwhile
                    foreach (var inner in pages.Current.Where(e => e.IsFolder))
                        folders.Enqueue(inner.Path);
                    if (pages.Current.Where(e => !e.IsFolder && e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } found)
                        yield return found;
                }
            }
        }

        public async Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) =>
            RealOf(path) is { } real && await files.FindAsync(real, cancellationToken).ConfigureAwait(false) is { } entry
                ? entry with { Path = path, Name = path[(path.LastIndexOf('/') + 1)..] } : null;

        public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
        {
            stream = null;
            return RealOf(path) is { } real && files.TryOpenRead(real, out stream);
        }

        public event Action? Changed { add => files.Changed += value; remove => files.Changed -= value; }
        public void Dispose() => files.Dispose();
    }

    /// <summary>A few small text files, for a mount without a folder. They have the types it lists, but there is only text in them.</summary>
    private sealed class MadeUpMountSource : IMountSource
    {
        private readonly List<(MountEntry Entry, string Folder, byte[] Contents)> _entries = [];

        public MadeUpMountSource(string fileTypes)
        {
            string[] types = [.. FolderMountSource.ParseTypes(fileTypes).Order(StringComparer.OrdinalIgnoreCase)];
            if (types.Length == 0)
                types = ["txt"];
            var when = DateTimeOffset.UtcNow.AddDays(-1);
            foreach (var folder in (string[])["", "First", "Second", "Second/Inner"])
            {
                if (folder.Length > 0)
                    _entries.Add((new MountEntry(folder, NameOf(folder), true, 0, when), FolderOf(folder), []));
                for (var i = 1; i <= Math.Max(3, types.Length); i++)
                {
                    var path = $"{(folder.Length == 0 ? "" : folder + "/")}File {i}.{types[(i - 1) % types.Length]}";
                    var contents = Encoding.UTF8.GetBytes($"Made-up file {_entries.Count + 1}\nfor testing.\n");
                    _entries.Add((new MountEntry(path, NameOf(path), false, contents.Length, when.AddMinutes(-_entries.Count)), folder, contents));
                }
            }
        }

        private static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];
        private static string FolderOf(string path) => path.LastIndexOf('/') is >= 0 and var at ? path[..at] : "";

        public bool IsAvailable => true;
        public Task<bool> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(true);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken) => Page(e => e.Folder == folder);
        public IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken) => Page(e => !e.Entry.IsFolder && e.Entry.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
        public Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken) => Task.FromResult<MountEntry?>(_entries.FirstOrDefault(e => e.Entry.Path == path).Entry);

        private async IAsyncEnumerable<IReadOnlyList<MountEntry>> Page(Func<(MountEntry Entry, string Folder, byte[] Contents), bool> which)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            yield return [.. _entries.Where(which).Select(e => e.Entry)];
        }

        public bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream)
        {
            stream = _entries.FirstOrDefault(e => e.Entry.Path == path && !e.Entry.IsFolder).Contents is { } contents ? new MemoryStream(contents, writable: false) : null;
            return stream is not null;
        }

        public event Action? Changed { add { } remove { } }
        public void Dispose() { }
    }
}
