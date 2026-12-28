using System.Collections.Immutable;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;

namespace ObjectWorld.Persistence;

/// <param name="Entries">What to put in the tree, all at once; the contents are already stored.</param>
/// <param name="Skipped">What was left out, with the reason.</param>
public sealed record FileImportPlan(IReadOnlyList<FileEntry> Entries, IReadOnlyList<string> Skipped)
{
    public int Files => Entries.Count(e => !e.IsFolder);
}

/// <summary>Reads files and folders of the computer into a world (Spec 41 §8). The originals are only read.</summary>
public static class WorldFileImport
{
    /// <summary>
    /// Copies the contents to the world's store and plans the entries. Nothing is in the world until the plan is applied, so a cancelled
    /// import adds nothing; its contents are cleaned up later. Links and junctions are never followed.
    /// </summary>
    /// <param name="typeOf">The type ID a file name means.</param>
    /// <param name="progress">Told the number of files read so far.</param>
    public static FileImportPlan Read(IReadOnlyList<string> paths, FileId? folder, FileTree tree, IContentStore contents, WorldFileLimits limits,
        Func<string, string?> typeOf, DateTimeOffset now, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var entries = new List<FileEntry>();
        var skipped = new List<string>();
        var files = 0;
        var room = Math.Max(0, limits.MaxEntries - tree.Count);
        var top = new HashSet<string>(tree.Children(folder).Select(e => e.Name), WorldPath.Comparer);
        foreach (var path in paths)
            Take(new FileInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))), folder, top, tree.DepthOf(folder) + 1);
        return new FileImportPlan(entries, skipped);

        void Take(FileInfo found, FileId? parent, HashSet<string> taken, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var attributes = File.GetAttributes(found.FullName);
                if (attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    skipped.Add($"{found.FullName}: a link or a junction isn't followed.");
                    return;
                }
                if (entries.Count >= room)
                    throw new WorldFileException($"A world can have at most {limits.MaxEntries:N0} files and folders (Settings, World files). Nothing was imported.");
                if (depth > WorldPath.MaxDepth)
                {
                    skipped.Add($"{found.FullName}: folders can be at most {WorldPath.MaxDepth} deep.");
                    return;
                }
                var name = WorldPath.FreeName(WorldPath.MakeName(found.Name, "file"), taken.Contains);
                var id = FileId.New();
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    var inside = Directory.EnumerateFileSystemEntries(found.FullName).Order(StringComparer.OrdinalIgnoreCase).ToList();
                    taken.Add(name);
                    entries.Add(new FileEntry(id, parent, name, null) { Created = now, Modified = now });
                    var names = new HashSet<string>(WorldPath.Comparer);
                    foreach (var child in inside)
                        Take(new FileInfo(child), id, names, depth + 1);
                    return;
                }
                if (found.Length > limits.MaxFileBytes)
                {
                    skipped.Add($"{found.FullName}: it is {WorldFileLimits.Describe(found.Length)}; a file can be at most {WorldFileLimits.Describe(limits.MaxFileBytes)}.");
                    return;
                }
                ContentRef content;
                using (var stream = new FileStream(found.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    content = contents.Add(stream, limits.MaxFileBytes, cancellationToken);
                taken.Add(name);
                entries.Add(new FileEntry(id, parent, name, content) { TypeId = typeOf(name), Created = now, Modified = found.LastWriteTimeUtc });
                progress?.Report(++files);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped.Add($"{found.FullName}: {ex.Message}");
            }
        }
    }

    /// <summary>The same for files of a mounted folder (Spec 42 §3). Everything is read through the mount, so nothing outside it can come along.</summary>
    public static async Task<FileImportPlan> ReadMountAsync(IMountSource source, IReadOnlyList<MountEntry> from, FileId? folder, FileTree tree, IContentStore contents,
        WorldFileLimits limits, Func<string, string?> typeOf, DateTimeOffset now, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var entries = new List<FileEntry>();
        var skipped = new List<string>();
        var files = 0;
        var room = Math.Max(0, limits.MaxEntries - tree.Count);
        var top = new HashSet<string>(tree.Children(folder).Select(e => e.Name), WorldPath.Comparer);
        foreach (var entry in from)
            await TakeAsync(entry, folder, top, tree.DepthOf(folder) + 1).ConfigureAwait(false);
        return new FileImportPlan(entries, skipped);

        async Task TakeAsync(MountEntry found, FileId? parent, HashSet<string> taken, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entries.Count >= room)
                throw new WorldFileException($"A world can have at most {limits.MaxEntries:N0} files and folders (Settings, World files). Nothing was imported.");
            if (depth > WorldPath.MaxDepth)
            {
                skipped.Add($"{found.Path}: folders can be at most {WorldPath.MaxDepth} deep.");
                return;
            }
            var name = WorldPath.FreeName(WorldPath.MakeName(found.Name, "file"), taken.Contains);
            var id = FileId.New();
            try
            {
                if (found.IsFolder)
                {
                    var inside = new List<MountEntry>();
                    await foreach (var page in source.ListAsync(found.Path, cancellationToken).ConfigureAwait(false))
                        inside.AddRange(page);
                    taken.Add(name);
                    entries.Add(new FileEntry(id, parent, name, null) { Created = now, Modified = now });
                    var names = new HashSet<string>(WorldPath.Comparer);
                    foreach (var child in inside.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                        await TakeAsync(child, id, names, depth + 1).ConfigureAwait(false);
                    return;
                }
                if (found.Size > limits.MaxFileBytes)
                {
                    skipped.Add($"{found.Path}: it is {WorldFileLimits.Describe(found.Size)}; a file can be at most {WorldFileLimits.Describe(limits.MaxFileBytes)}.");
                    return;
                }
                if (!source.TryOpenRead(found.Path, out var stream))
                {
                    skipped.Add($"{found.Path}: it can't be read.");
                    return;
                }
                ContentRef content;
                using (stream)
                    content = contents.Add(stream, limits.MaxFileBytes, cancellationToken);
                taken.Add(name);
                entries.Add(new FileEntry(id, parent, name, content) { TypeId = typeOf(name), Created = now, Modified = found.Modified });
                progress?.Report(++files);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped.Add($"{found.Path}: {ex.Message}");
            }
        }
    }
}
