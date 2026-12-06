using System.IO.Enumeration;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Files;

/// <summary>One file or folder in a listing. <see cref="Folder"/> is relative to the listed root ("" for the root itself).</summary>
public sealed record FileEntry(string Name, string Path, string Folder, string Extension, long Size, DateTime ModifiedUtc, bool IsFolder);

/// <summary>A listing that may have stopped at its item limit.</summary>
public sealed record FolderListingResult(IReadOnlyList<FileEntry> Entries, bool Truncated);

/// <summary>
/// Lists a folder (spec 7 §6): several patterns separated by ';', optional recursion, hidden and
/// system entries skipped, and reparse points (junctions, symbolic links) neither listed nor
/// followed, so a recursive listing can't loop. Results are sorted by folder, then name.
/// </summary>
public static class FolderListing
{
    public const int DefaultMaxItems = 5_000;
    public const int MaxItemsLimit = 100_000;

    public static IReadOnlyList<DataColumn> Columns { get; } =
    [
        new("name", ValueKind.String), new("path", ValueKind.String), new("folder", ValueKind.String),
        new("extension", ValueKind.String), new("size", ValueKind.Int), new("modified", ValueKind.DateTime),
        new("isFolder", ValueKind.Bool),
    ];

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    public static IReadOnlyList<string> Patterns(string? pattern)
    {
        var parts = (pattern ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? ["*"] : parts;
    }

    private static bool Matches(string name, IReadOnlyList<string> patterns) =>
        patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, name, ignoreCase: true));

    public static FolderListingResult List(string root, string? pattern, bool recursive, bool includeFolders, int maxItems, CancellationToken cancellationToken = default)
    {
        var patterns = Patterns(pattern);
        var entries = new List<FileEntry>();
        var pending = new Queue<DirectoryInfo>([new DirectoryInfo(root)]);
        while (pending.TryDequeue(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = System.IO.Path.GetRelativePath(root, directory.FullName);
            relative = relative == "." ? "" : relative;
            var children = directory.EnumerateFileSystemInfos("*", Options)
                .OrderBy(i => i is FileInfo ? 1 : 0)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var item in children)
            {
                if (item is DirectoryInfo sub)
                {
                    if (recursive)
                        pending.Enqueue(sub);
                    if (!includeFolders)
                        continue;
                    entries.Add(new FileEntry(sub.Name, sub.FullName, relative, "", 0, sub.LastWriteTimeUtc, true));
                }
                else if (item is FileInfo file && Matches(file.Name, patterns))
                {
                    entries.Add(new FileEntry(file.Name, file.FullName, relative, file.Extension, file.Length, file.LastWriteTimeUtc, false));
                }
                if (entries.Count >= maxItems)
                    return new FolderListingResult(entries, Truncated: true);
            }
        }
        return new FolderListingResult(entries, Truncated: false);
    }

    public static DataResult ToTable(FolderListingResult listing, DateTimeOffset at)
    {
        var builder = new DataResultBuilder(Columns, Math.Max(1, listing.Entries.Count));
        foreach (var e in listing.Entries)
        {
            builder.AddRow(WorldValue.Of(e.Name), WorldValue.Of(e.Path), WorldValue.Of(e.Folder), WorldValue.Of(e.Extension),
                WorldValue.Of(e.Size), WorldValue.Of(new DateTimeOffset(e.ModifiedUtc, TimeSpan.Zero)), WorldValue.Of(e.IsFolder));
        }
        return builder.Build(at, listing.Truncated);
    }
}
