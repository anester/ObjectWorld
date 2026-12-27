using System.Collections.Immutable;

namespace ObjectWorld.Core.Files;

/// <summary>Identity of a file or folder in a world. It never changes, whatever it is renamed to or wherever it is moved.</summary>
public readonly record struct FileId(Guid Value)
{
    public static FileId New() => new(Guid.NewGuid());

    public bool IsEmpty => Value == Guid.Empty;

    public override string ToString() => Value.ToString("D");
}

/// <summary>One file or folder.</summary>
/// <param name="ParentId">The folder it is in; null at the top.</param>
/// <param name="Content">The stored contents; null for a folder, and only for a folder.</param>
public sealed record FileEntry(FileId Id, FileId? ParentId, string Name, ContentRef? Content)
{
    public bool IsFolder => Content is null;
    public long Size => Content?.Size ?? 0;

    /// <summary>The file type's ID (Spec 41 §6), kept even when nothing here knows that type; null for a folder or a plain file.</summary>
    public string? TypeId { get; init; }

    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Modified { get; init; }

    /// <summary>Stops people from changing the file, not scripts.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Set on what was deleted, not on what is inside it: it is in the recycle bin, and remembers its folder.</summary>
    public DateTimeOffset? DeletedAt { get; init; }
}

/// <summary>
/// The files and folders of one world, immutable (Spec 41 §2). Changes make a new tree that shares
/// everything else with the old one, so a snapshot of a world with many files costs nothing.
/// </summary>
public sealed class FileTree
{
    private static readonly ImmutableDictionary<string, FileId> NoChildren = ImmutableDictionary.Create<string, FileId>(WorldPath.Comparer);

    public static readonly FileTree Empty = new(
        ImmutableDictionary<FileId, FileEntry>.Empty,
        ImmutableDictionary<FileId, ImmutableDictionary<string, FileId>>.Empty,
        ImmutableDictionary.Create<string, (int Count, long Size)>(StringComparer.Ordinal), 0);

    /// <summary>What is in each folder, by name; the top is under the empty ID. Deleted entries aren't listed in their old folder.</summary>
    private readonly ImmutableDictionary<FileId, ImmutableDictionary<string, FileId>> _children;
    private readonly ImmutableDictionary<string, (int Count, long Size)> _contents;

    private FileTree(ImmutableDictionary<FileId, FileEntry> entries, ImmutableDictionary<FileId, ImmutableDictionary<string, FileId>> children,
        ImmutableDictionary<string, (int, long)> contents, long totalBytes)
    {
        Entries = entries;
        _children = children;
        _contents = contents;
        TotalBytes = totalBytes;
    }

    /// <summary>Every entry, the recycle bin included.</summary>
    public ImmutableDictionary<FileId, FileEntry> Entries { get; }

    public int Count => Entries.Count;
    public bool IsEmpty => Entries.IsEmpty;

    /// <summary>The size of all contents named by the tree, each counted once.</summary>
    public long TotalBytes { get; }

    /// <summary>The hashes of all contents named by the tree, the recycle bin included.</summary>
    public IEnumerable<ContentRef> Contents => _contents.Select(c => new ContentRef(c.Key, c.Value.Size));

    public bool Names(string hash) => _contents.ContainsKey(hash);

    /// <summary>The size of contents the tree names, or null.</summary>
    internal long? SizeOf(string hash) => _contents.TryGetValue(hash, out var known) ? known.Size : null;

    public FileEntry? Find(FileId id) => Entries.GetValueOrDefault(id);

    /// <summary>What is directly in a folder (null: at the top), in no order.</summary>
    public IEnumerable<FileEntry> Children(FileId? folder) =>
        _children.GetValueOrDefault(folder ?? default, NoChildren).Values.Select(id => Entries[id]);

    public FileEntry? Child(FileId? folder, string name) =>
        _children.GetValueOrDefault(folder ?? default, NoChildren).TryGetValue(name, out var id) ? Entries[id] : null;

