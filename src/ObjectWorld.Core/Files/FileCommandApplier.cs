namespace ObjectWorld.Core.Files;

/// <summary>Validates one file command and works out the new tree. Pure, like the rest of the command handling.</summary>
internal static class FileCommandApplier
{
    /// <returns>An error, or null with the new tree (the same one when nothing changed), what changed and the entry it was about.</returns>
    public static string? Apply(FileTree tree, FileCommand command, WorldFileLimits limits, out FileTree result, out IReadOnlyList<FileChange> changes, out FileId? subject)
    {
        var list = new List<FileChange>();
        result = tree;
        changes = list;
        subject = null;
        var put = new List<FileEntry>();
        var remove = new List<FileId>();

        FileEntry? entry = null;
        string? Live(FileId id) =>
            !tree.Entries.TryGetValue(id, out entry) ? "The file or folder no longer exists."
            : tree.IsDeleted(id) ? $"'{tree.PathOf(id)}' is in the recycle bin."
            : null;
        string? Folder(FileId? id) =>
            id is not { } folder ? null
            : !tree.Entries.TryGetValue(folder, out var found) || tree.IsDeleted(folder) ? "The folder no longer exists."
            : !found.IsFolder ? $"'{tree.PathOf(folder)}' is a file, not a folder."
            : null;
        string At(FileId? folder, string name) => WorldPath.Combine(folder is { } f ? tree.PathOf(f) : WorldPath.Root, name);
        // A valid free name in a folder; "itself" may keep or recase its own.
        string? Place(FileId? folder, string name, FileId? itself = null) =>
            Folder(folder) is { } missing ? missing
            : WorldPath.ValidateName(name) is { } invalid ? invalid
            : tree.Child(folder, name) is { } other && other.Id != itself ? $"There is already a {(other.IsFolder ? "folder" : "file")} '{At(folder, name)}'."
            : null;
        int Depth(FileId? folder) => folder is null ? 0 : tree.DepthOf(folder) + 1;
        int Height(FileId id) => tree.Subtree(id).Where(e => e.IsFolder).Select(e => tree.DepthOf(e.Id) + 1).DefaultIfEmpty(tree.DepthOf(id)).Max() - tree.DepthOf(id);
        string? Deep(FileId? folder, int height) =>
            Depth(folder) + height > WorldPath.MaxDepth ? $"Folders can be at most {WorldPath.MaxDepth} deep." : null;
        string? Content(ContentRef content) =>
            !ContentRef.IsHash(content.Hash) || content.Size < 0 || tree.SizeOf(content.Hash) is { } known && known != content.Size
                ? "The contents have no valid hash and size." : null;

        switch (command)
        {
            case CreateFolderCommand c:
            {
                if ((Place(c.ParentId, c.Name) ?? Deep(c.ParentId, 1) ?? NewId(c.Id)) is { } error)
                    return error;
                entry = new FileEntry(c.Id ?? FileId.New(), c.ParentId, c.Name, null) { Created = c.At, Modified = c.At };
                put.Add(entry);
                list.Add(new FileChange(entry.Id, FileChangeKind.Created, At(c.ParentId, c.Name), true));
                break;
            }
            case CreateFileCommand c:
            {
                if ((Place(c.ParentId, c.Name) ?? Content(c.Content) ?? NewId(c.Id)) is { } error)
                    return error;
                entry = new FileEntry(c.Id ?? FileId.New(), c.ParentId, c.Name, c.Content) { TypeId = c.TypeId, Created = c.At, Modified = c.At };
                put.Add(entry);
                list.Add(new FileChange(entry.Id, FileChangeKind.Created, At(c.ParentId, c.Name), false));
                break;
            }
            case WriteFileCommand c:
            {
                if ((Live(c.Id) ?? Content(c.Content)) is { } error)
                    return error;
                if (entry!.IsFolder)
                    return $"'{tree.PathOf(c.Id)}' is a folder.";
                if (entry.Content == c.Content)
                    break;
                put.Add(entry with { Content = c.Content, Modified = c.At });
                list.Add(new FileChange(c.Id, FileChangeKind.Written, tree.PathOf(c.Id), false));
                break;
            }
            case RenameFileCommand c:
            {
                if ((Live(c.Id) ?? Place(entry!.ParentId, c.Name, c.Id)) is { } error)
                    return error;
                var renamed = entry! with { Name = c.Name, TypeId = entry.IsFolder ? null : c.TypeId };
                if (renamed == entry)
                    break;
                put.Add(renamed);
                list.Add(new FileChange(c.Id, renamed.Name == entry.Name ? FileChangeKind.DetailsChanged : FileChangeKind.Renamed,
                    At(entry.ParentId, c.Name), entry.IsFolder, renamed.Name == entry.Name ? null : tree.PathOf(c.Id)));
                break;
            }
            case MoveFileCommand c:
            {
                if (Live(c.Id) is { } gone)
                    return gone;
                var name = c.Name ?? entry!.Name;
                for (var up = c.ParentId; up is { } u && tree.Entries.TryGetValue(u, out var folder); up = folder.ParentId)
                    if (u == c.Id)
                        return $"'{tree.PathOf(c.Id)}' can't be moved into itself.";
                if ((Place(c.ParentId, name, c.Id) ?? Deep(c.ParentId, Height(c.Id))) is { } error)
                    return error;
                if (entry!.ParentId == c.ParentId && entry.Name == name)
                    break;
                put.Add(entry with { ParentId = c.ParentId, Name = name });
                list.Add(new FileChange(c.Id, FileChangeKind.Moved, At(c.ParentId, name), entry.IsFolder, tree.PathOf(c.Id)));
                break;
            }
            case CopyFileCommand c:
            {
                if (Live(c.Id) is { } gone)
                    return gone;
                for (var up = c.ParentId; up is { } u && tree.Entries.TryGetValue(u, out var folder); up = folder.ParentId)
                    if (u == c.Id)
                        return $"'{tree.PathOf(c.Id)}' can't be copied into itself.";
                if ((Place(c.ParentId, c.Name) ?? Deep(c.ParentId, Height(c.Id)) ?? NewId(c.NewId)) is { } error)
                    return error;
                var ids = new Dictionary<FileId, FileId>();
                foreach (var source in tree.Subtree(c.Id))
                {
                    var top = source.Id == c.Id;
                    ids[source.Id] = top ? c.NewId ?? FileId.New() : FileId.New();
                    put.Add(source with
                    {
                        Id = ids[source.Id],
                        ParentId = top ? c.ParentId : ids[source.ParentId!.Value],
                        Name = top ? c.Name : source.Name,
                        Created = c.At,
                    });
                }
                entry = put[0];
                list.Add(new FileChange(entry.Id, FileChangeKind.Created, At(c.ParentId, c.Name), entry.IsFolder));
                break;
            }
            case DeleteFileCommand c:
            {
                if (Live(c.Id) is { } error)
                    return error;
                put.Add(entry! with { DeletedAt = c.At });
                list.Add(new FileChange(c.Id, FileChangeKind.Deleted, tree.PathOf(c.Id), entry!.IsFolder));
                break;
            }
            case RestoreFileCommand c:
            {
                if (!tree.Entries.TryGetValue(c.Id, out entry))
                    return "The file or folder no longer exists.";
                if (entry.DeletedAt is null)
                    return $"'{tree.PathOf(c.Id)}' is not in the recycle bin.";
                var folder = Folder(entry.ParentId) is null ? entry.ParentId : null;
                var name = c.Name ?? entry.Name;
                // Its folder may have moved deeper since.
                if ((Place(folder, name) ?? Deep(folder, Height(c.Id))) is { } error)
                    return error;
                put.Add(entry with { DeletedAt = null, ParentId = folder, Name = name });
                list.Add(new FileChange(c.Id, FileChangeKind.Restored, At(folder, name), entry.IsFolder));
                break;
            }
            case PurgeFilesCommand c:
            {
                var doomed = new HashSet<FileId>();
                foreach (var id in c.Ids)
                {
                    if (!tree.Entries.TryGetValue(id, out entry))
                        return "The file or folder no longer exists.";
                    if (doomed.Contains(id))
                        continue;
                    list.Add(new FileChange(id, FileChangeKind.Purged, tree.PathOf(id), entry.IsFolder));
                    doomed.UnionWith(tree.Subtree(id).Select(e => e.Id));
                }
                remove.AddRange(doomed);
                // Something deleted earlier from a folder that goes now stays in the bin, to be restored to the top.
                put.AddRange(tree.RecycleBin.Where(e => !doomed.Contains(e.Id) && e.ParentId is { } p && doomed.Contains(p)).Select(e => e with { ParentId = null }));
                entry = null;
                break;
            }
            case SetFileReadOnlyCommand c:
            {
                if (Live(c.Id) is { } error)
                    return error;
                if (entry!.ReadOnly == c.ReadOnly)
                    break;
                put.Add(entry with { ReadOnly = c.ReadOnly });
                list.Add(new FileChange(c.Id, FileChangeKind.DetailsChanged, tree.PathOf(c.Id), entry.IsFolder));
                break;
            }
            case SetFileEntriesCommand c:
            {
                var all = tree.Entries.ToBuilder();
                all.RemoveRange(c.Remove);
                foreach (var e in c.Put)
                    all[e.Id] = e;
                if (FileTree.Validate([.. all.Values]) is { Count: > 0 } errors)
                    return errors[0];
                put.AddRange(c.Put);
                remove.AddRange(c.Remove.Where(id => tree.Entries.ContainsKey(id)));
                break;
            }
            default:
                return $"Unsupported command '{command.GetType().Name}'.";
        }

        if (put.Count == 0 && remove.Count == 0)
        {
            subject = entry?.Id;
            return null;
        }
        var next = tree.With(put, remove);
        if (command is SetFileEntriesCommand)
            list.AddRange(Describe(tree, next));
        if (Limits(tree, next, put, limits) is { } over)
            return over;
        result = next;
        subject = entry?.Id;
        return null;

        string? NewId(FileId? id) => id is { } given && (given.IsEmpty || tree.Entries.ContainsKey(given)) ? $"A file with ID {given} already exists." : null;
    }

