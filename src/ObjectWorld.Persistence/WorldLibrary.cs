using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Persistence;

/// <summary>One world in the library, as recorded in the index.</summary>
/// <param name="Origin">"created", "imported", "duplicate" or "sample:&lt;key&gt;".</param>
/// <param name="TrustHash">Hash of all behavior source when the world was last trusted (<see cref="WorldLibrary.BehaviorHash"/>).</param>
public sealed record LibraryEntry(
    Guid Id,
    string Title,
    DateTimeOffset Created,
    DateTimeOffset? LastOpened,
    DateTimeOffset? LastSaved,
    string Origin,
    bool Trusted,
    string? TrustHash,
    DateTimeOffset? DeletedAt,
    int ObjectCount)
{
    public bool InTrash => DeletedAt is not null;
}

/// <summary>An earlier version of a world kept in its history.</summary>
/// <param name="IsOriginal">The world as it was before its documents became files (Spec 41 §10); never removed to make room.</param>
public sealed record WorldVersion(DateTimeOffset SavedAt, string Path, bool IsOriginal = false);

/// <summary>A checked world file whose file contents are in place, for <see cref="WorldLibrary.FinishImport"/> to add to the library.</summary>
public sealed record PreparedImport(LoadedWorld Loaded, WorldSnapshot Snapshot);

/// <summary>A copy whose file contents are in place, for <see cref="WorldLibrary.FinishDuplicate"/> to add to the library.</summary>
public sealed record PreparedDuplicate(Guid Of, LoadedWorld Loaded, WorldSnapshot Copy);

/// <summary>
/// The user's world library (spec 1b): one folder holding every world, named by world ID, with an
/// index of titles, dates, trust and origin, a version history and a trash. The index is a cache:
/// when it is missing or unreadable it is rebuilt from the world files, with everything untrusted.
/// File operations are synchronous and small; call them off the UI thread when convenient.
/// </summary>
public sealed partial class WorldLibrary
{
    public const int MaxVersions = 10;
    public static readonly TimeSpan VersionInterval = TimeSpan.FromMinutes(5);
    public const string UntitledTitle = "Untitled world";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly TimeProvider _time;
    private readonly Func<TypeRegistry>? _registryFactory;
    private readonly Dictionary<Guid, LibraryEntry> _entries = [];