    /// <summary>What was deleted: the entries as they were deleted, not what is inside them.</summary>
    public IEnumerable<FileEntry> RecycleBin => Entries.Values.Where(e => e.DeletedAt is not null);

    /// <summary>The entry and everything inside it, folders before what they hold.</summary>
    public IEnumerable<FileEntry> Subtree(FileId id)
    {
        if (!Entries.TryGetValue(id, out var top))
            yield break;
        var stack = new Stack<FileEntry>([top]);
        while (stack.TryPop(out var entry))
        {
            yield return entry;
            foreach (var child in _children.GetValueOrDefault(entry.Id, NoChildren).Values)
                stack.Push(Entries[child]);
        }
    }

    /// <summary>The path of an entry. For something in the recycle bin: where it was.</summary>
    public string PathOf(FileId id)
    {
        var names = new Stack<string>();
        for (var entry = Entries[id]; ; entry = Entries[entry.ParentId.Value])
        {
            names.Push(entry.Name);
            if (entry.ParentId is null)
                break;
        }
        return WorldPath.Root + string.Join('/', names);
    }

    /// <summary>Whether an entry, or a folder it is in, was deleted.</summary>
    public bool IsDeleted(FileId id)
    {
        for (var entry = Entries[id]; ; entry = Entries[entry.ParentId.Value])
        {
            if (entry.DeletedAt is not null)
                return true;
            if (entry.ParentId is null)
                return false;
        }
    }

    /// <summary>How many folders an entry is in.</summary>
    public int DepthOf(FileId? id)
    {
        var depth = 0;
        for (var cursor = id is { } start ? Entries[start].ParentId : null; cursor is { } up; cursor = Entries[up].ParentId)
            depth++;
        return depth;
    }

    /// <summary>The entry at a path, or null. The root has no entry of its own, so it gives null too.</summary>
    /// <exception cref="WorldFileException">The path isn't valid.</exception>
    public FileEntry? At(string path)
    {
        FileEntry? entry = null;
        foreach (var name in WorldPath.Split(path))
        {
            if (entry is { IsFolder: false })
                return null;
            entry = Child(entry?.Id, name);
            if (entry is null)
                return null;
        }
        return entry;
    }

    /// <summary>
    /// The tree with entries put in (new, or in place of the ones with their IDs) and others removed.
    /// The caller has checked that the result is sound (<see cref="Validate"/>).
    /// </summary>
    internal FileTree With(IReadOnlyCollection<FileEntry> put, IReadOnlyCollection<FileId> remove)
    {
        var entries = Entries.ToBuilder();
        var children = _children.ToBuilder();
        var contents = _contents.ToBuilder();
        var total = TotalBytes;

        void Unlist(FileEntry old)
        {
            var folder = old.ParentId ?? default;
            if (children.TryGetValue(folder, out var names) && names.TryGetValue(old.Name, out var listed) && listed == old.Id)
            {
                names = names.Remove(old.Name);
                if (names.IsEmpty) children.Remove(folder); else children[folder] = names;
            }
            if (old.Content is { } content)
            {
                var (count, size) = contents[content.Hash];
                if (count > 1)
                    contents[content.Hash] = (count - 1, size);
                else
                {
                    contents.Remove(content.Hash);
                    total -= size;
                }
            }
        }

        foreach (var id in remove)
        {
            if (entries.TryGetValue(id, out var old))
                Unlist(old);
            entries.Remove(id);
        }
        // Take all the old names out first, so entries may swap names.
        foreach (var entry in put)
            if (entries.TryGetValue(entry.Id, out var old))
                Unlist(old);
        foreach (var entry in put)
        {
            entries[entry.Id] = entry;
            if (entry.DeletedAt is null)
                children[entry.ParentId ?? default] = children.GetValueOrDefault(entry.ParentId ?? default, NoChildren).SetItem(entry.Name, entry.Id);
            if (entry.Content is { } content)
            {
                if (contents.TryGetValue(content.Hash, out var known))
                    contents[content.Hash] = (known.Count + 1, known.Size);
                else
                {
                    contents[content.Hash] = (1, content.Size);
                    total += content.Size;
                }
            }
        }
        return new FileTree(entries.ToImmutable(), children.ToImmutable(), contents.ToImmutable(), total);
    }