    /// <summary>Only growth is refused, so a world that is over a limit can still be tidied up.</summary>
    private static string? Limits(FileTree before, FileTree after, List<FileEntry> put, WorldFileLimits limits)
    {
        if (after.Count > limits.MaxEntries && after.Count > before.Count)
            return $"A world can have at most {limits.MaxEntries:N0} files and folders (Settings, World files), the recycle bin included.";
        foreach (var entry in put)
            if (entry.Size > limits.MaxFileBytes && !before.Names(entry.Content!.Value.Hash))
                return $"'{entry.Name}' is {WorldFileLimits.Describe(entry.Size)}; a file can be at most {WorldFileLimits.Describe(limits.MaxFileBytes)} (Settings, World files).";
        return after.TotalBytes > limits.MaxWorldBytes && after.TotalBytes > before.TotalBytes
            ? $"The world's files would be {WorldFileLimits.Describe(after.TotalBytes)} together; at most {WorldFileLimits.Describe(limits.MaxWorldBytes)} is allowed (Settings, World files). Emptying the recycle bin may help."
            : null;
    }

    /// <summary>What happened between two trees, naming a folder rather than everything in it.</summary>
    internal static IEnumerable<FileChange> Describe(FileTree before, FileTree after)
    {
        foreach (var (was, now) in FileTree.Compare(before, after))
        {
            if (now is null)
            {
                // Inside a folder that went too: the folder says it.
                if (was!.ParentId is { } p && !after.Entries.ContainsKey(p) && was.DeletedAt is null)
                    continue;
                yield return new FileChange(was.Id, FileChangeKind.Purged, before.PathOf(was.Id), was.IsFolder);
            }
            else if (was is null)
            {
                if (now.ParentId is { } p && !before.Entries.ContainsKey(p) && now.DeletedAt is null)
                    continue;
                yield return new FileChange(now.Id, now.DeletedAt is null ? FileChangeKind.Created : FileChangeKind.Deleted, after.PathOf(now.Id), now.IsFolder);
            }
            else
            {
                var kind = (was.DeletedAt is null) != (now.DeletedAt is null) ? (now.DeletedAt is null ? FileChangeKind.Restored : FileChangeKind.Deleted)
                    : was.ParentId != now.ParentId ? FileChangeKind.Moved
                    : was.Name != now.Name ? FileChangeKind.Renamed
                    : was.Content != now.Content ? FileChangeKind.Written
                    : FileChangeKind.DetailsChanged;
                yield return new FileChange(now.Id, kind, after.PathOf(now.Id), now.IsFolder,
                    kind is FileChangeKind.Moved or FileChangeKind.Renamed ? before.PathOf(was.Id) : null);
                if (kind is FileChangeKind.Moved or FileChangeKind.Renamed && was.Content != now.Content)
                    yield return new FileChange(now.Id, FileChangeKind.Written, after.PathOf(now.Id), now.IsFolder);
            }
        }
    }
}
