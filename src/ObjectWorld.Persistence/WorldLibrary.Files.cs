using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Persistence;

/// <summary>What clean-up did (Spec 41 §3).</summary>
/// <param name="Stopped">Why nothing was deleted, when something that may name contents couldn't be read; null otherwise.</param>
public sealed record CleanUpResult(int Deleted, long Bytes, string? Stopped);

/// <summary>The file names of a world as last saved, from its <c>Files</c> folder, for getting files back without the world.</summary>
public sealed record RecoverableFiles(Guid WorldId, string Title, DateTimeOffset SavedAt, int FileCount, bool InLibrary);

/// <summary>The contents of worlds' files (Spec 41 §1, §3): <c>Files/&lt;world id&gt;</c>, with a copy of the names beside them.</summary>
public sealed partial class WorldLibrary
{
    /// <summary>Contents younger than this are never cleaned up: something may be about to name them.</summary>
    public static readonly TimeSpan CleanUpAge = TimeSpan.FromHours(24);

    private readonly Dictionary<Guid, DiskContentStore> _stores = [];

    /// <summary>What each world's saved version names, so saving only checks what is new.</summary>
    private readonly Dictionary<Guid, HashSet<string>> _saved = [];
    private readonly Dictionary<Guid, (FileTree Files, string Title)> _indexed = [];

    /// <summary>For tests: called before each step of saving; throwing stops it there, as a crash would.</summary>
    internal Action<string>? BeforeStep { get; set; }

    private const string PackageDocument = "world.json";

    /// <summary>This computer's limits (Spec 41 §5), for what may be imported.</summary>
    public WorldFileLimits FileLimits { get; set; } = WorldFileLimits.Default;

    private static IReadOnlyList<FileTree> Trees(WorldSnapshot world) =>
        [world.Files, .. world.Objects.Values.Where(o => o.App is not null).Select(o => o.App!.World.Files)];

    /// <summary>The world as it is exported, or null when it has no files at all and its saved document will do.</summary>
    private static WorldSnapshot? WithoutRecycleBin(WorldSnapshot world)
    {
        if (Trees(world).All(t => t.IsEmpty))
            return null;
        return world with
        {
            Files = world.Files.WithoutDeleted(),
            Objects = world.Objects.SetItems(world.Objects.Where(o => o.Value.App is { World.Files.IsEmpty: false })
                .Select(o => KeyValuePair.Create(o.Key, o.Value with { App = o.Value.App!.WithoutDeletedFiles() }))),
        };
    }

    private void CheckLimits(WorldSnapshot snapshot)
    {
        if (snapshot.Files.Count > FileLimits.MaxEntries)
            throw new WorldLoadException($"The world has {snapshot.Files.Count:N0} files and folders; at most {FileLimits.MaxEntries:N0} are allowed. Raise \"Entries in a world\" in Settings, World files to import it.");
        foreach (var content in NamedContents(snapshot))
            ZipPackage.CheckSize(content.Size, FileLimits);
        if (NamedContents(snapshot).DistinctBy(c => c.Hash).Sum(c => c.Size) > FileLimits.MaxWorldBytes)
            throw ZipPackage.TooLarge(FileLimits);
    }

    private string FilesDirectory => Path.Combine(Root, "Files");

    private string FilesDirectoryOf(Guid id) => Path.Combine(FilesDirectory, id.ToString("D"));

    private string FileIndexPath(Guid id) => Path.Combine(FilesDirectoryOf(id), "index.json");

    /// <summary>Where a world's file contents are. Always the same store for the same world, and safe from any thread.</summary>
    public IContentStore Contents(Guid id) => Store(id);

    private DiskContentStore Store(Guid id)
    {
        lock (_stores)
            return _stores.TryGetValue(id, out var store) ? store : _stores[id] = new DiskContentStore(FilesDirectoryOf(id), _time);
    }

    /// <summary>Every content a world names: its files, its recycle bin, and its apps' own files.</summary>
    public static IEnumerable<ContentRef> NamedContents(WorldSnapshot world) =>
        world.Files.Contents.Concat(world.Objects.Values.Where(o => o.App is not null).SelectMany(o => o.App!.World.Files.Contents));