    /// <summary>The same files without the recycle bin, e.g. to export them.</summary>
    public FileTree WithoutDeleted() =>
        RecycleBin.Any() ? Empty.With([.. Children(null).SelectMany(e => Subtree(e.Id))], []) : this;

    /// <summary>A tree of these entries, or null with what is wrong with them. For trees that didn't come from commands.</summary>
    public static FileTree? TryCreate(IReadOnlyCollection<FileEntry> entries, out IReadOnlyList<string> errors)
    {
        errors = Validate(entries);
        return errors.Count == 0 ? Empty.With(entries, []) : null;
    }

    /// <summary>Everything the rest relies on: names, folders that exist, no loops, no name twice, depth, hashes.</summary>
    internal static IReadOnlyList<string> Validate(IReadOnlyCollection<FileEntry> entries)
    {
        const int maxErrors = 20;
        var errors = new List<string>();
        var byId = new Dictionary<FileId, FileEntry>();
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.Id.IsEmpty || !byId.TryAdd(entry.Id, entry))
                errors.Add($"File ID {entry.Id} is empty or appears more than once.");
            if (WorldPath.ValidateName(entry.Name) is { } problem)
                errors.Add($"File {entry.Id}: {problem}");
            if (entry.Content is { } content)
            {
                if (!ContentRef.IsHash(content.Hash) || content.Size < 0)
                    errors.Add($"File '{entry.Name}' has an invalid content hash or size.");
                else if (!sizes.TryAdd(content.Hash, content.Size) && sizes[content.Hash] != content.Size)
                    errors.Add($"File '{entry.Name}' gives another size for contents that another file also has.");
            }
            if (errors.Count >= maxErrors)
                return errors;
        }

        var names = new Dictionary<FileId, HashSet<string>>();
        foreach (var entry in entries)
        {
            if (errors.Count >= maxErrors)
                return errors;
            var depth = entry.IsFolder ? 1 : 0;
            var steps = 0;
            for (var inside = entry; inside.ParentId is { } up;)
            {
                if (!byId.TryGetValue(up, out var folder) || !folder.IsFolder)
                {
                    errors.Add($"'{entry.Name}' is in a folder that doesn't exist.");
                    break;
                }
                // Something in the recycle bin only remembers its folder, which may have moved deeper since.
                depth = inside.DeletedAt is null ? depth + 1 : 1;
                if (depth > WorldPath.MaxDepth || ++steps > byId.Count)
                {
                    errors.Add($"'{entry.Name}' is more than {WorldPath.MaxDepth} folders deep, or in a loop of folders.");
                    break;
                }
                inside = folder;
            }
            if (entry.DeletedAt is null)
            {
                if (!names.TryGetValue(entry.ParentId ?? default, out var taken))
                    names[entry.ParentId ?? default] = taken = new HashSet<string>(WorldPath.Comparer);
                if (!taken.Add(entry.Name))
                    errors.Add($"The name '{entry.Name}' is used twice in one folder.");
            }
        }
        return errors;
    }

    /// <summary>The entries that differ between two trees: what each was and is, null where it didn't exist.</summary>
    public static IReadOnlyList<(FileEntry? Before, FileEntry? After)> Compare(FileTree before, FileTree after)
    {
        if (ReferenceEquals(before.Entries, after.Entries))
            return [];
        var changes = new List<(FileEntry?, FileEntry?)>();
        foreach (var (id, entry) in after.Entries)
            if (!before.Entries.TryGetValue(id, out var old))
                changes.Add((null, entry));
            else if (!ReferenceEquals(old, entry) && old != entry)
                changes.Add((old, entry));
        foreach (var (id, entry) in before.Entries)
            if (!after.Entries.ContainsKey(id))
                changes.Add((entry, null));
        return changes;
    }
}