    public WorldLibrary(string root, TimeProvider? time = null, Func<TypeRegistry>? registryFactory = null)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("The library folder is empty.", nameof(root));
        Root = Path.GetFullPath(root);
        // A drive root (from a mangled --library argument, say) would scatter Worlds and Trash folders across it.
        if (string.Equals(Path.TrimEndingDirectorySeparator(Root), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(Root) ?? ""), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"A drive root ({Root}) cannot be the world library; use a folder.", nameof(root));
        _time = time ?? TimeProvider.System;
        _registryFactory = registryFactory;
        Directory.CreateDirectory(WorldsDirectory);
        Directory.CreateDirectory(TrashDirectory);
        LoadIndex();
    }

    /// <summary><c>Documents\ObjectWorld</c>.</summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ObjectWorld");

    public string Root { get; }
    private string WorldsDirectory => Path.Combine(Root, "Worlds");
    private string TrashDirectory => Path.Combine(Root, "Trash");
    private string HistoryDirectory => Path.Combine(Root, "History");
    private string IndexPath => Path.Combine(Root, "library.json");

    /// <summary>Where each world's state database lives (Spec 29): <c>state/&lt;world id&gt;.db</c>. Created on first use, not by the library.</summary>
    public string StateFolder => Path.Combine(Root, "state");

    public string StatePath(Guid id) => Path.Combine(StateFolder, $"{id:D}.db");

    /// <summary>
    /// Called with a world's ID before its state file is copied, so a world that has it open can write
    /// what is pending into the file (a checkpoint).
    /// </summary>
    public Action<Guid>? StateAboutToBeCopied { get; set; }

    /// <summary>
    /// Called with a world's ID before its state file is deleted, so a world that has it open lets go of it.
    /// </summary>
    public Action<Guid>? StateAboutToBeDeleted { get; set; }

    /// <summary>A world was duplicated: the original's ID and the copy's. For what this computer keeps about worlds elsewhere.</summary>
    public event Action<Guid, Guid>? Duplicated;

    /// <summary>A world was deleted for good.</summary>
    public event Action<Guid>? DeletedForGood;

    /// <summary>Set when the index had to be rebuilt from the world files (trust was reset).</summary>
    public string? IndexWarning { get; private set; }

    /// <summary>Worlds not in the trash, most recently opened first.</summary>
    public IReadOnlyList<LibraryEntry> Worlds =>
        [.. _entries.Values.Where(e => !e.InTrash).OrderByDescending(e => e.LastOpened ?? e.LastSaved ?? e.Created).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Worlds in the trash, most recently deleted first.</summary>
    public IReadOnlyList<LibraryEntry> Trash => [.. _entries.Values.Where(e => e.InTrash).OrderByDescending(e => e.DeletedAt)];

    public LibraryEntry? Find(Guid id) => _entries.GetValueOrDefault(id);

    public string PathOf(Guid id) => Path.Combine(_entries.TryGetValue(id, out var e) && e.InTrash ? TrashDirectory : WorldsDirectory, $"{id:D}{WorldFormat.FileExtension}");

    // ---- Create, load, save ----

    /// <summary>Adds a world to the library and writes it at once.</summary>
    /// <param name="contents">Where the contents of the world's files are now, when that isn't the library.</param>
    public LibraryEntry Add(WorldSnapshot snapshot, WorldMetadata metadata, string origin, bool trusted, TypeRegistry? registry = null, IContentStore? contents = null)
    {
        if (_entries.ContainsKey(snapshot.WorldId))
            throw new InvalidOperationException($"The library already has a world with ID {snapshot.WorldId}.");
        if (contents is not null)
            CopyContents(snapshot, contents, null, default);
        var named = CheckContents(snapshot);
        var now = _time.GetUtcNow();
        var entry = new LibraryEntry(snapshot.WorldId, TitleOf(snapshot), now, now, now, origin, trusted,
            trusted ? BehaviorHash(snapshot) : null, null, ObjectCount(snapshot));
        WriteAtomically(PathOf(snapshot.WorldId), WorldDocumentSerializer.Serialize(snapshot, metadata, now, registry));
        _entries[entry.Id] = entry;
        SaveIndex();
        SavedWithFiles(snapshot, named);
        return entry;
    }

    /// <summary>Reads a world and marks it opened; <see cref="IsTrusted"/> says whether its behaviors may run.</summary>
    public LoadedWorld Open(Guid id) => Open(id, Peek(id));

    /// <summary>A world as it is saved, without opening it: nothing is converted, and it doesn't count as used.</summary>
    /// <exception cref="WorldLoadException">There is no such world, or it can't be read.</exception>
    public LoadedWorld Peek(Guid id) =>
        _entries.ContainsKey(id) ? Read(PathOf(id)) : throw new WorldLoadException($"The library has no world {id}.");

    /// <summary>An earlier version as it is saved, without restoring it.</summary>
    /// <exception cref="WorldLoadException">It can't be read.</exception>
    public LoadedWorld Peek(WorldVersion version) => Read(version.Path);

    /// <summary>Opens a world that was just read with <see cref="Peek(Guid)"/>.</summary>
    public LoadedWorld Open(Guid id, LoadedWorld loaded)
    {
        var entry = _entries.GetValueOrDefault(id) ?? throw new WorldLoadException($"The library has no world {id}.");
        StoreInline(id, loaded.InlineContents);
        if (LinkedFiles.NeedsFiles(loaded.Snapshot, loaded.Registry))
        {
            var converted = ConvertToFiles(id, PathOf(id), loaded);
            var changed = !ReferenceEquals(converted.Snapshot, loaded.Snapshot);
            loaded = converted;
            if (changed)
                SaveConverted(id, loaded);
        }
        Remember(loaded.Snapshot);
        _entries[id] = entry with { LastOpened = _time.GetUtcNow(), Title = TitleOf(loaded.Snapshot), ObjectCount = ObjectCount(loaded.Snapshot) };
        SaveIndex();
        return loaded;
    }

    private void SaveConverted(Guid id, LoadedWorld loaded)
    {
        try
        {
            BeforeStep?.Invoke("converted world");
            WriteAtomically(PathOf(id), WorldDocumentSerializer.Serialize(loaded.Snapshot, loaded.Metadata, _time.GetUtcNow(), loaded.Registry));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WorldLoadException($"The world's documents are to become files, but it could not be saved, so it was not opened: {ex.Message}", inner: ex);
        }
        WriteFileIndex(loaded.Snapshot);
    }

    /// <summary>
    /// Trusted when the world was trusted and its behavior code is what it was then; code changed
    /// outside the app makes it untrusted again.
    /// </summary>
    public bool IsTrusted(Guid id, WorldSnapshot snapshot) =>
        _entries.TryGetValue(id, out var e) && e.Trusted && e.TrustHash == BehaviorHash(snapshot);

    /// <summary>Why a world that was trusted no longer is, or null.</summary>
    public string? TrustLostReason(Guid id, WorldSnapshot snapshot) =>
        _entries.TryGetValue(id, out var e) && e.Trusted && e.TrustHash != BehaviorHash(snapshot)
            ? "Its behavior code changed outside ObjectWorld."
            : null;

    public void Trust(Guid id, WorldSnapshot snapshot) => Update(id, e => e with { Trusted = true, TrustHash = BehaviorHash(snapshot) });

    /// <summary>
    /// Writes the world (atomically). The replaced version goes to history when the newest history
    /// entry is older than <see cref="VersionInterval"/>. A trusted world's hash follows the saved code.
    /// </summary>
    public void Save(WorldSnapshot snapshot, WorldMetadata metadata, TypeRegistry? registry = null)
    {
        var id = snapshot.WorldId;
        var entry = _entries.GetValueOrDefault(id) ?? throw new InvalidOperationException($"The library has no world {id}.");
        var path = PathOf(id);
        var now = _time.GetUtcNow();
        var named = CheckContents(snapshot);
        BeforeStep?.Invoke("history");
        if (File.Exists(path) && (Versions(id).FirstOrDefault() is not { } newest || now - newest.SavedAt >= VersionInterval))
            KeepVersion(id, path, now);
        BeforeStep?.Invoke("world");
        WriteAtomically(path, WorldDocumentSerializer.Serialize(snapshot, metadata, now, registry));
        BeforeStep?.Invoke("library index");
        _entries[id] = entry with
        {
            LastSaved = now,
            Title = TitleOf(snapshot),
            ObjectCount = ObjectCount(snapshot),
            TrustHash = entry.Trusted ? BehaviorHash(snapshot) : entry.TrustHash,
        };
        SaveIndex();
        SavedWithFiles(snapshot, named);
    }

    // ---- Rename, duplicate ----

    /// <summary>Changes the title of a world that isn't open (an open world changes its own title property).</summary>
    public void Rename(Guid id, string title)
    {
        var loaded = Read(PathOf(id));
        var snapshot = WithTitle(loaded.Snapshot, title);
        WriteAtomically(PathOf(id), WorldDocumentSerializer.Serialize(snapshot, loaded.Metadata, _time.GetUtcNow(), loaded.Registry));
        Update(id, e => e with { Title = TitleOf(snapshot), TrustHash = e.Trusted ? BehaviorHash(snapshot) : e.TrustHash });
    }

    /// <summary>
    /// A copy with a new ID titled "&lt;title&gt; copy", trusted if the original is, with its own file contents (sharing the
    /// space where the drive can). Cancelling leaves nothing behind.
    /// </summary>
    public LibraryEntry Duplicate(Guid id) => FinishDuplicate(PrepareDuplicate(id));

    /// <summary>
    /// The slow half of <see cref="Duplicate"/>, for a background thread: copies the file contents of the saved world.
    /// The library doesn't list the copy until <see cref="FinishDuplicate"/>.
    /// </summary>
    public PreparedDuplicate PrepareDuplicate(Guid id, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var loaded = Read(PathOf(id));
        var copy = WithTitle(loaded.Snapshot with { WorldId = Guid.NewGuid() }, $"{TitleOf(loaded.Snapshot)} copy");
        try
        {
            CopyContents(copy, Store(id), progress, cancellationToken);
        }
        catch
        {
            TryDeleteDirectory(FilesDirectoryOf(copy.WorldId));
            throw;
        }
        return new PreparedDuplicate(id, loaded, copy);
    }

    public LibraryEntry FinishDuplicate(PreparedDuplicate prepared)
    {
        var (id, loaded, copy) = prepared;
        var original = _entries[id];
        Remember(copy); // what is missing in the original is missing in the copy too
        var entry = Add(copy, loaded.Metadata, "duplicate", original.Trusted && IsTrusted(id, loaded.Snapshot), loaded.Registry);
        CopyState(id, entry.Id);
        Duplicated?.Invoke(id, entry.Id);
        return entry;
    }

    // ---- Trash ----

    public void MoveToTrash(Guid id)
    {
        var entry = _entries[id];
        if (entry.InTrash)
            return;
        var from = PathOf(id);
        _entries[id] = entry with { DeletedAt = _time.GetUtcNow() };
        MoveFile(from, PathOf(id));
        SaveIndex();
    }

    public void Restore(Guid id)
    {
        var entry = _entries[id];
        if (!entry.InTrash)
            return;
        var from = PathOf(id);
        _entries[id] = entry with { DeletedAt = null };
        MoveFile(from, PathOf(id));
        SaveIndex();
    }

    /// <summary>The copy of a world has its state too (Spec 29 §1). A world with none gets none.</summary>
    private void CopyState(Guid from, Guid to)
    {
        var source = StatePath(from);
        if (!File.Exists(source))
            return;
        StateAboutToBeCopied?.Invoke(from);
        try
        {
            Directory.CreateDirectory(StateFolder);
            File.Copy(source, StatePath(to), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The copy still works, without its state.
        }
    }

    /// <summary>Removes the world, its history and its index entry for good.</summary>
    public void DeletePermanently(Guid id)
    {
        if (!_entries.ContainsKey(id))
            return;
        TryDelete(PathOf(id));
        TryDeleteDirectory(Path.Combine(HistoryDirectory, id.ToString("D")));
        TryDeleteDirectory(FilesDirectoryOf(id));
        _saved.Remove(id);
        _indexed.Remove(id);
        if (File.Exists(StatePath(id)))
        {
            StateAboutToBeDeleted?.Invoke(id);
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                TryDelete(StatePath(id) + suffix);
        }
        _entries.Remove(id);
        SaveIndex();
        DeletedForGood?.Invoke(id);
    }

    public void EmptyTrash()
    {
        foreach (var entry in Trash)
            DeletePermanently(entry.Id);
    }

    // ---- Import, export ----

    /// <summary>
    /// Copies a world file into the library, untrusted. A world whose ID is already in the library
    /// gets a new ID, so importing the same file twice gives two worlds.
    /// </summary>
    /// <exception cref="WorldLoadException">The file is not a valid world.</exception>
    public LibraryEntry Import(string file) => FinishImport(PrepareImport(file));

    /// <summary>
    /// The slow half of <see cref="Import"/>, for a background thread: checks everything and stores the file contents.
    /// The library doesn't list the world until <see cref="FinishImport"/>. A file that is refused leaves nothing behind.
    /// </summary>
    public PreparedImport PrepareImport(string file, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        bool isZip;
        try
        {
            isZip = File.Exists(file) && ZipPackage.IsZip(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WorldLoadException($"Could not read {file}: {ex.Message}", inner: ex);
        }
        using var package = isZip ? ZipPackage.Open(file, PackageDocument, FileLimits) : null;
        var loaded = package is null ? Read(file) : WorldDocumentSerializer.Deserialize(package.Document, _registryFactory);
        var snapshot = loaded.Snapshot;
        // Files kept for a world that is gone must not be mixed with these, nor removed if this fails.
        if (_entries.ContainsKey(snapshot.WorldId) || Directory.Exists(FilesDirectoryOf(snapshot.WorldId)))
            snapshot = snapshot with { WorldId = Guid.NewGuid() };
        snapshot = Dated(snapshot, _time.GetUtcNow());
        CheckLimits(snapshot);
        try
        {
            StoreInline(snapshot.WorldId, loaded.InlineContents);
            var inline = loaded.InlineContents.Select(b => ContentRef.Of(b)).ToHashSet();
            var named = NamedContents(snapshot).Where(c => !inline.Contains(c)).ToList();
            if (package is not null)
                package.Extract(named, Store(snapshot.WorldId), progress, cancellationToken);
            else if (named.Count > 0)
                throw new WorldLoadException("This world has files, but the file holds only their names. Export the world again to get them all.");
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(FilesDirectoryOf(snapshot.WorldId));
            if (ex is ContentStoreException)
                throw new WorldLoadException(ex.Message, inner: ex);
            throw;
        }
        return new PreparedImport(loaded, snapshot);
    }

    public LibraryEntry FinishImport(PreparedImport prepared) =>
        Add(prepared.Snapshot, prepared.Loaded.Metadata, "imported", trusted: false, prepared.Loaded.Registry);

    /// <summary>
    /// Writes the saved world to <paramref name="file"/> for someone else: a world document, or, when it has files, a zip with
    /// their contents (Spec 41 §4). The recycle bin and earlier versions stay behind.
    /// </summary>
    public void Export(Guid id, string file, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = PathOf(id);
        var loaded = Read(path);
        if (WithoutRecycleBin(loaded.Snapshot) is not { } snapshot)
        {
            WriteAtomically(Path.GetFullPath(file), File.ReadAllBytes(path));
            return;
        }
        var document = WorldDocumentSerializer.Serialize(snapshot, loaded.Metadata, _time.GetUtcNow(), loaded.Registry);
        if (NamedContents(snapshot).Any())
            ZipPackage.Write(file, PackageDocument, document, Trees(snapshot), Store(id), progress, cancellationToken);
        else
            WriteAtomically(Path.GetFullPath(file), document);
    }

    /// <summary>Whether exporting the saved world makes a zip, i.e. it has files that aren't deleted.</summary>
    public bool ExportsAsZip(Guid id)
    {
        try
        {
            return Read(PathOf(id)).Snapshot is var snapshot && WithoutRecycleBin(snapshot) is { } kept && NamedContents(kept).Any();
        }
        catch (WorldLoadException)
        {
            return false;
        }
    }

    /// <summary>A file name for exporting: the title with characters Windows refuses replaced.</summary>
    public static string ExportFileName(string title, bool zip = false)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. title.Select(c => invalid.Contains(c) ? '_' : c)]).Trim().TrimEnd('.');
        return (safe.Length == 0 ? "world" : safe) + (zip ? WorldFormat.ZipExtension : WorldFormat.FileExtension);
    }

    // ---- History ----

    /// <summary>Earlier versions, newest first, without the kept originals (<see cref="Originals"/>).</summary>
    public IReadOnlyList<WorldVersion> Versions(Guid id)
    {
        var directory = Path.Combine(HistoryDirectory, id.ToString("D"));
        if (!Directory.Exists(directory))
            return [];
        return [.. Directory.EnumerateFiles(directory, "*" + WorldFormat.FileExtension)
            .Select(f => new WorldVersion(ParseStamp(Path.GetFileName(f)), f))
            .OrderByDescending(v => v.SavedAt)];
    }

    /// <summary>Makes an earlier version the current one; the version it replaces is kept in history. Documents in it become files again.</summary>
    public LoadedWorld RestoreVersion(Guid id, WorldVersion version)
    {
        var loaded = Read(version.Path);
        StoreInline(id, loaded.InlineContents);
        if (LinkedFiles.NeedsFiles(loaded.Snapshot, loaded.Registry))
            loaded = ConvertToFiles(id, version.Path, loaded);
        var snapshot = loaded.Snapshot with { WorldId = id };
        var path = PathOf(id);
        var now = _time.GetUtcNow();
        if (File.Exists(path))
            KeepVersion(id, path, now);
        WriteAtomically(path, WorldDocumentSerializer.Serialize(snapshot, loaded.Metadata, now, loaded.Registry));
        Update(id, e => e with { LastSaved = now, Title = TitleOf(snapshot), ObjectCount = ObjectCount(snapshot), TrustHash = e.Trusted ? BehaviorHash(snapshot) : e.TrustHash });
        Remember(snapshot);
        WriteFileIndex(snapshot);
        return loaded with { Snapshot = snapshot };
    }

    private void KeepVersion(Guid id, string path, DateTimeOffset now)
    {
        var directory = Directory.CreateDirectory(Path.Combine(HistoryDirectory, id.ToString("D"))).FullName;
        var target = Path.Combine(directory, $"{now.UtcDateTime:yyyyMMdd'T'HHmmssfff}{WorldFormat.FileExtension}");
        File.Copy(path, target, overwrite: true);
        foreach (var old in Versions(id).Skip(MaxVersions))
            TryDelete(old.Path);
    }

    private static DateTimeOffset ParseStamp(string name) =>
        DateTimeOffset.TryParseExact(name[..^WorldFormat.FileExtension.Length], "yyyyMMdd'T'HHmmssfff", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : DateTimeOffset.MinValue;

    // ---- Samples and names ----

    /// <summary>The library's copy of a built-in sample, if any (also when in the trash).</summary>
    public LibraryEntry? FindSample(string key) =>
        _entries.Values.Where(e => e.Origin == $"sample:{key}").OrderByDescending(e => e.Created).FirstOrDefault();

    /// <summary>"Untitled world", then "Untitled world 2", … whichever is free among worlds not in the trash.</summary>
    public string NextUntitledTitle()
    {
        var titles = _entries.Values.Where(e => !e.InTrash).Select(e => e.Title).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!titles.Contains(UntitledTitle))
            return UntitledTitle;
        for (var n = 2; ; n++)
        {
            if (!titles.Contains($"{UntitledTitle} {n}"))
                return $"{UntitledTitle} {n}";
        }
    }

    public static string TitleOf(WorldSnapshot snapshot) =>
        snapshot.Root.Properties.TryGetValue(PropertyKeys.Title, out var title) && title is StringValue { Value.Length: > 0 } s ? s.Value : UntitledTitle;

    public static WorldSnapshot WithTitle(WorldSnapshot snapshot, string title) =>
        snapshot with
        {
            Objects = snapshot.Objects.SetItem(snapshot.RootId,
                snapshot.Root with { Properties = snapshot.Root.Properties.SetItem(PropertyKeys.Title, WorldValue.Of(title)) }),
        };

    private static int ObjectCount(WorldSnapshot snapshot) => Math.Max(0, snapshot.Objects.Count - 2);

    /// <summary>
    /// SHA-256 over every behavior's object, slot and source, in a stable order, including the
    /// behaviors inside apps (Spec 12 §7): trusting a world trusts its apps. Shared code files count
    /// too (Spec 13 §8), and so do expression bindings (Spec 17 §1); a world without any hashes as it always did.
    /// </summary>
    public static string BehaviorHash(WorldSnapshot snapshot)
    {
        var text = new StringBuilder();
        AppendBehaviors(text, snapshot, "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void AppendBehaviors(StringBuilder text, WorldSnapshot snapshot, string scope)
    {
        foreach (var obj in snapshot.Objects.Values.OrderBy(o => o.Id.ToString(), StringComparer.Ordinal))
        {
            foreach (var file in obj.Code)
                text.Append(scope).Append(obj.Id).Append('\u0004').Append(file.Name).Append('\u0004').Append(file.Source).Append('\u0002');
            foreach (var (slot, record) in obj.Behaviors)
                text.Append(scope).Append(obj.Id).Append('\u0001').Append(slot).Append('\u0001').Append(record.Source).Append('\u0002');
            foreach (var (key, binding) in obj.ExpressionBindings)
                text.Append(scope).Append(obj.Id).Append('\u0005').Append(key).Append('\u0005').Append(binding.Text).Append('\u0002');
            // Object IDs repeat between apps, so the app's own ID is part of each of its entries.
            if (obj.App is { } app)
                AppendBehaviors(text, app.World, $"{scope}{obj.Id}\u0003");
        }
    }

    // ---- Files and index ----

    private LoadedWorld Read(string path)
    {
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                throw new WorldLoadException($"File not found: {path}");
            if (info.Length > WorldFormat.MaxFileBytes)
                throw new WorldLoadException($"The file is larger than {WorldFormat.MaxFileBytes / (1024 * 1024)} MB.");
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WorldLoadException($"Could not read {path}: {ex.Message}", inner: ex);
        }
        return WorldDocumentSerializer.Deserialize(bytes, _registryFactory);
    }

    private void Update(Guid id, Func<LibraryEntry, LibraryEntry> change)
    {
        _entries[id] = change(_entries[id]);
        SaveIndex();
    }

    private sealed record IndexModel(int Version, List<LibraryEntry> Worlds);

    private void LoadIndex()
    {
        var indexed = new Dictionary<Guid, LibraryEntry>();
        var rebuilt = false;
        if (File.Exists(IndexPath))
        {
            try
            {
                foreach (var entry in JsonSerializer.Deserialize<IndexModel>(File.ReadAllBytes(IndexPath), JsonOptions)?.Worlds ?? [])
                    indexed[entry.Id] = entry;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                IndexWarning = $"The library index could not be read ({ex.Message}); it was rebuilt from the world files and every world is untrusted until you trust it again.";
                rebuilt = true;
            }
        }

        // The files are the truth: index entries without a file are dropped, files without an entry are added untrusted.
        foreach (var (directory, inTrash) in new[] { (WorldsDirectory, false), (TrashDirectory, true) })
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*" + WorldFormat.FileExtension))
            {
                if (!Guid.TryParse(Path.GetFileName(file)[..^WorldFormat.FileExtension.Length], out var id))
                    continue;
                if (indexed.TryGetValue(id, out var known))
                {
                    _entries[id] = known.InTrash == inTrash ? known : known with { DeletedAt = inTrash ? File.GetLastWriteTimeUtc(file) : null };
                    continue;
                }
                try
                {
                    var loaded = Read(file);
                    var written = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
                    _entries[id] = new LibraryEntry(id, TitleOf(loaded.Snapshot), written, null, written, "imported", false, null,
                        inTrash ? written : null, ObjectCount(loaded.Snapshot));
                    rebuilt = true;
                }
                catch (WorldLoadException)
                {
                    // Not a readable world; leave the file alone and don't list it.
                }
            }
        }
        if (rebuilt || indexed.Count != _entries.Count)
            SaveIndex();
    }

    private void SaveIndex() =>
        WriteAtomically(IndexPath, JsonSerializer.SerializeToUtf8Bytes(new IndexModel(1, [.. _entries.Values.OrderBy(e => e.Created)]), JsonOptions));

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void MoveFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