    /// <summary>
    /// Refuses to save a world that names contents that were never stored. Contents that were already missing in the
    /// saved version don't stop the rest of the world from being saved.
    /// </summary>
    /// <returns>What the world names, for <see cref="SavedWithFiles"/>.</returns>
    private HashSet<string> CheckContents(WorldSnapshot snapshot)
    {
        var store = Store(snapshot.WorldId);
        var known = _saved.GetValueOrDefault(snapshot.WorldId);
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (var content in NamedContents(snapshot))
        {
            if (named.Add(content.Hash) && known?.Contains(content.Hash) != true && !store.Exists(content.Hash))
                throw new IOException($"The contents of a file ({WorldFileLimits.Describe(content.Size)}) are not in the library, so the world was not saved.");
        }
        return named;
    }

    /// <summary>After the world itself is safely written: remembers what it names, and copies the names beside the contents.</summary>
    private void SavedWithFiles(WorldSnapshot snapshot, HashSet<string> named)
    {
        _saved[snapshot.WorldId] = named;
        WriteFileIndex(snapshot);
    }

    private void Remember(WorldSnapshot snapshot) =>
        _saved[snapshot.WorldId] = [.. NamedContents(snapshot).Select(c => c.Hash)];

    /// <summary>Stores contents that a document carried inline (Spec 41 §4), before anything names them.</summary>
    private void StoreInline(Guid id, IReadOnlyList<byte[]> contents)
    {
        foreach (var bytes in contents)
            Store(id).Add(bytes);
    }

    /// <summary>Copies the contents a world names from another store; ones that are missing there are left out.</summary>
    private void CopyContents(WorldSnapshot snapshot, IContentStore from, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var to = Store(snapshot.WorldId);
        if (ReferenceEquals(from, to))
            return;
        var all = NamedContents(snapshot).DistinctBy(c => c.Hash).ToList();
        var total = Math.Max(1, all.Sum(c => c.Size));
        long done = 0;
        foreach (var content in all)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!to.Exists(content.Hash) && !(from is DiskContentStore disk && to.TryLink(disk, content.Hash)) && from.Exists(content.Hash))
            {
                using var stream = from.Open(content);
                to.Add(stream, cancellationToken: cancellationToken);
            }
            done += content.Size;
            progress?.Report((double)done / total);
        }
    }

    // ---- Documents that become files (Spec 41 §10) ----

    private string OriginalsDirectory(Guid id) => Path.Combine(HistoryDirectory, id.ToString("D"), "original");

    /// <summary>The world as it was before its documents became files, newest first. Kept until the world is deleted for good.</summary>
    public IReadOnlyList<WorldVersion> Originals(Guid id) =>
        !Directory.Exists(OriginalsDirectory(id)) ? []
        : [.. Directory.EnumerateFiles(OriginalsDirectory(id), "*" + WorldFormat.FileExtension)
            .Select(f => new WorldVersion(ParseStamp(Path.GetFileName(f)), f, IsOriginal: true)).OrderByDescending(v => v.SavedAt)];

    /// <summary>The world with its documents as files. The file it was read from is kept first, exactly as it is; nothing else is written but contents. The same world when there was nothing to do.</summary>
    /// <exception cref="WorldLoadException">The original couldn't be kept, so nothing was converted.</exception>
    private LoadedWorld ConvertToFiles(Guid id, string source, LoadedWorld loaded)
    {
        // Worked out in memory first: a world where nothing can become a file stays as it is, however often it is opened.
        BeforeStep?.Invoke("converting");
        var made = new InMemoryContentStore();
        var kept = new List<string>();
        var snapshot = FileConversion.Convert(loaded.Snapshot, new LinkedFiles(loaded.Registry, made, FileLimits, _time.GetUtcNow()), loaded.Registry, kept);
        loaded = loaded with { Warnings = [.. loaded.Warnings, .. kept] };
        if (ReferenceEquals(snapshot.Objects, loaded.Snapshot.Objects))
            return loaded;
        try
        {
            KeepOriginal(id, source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WorldLoadException($"The world's documents are to become files, but a copy of the world as it is could not be kept first, so it was not opened or changed: {ex.Message}", inner: ex);
        }
        BeforeStep?.Invoke("contents");
        try
        {
            foreach (var content in made.List())
            {
                using var stream = made.Open(new ContentRef(content.Hash, content.Size));
                Store(id).Add(stream);
            }
        }
        catch (IOException ex)
        {
            throw new WorldLoadException($"The world's documents are to become files, but they could not be stored, so it was not opened or changed: {ex.Message}", inner: ex);
        }
        return loaded with { Snapshot = snapshot };
    }

    private void KeepOriginal(Guid id, string source)
    {
        BeforeStep?.Invoke("original");
        var bytes = File.ReadAllBytes(source);
        if (Originals(id).Any(o => new FileInfo(o.Path).Length == bytes.Length && File.ReadAllBytes(o.Path).AsSpan().SequenceEqual(bytes)))
            return;
        var at = _time.GetUtcNow().UtcDateTime;
        string target;
        do
        {
            target = Path.Combine(OriginalsDirectory(id), $"{at:yyyyMMdd'T'HHmmssfff}{WorldFormat.FileExtension}");
            at = at.AddMilliseconds(1);
        }
        while (File.Exists(target));
        WriteAtomically(target, bytes);
        if (!File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
            throw new IOException("The copy is not the same as the world.");
    }

    /// <summary>Files that a document carried without dates are from now.</summary>
    private static WorldSnapshot Dated(WorldSnapshot world, DateTimeOffset now)
    {
        FileTree Date(FileTree files) =>
            files.Entries.Values.Any(e => e.Created == DateTimeOffset.UnixEpoch)
                ? FileTree.TryCreate([.. files.Entries.Values.Select(e => e.Created == DateTimeOffset.UnixEpoch ? e with { Created = now, Modified = now } : e)], out _) ?? files
                : files;
        return world with
        {
            Files = Date(world.Files),
            Objects = world.Objects.SetItems(world.Objects.Where(o => o.Value.App is { World.Files.IsEmpty: false })
                .Select(o => KeyValuePair.Create(o.Key, o.Value with { App = o.Value.App! with { World = o.Value.App.World with { Files = Date(o.Value.App.World.Files) } } }))),
        };
    }

    // ---- The names beside the contents ----

    private void WriteFileIndex(WorldSnapshot snapshot)
    {
        var title = TitleOf(snapshot);
        var apps = snapshot.Objects.Values.Where(o => o.App is { World.Files.IsEmpty: false }).ToList();
        // Nothing to write for a world that never had files, nor when only objects changed.
        if (snapshot.Files.IsEmpty && apps.Count == 0 && !File.Exists(FileIndexPath(snapshot.WorldId)))
            return;
        if (apps.Count == 0 && _indexed.TryGetValue(snapshot.WorldId, out var last) && ReferenceEquals(last.Files, snapshot.Files) && last.Title == title)
            return;
        try
        {
            BeforeStep?.Invoke("files index");
            var buffer = new ArrayBufferWriter<byte>();
            using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, NewLine = "\n" }))
            {
                w.WriteStartObject();
                w.WriteString("format", "objectworld-files");
                w.WriteNumber("formatVersion", 1);
                w.WriteString("worldId", snapshot.WorldId);
                w.WriteString("title", title);
                w.WriteString("savedAt", _time.GetUtcNow());
                FileTreeJson.Write(w, snapshot.Files);
                w.WriteStartArray("apps");
                foreach (var app in apps)
                {
                    w.WriteStartObject();
                    w.WriteString("name", app.Name ?? "App");
                    FileTreeJson.Write(w, app.App!.World.Files);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            WriteAtomically(FileIndexPath(snapshot.WorldId), buffer.WrittenSpan.ToArray());
            _indexed[snapshot.WorldId] = (snapshot.Files, title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The world is saved; the copy of the names is written again next time.
            _indexed.Remove(snapshot.WorldId);
        }
    }

    private sealed record FileIndex(Guid WorldId, string Title, DateTimeOffset SavedAt, FileTree Files, IReadOnlyList<(string Name, FileTree Files)> Apps);

    private FileIndex ReadFileIndex(Guid id)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllBytes(FileIndexPath(id))) is not JsonObject root || root["format"]?.GetValue<string>() != "objectworld-files")
                throw new WorldLoadException("The list of files is not valid.");
            var ignored = new List<byte[]>();
            return new FileIndex(id, root["title"]?.GetValue<string>() ?? UntitledTitle,
                DateTimeOffset.TryParse(root["savedAt"]?.GetValue<string>(), out var at) ? at : DateTimeOffset.MinValue,
                FileTreeJson.Read(root["files"], ignored),
                [.. (root["apps"] as JsonArray ?? []).OfType<JsonObject>().Select(a => (a["name"]?.GetValue<string>() ?? "App", FileTreeJson.Read(a["files"], ignored)))]);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            throw new WorldLoadException($"The list of files could not be read: {ex.Message}", inner: ex);
        }
    }

    /// <summary>Worlds whose files can be recovered, also when the world itself is gone or unreadable; the latest first.</summary>
    public IReadOnlyList<RecoverableFiles> Recoverable()
    {
        if (!Directory.Exists(FilesDirectory))
            return [];
        var found = new List<RecoverableFiles>();
        foreach (var directory in Directory.EnumerateDirectories(FilesDirectory))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "D", out var id) || !File.Exists(FileIndexPath(id)))
                continue;
            try
            {
                var index = ReadFileIndex(id);
                var count = index.Apps.Select(a => a.Files).Append(index.Files).Sum(t => t.Entries.Values.Count(e => !e.IsFolder));
                if (count > 0)
                    found.Add(new RecoverableFiles(id, index.Title, index.SavedAt, count, _entries.ContainsKey(id)));
            }
            catch (WorldLoadException)
            {
                // No list of names, so nothing to offer.
            }
        }
        return [.. found.OrderByDescending(f => f.SavedAt)];
    }

    /// <summary>
    /// Writes a world's files with their names into a new folder inside <paramref name="folder"/>, from the names kept beside
    /// the contents (Spec 41 §3). What was in the recycle bin goes into a folder of its own, and so do each app's files.
    /// </summary>
    /// <returns>The folder that was made, and what was written.</returns>
    /// <exception cref="WorldLoadException">The names couldn't be read.</exception>
    public (string Folder, FileExportResult Result) RecoverFiles(Guid id, string folder, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var index = ReadFileIndex(id);
        var store = Store(id);
        var name = WorldPath.FreeName(WorldPath.MakeName(index.Title, "Recovered files"), n => Path.Exists(Path.Combine(folder, n)));
        var target = Path.Combine(Path.GetFullPath(folder), name);
        Directory.CreateDirectory(target);
        var written = 0;
        var problems = new List<string>();
        void Export(FileTree files, IReadOnlyList<FileId>? ids, string into)
        {
            var result = WorldFileExport.Export(files, store, ids, into, cancellationToken: cancellationToken,
                progress: progress is null ? null : new Offset(progress, written));
            written += result.Written;
            problems.AddRange(result.Problems);
        }
        string Beside(string wanted) => Path.Combine(target, WorldPath.FreeName(wanted, n => Path.Exists(Path.Combine(target, n))));

        Export(index.Files, null, target);
        if (index.Files.RecycleBin.Any())
            Export(index.Files, [.. index.Files.RecycleBin.Select(e => e.Id)], Beside("Recycle bin"));
        foreach (var (app, files) in index.Apps)
            Export(files, null, Beside(WorldPath.MakeName(app, "App")));
        return (target, new FileExportResult(written, problems));
    }

    private sealed class Offset(IProgress<int> inner, int start) : IProgress<int>
    {
        public void Report(int value) => inner.Report(start + value);
    }

    // ---- Clean-up ----

    /// <summary>
    /// Deletes contents that nothing names any more (Spec 41 §3): not the saved world, its apps or recycle bin, no earlier
    /// version or kept original, and none of <paramref name="alsoNamed"/>; and only when they are over a day old. When any
    /// saved version can't be read, nothing is deleted. The work is done on a background thread.
    /// </summary>
    /// <param name="alsoNamed">What the open world names now: its files, what undo can bring back, and running app instances.</param>
    public Task<CleanUpResult> CleanUpAsync(Guid id, IEnumerable<ContentRef> alsoNamed, CancellationToken cancellationToken = default)
    {
        var store = Store(id);
        if (!Directory.Exists(store.Folder))
            return Task.FromResult(new CleanUpResult(0, 0, null));
        var named = new HashSet<string>(alsoNamed.Select(c => c.Hash), StringComparer.Ordinal);
        byte[] world;
        try
        {
            // Read here, as saving does its work here too: a save can't replace a file that is being read.
            world = File.ReadAllBytes(PathOf(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(CouldNotRead("the world", ex));
        }
        return Task.Run(() => CleanUp(id, store, world, named, cancellationToken), cancellationToken);
    }

    private static CleanUpResult CouldNotRead(string what, Exception ex) =>
        new(0, 0, $"Nothing was cleaned up, because {what} could not be read, and it may name files: {ex.Message}");

    private CleanUpResult CleanUp(Guid id, DiskContentStore store, byte[] world, HashSet<string> named, CancellationToken cancellationToken)
    {
        var before = _time.GetUtcNow() - CleanUpAge;
        var reading = "the world";
        IReadOnlyList<StoredContent> stored;
        try
        {
            // Listed before the versions are read: what is added from here on is recent, and so left alone.
            stored = store.List();
            FileTreeJson.CollectHashes(world, named);
            var history = Path.Combine(HistoryDirectory, id.ToString("D"));
            reading = "the list of its earlier versions";
            if (Directory.Exists(history))
            {
                // Every file, whatever it is called, in every folder: an original, or something put aside by hand.
                foreach (var file in Directory.EnumerateFiles(history, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp", StringComparison.Ordinal)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    reading = $"the earlier version {Path.GetFileName(file)}";
                    FileTreeJson.CollectHashes(File.ReadAllBytes(file), named);
                }
            }
        }
        catch (Exception ex) when (ex is WorldLoadException or IOException or UnauthorizedAccessException)
        {
            return CouldNotRead(reading, ex);
        }

        var (count, bytes) = (0, 0L);
        foreach (var content in stored)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!named.Contains(content.Hash) && store.DeleteIfOlder(content.Hash, before))
            {
                count++;
                bytes += content.Size;
            }
        }
        store.DeleteLeftovers(before);
        return new CleanUpResult(count, bytes, null);
    }

    /// <summary>The size of everything stored for a world: its files and what only earlier versions name.</summary>
    public long StoredBytes(Guid id) => Store(id).List().Sum(c => c.Size);

    /// <summary>
    /// Reads every named content through and checks its hash; the paths of the ones that are missing or damaged, with the reason.
    /// </summary>
    public static IReadOnlyList<string> CheckFiles(WorldSnapshot world, IContentStore store, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var trees = world.Objects.Values.Where(o => o.App is not null).Select(o => (Prefix: $"{o.Name ?? "App"}: ", o.App!.World.Files)).Prepend((Prefix: "", world.Files)).ToList();
        var total = Math.Max(1, trees.Sum(t => t.Files.TotalBytes));
        long done = 0;
        var checkedContents = new Dictionary<string, string?>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var (prefix, files) in trees)
        {
            foreach (var entry in files.Entries.Values.Where(e => !e.IsFolder))
            {
                var content = entry.Content!.Value;
                if (!checkedContents.TryGetValue(content.Hash, out var problem))
                {
                    checkedContents[content.Hash] = problem = store.Verify(content, cancellationToken);
                    done += content.Size;
                    progress?.Report(Math.Min(1, (double)done / total));
                }
                if (problem is not null)
                    problems.Add($"{prefix}{files.PathOf(entry.Id)}: {problem}");
            }
        }
        return [.. problems.Order(StringComparer.CurrentCultureIgnoreCase)];
    }
}

internal static partial class HardLink
{
    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string newFile, string existingFile, IntPtr security);

    /// <summary>Gives a file a second name on the same drive; false when that isn't possible, e.g. on another file system.</summary>
    public static bool TryCreate(string newFile, string existingFile) =>
        OperatingSystem.IsWindows() && CreateHardLink(newFile, existingFile, IntPtr.Zero);
}
