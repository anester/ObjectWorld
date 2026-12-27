using System.IO.Compression;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Persistence;

/// <summary>
/// A document together with the contents its files name (Spec 41 §4): a zip with the document and <c>files/&lt;hash&gt;</c>.
/// Reading trusts nothing: only those names, sizes declared and then enforced, a total cap, and every hash.
/// </summary>
internal static class ZipPackage
{
    private const string FilesPrefix = "files/";

    /// <summary>Media that is compressed already; packing it again would only take time.</summary>
    private static readonly HashSet<string> Compressed = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "webp", "mp3", "m4a", "aac", "ogg", "opus", "flac", "wma", "mp4", "mkv", "webm", "avi", "mov",
        "zip", "7z", "gz", "rar", "docx", "xlsx", "pptx", "pdf",
    };

    public static bool IsZip(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> start = stackalloc byte[4];
        return file.ReadAtLeast(start, 4, throwOnEndOfStream: false) == 4 && start.SequenceEqual("PK\u0003\u0004"u8);
    }

    public static void Write(string path, string documentName, byte[] document, IReadOnlyList<FileTree> trees, IContentStore contents,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    using (var entry = zip.CreateEntry(documentName).Open())
                        entry.Write(document);
                    var files = trees.SelectMany(t => t.Entries.Values).Where(e => !e.IsFolder).DistinctBy(e => e.Content!.Value.Hash)
                        .OrderBy(e => e.Content!.Value.Hash, StringComparer.Ordinal).ToList();
                    var total = Math.Max(1, files.Sum(f => f.Size));
                    long done = 0;
                    foreach (var item in files)
                    {
                        var content = item.Content!.Value;
                        using var from = contents.Open(content);
                        using var to = zip.CreateEntry(FilesPrefix + content.Hash,
                            Compressed.Contains(WorldPath.ExtensionOf(item.Name)) ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
                        WorldFileExport.CopyTo(from, to, cancellationToken);
                        done += content.Size;
                        progress?.Report((double)done / total);
                    }
                }
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Opens a package and checks its list of entries; nothing has been unpacked yet but the document.</summary>
    /// <exception cref="WorldLoadException">It isn't such a package.</exception>
    public static Reader Open(string path, string documentName, WorldFileLimits limits)
    {
        ZipArchive? zip = null;
        try
        {
            zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count > (long)limits.MaxEntries + 1)
                throw new WorldLoadException($"The file holds more than {limits.MaxEntries:N0} files. The limit is in Settings, World files.");
            ZipArchiveEntry? document = null;
            var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName == documentName && document is null)
                {
                    document = entry;
                    continue;
                }
                if (!entry.FullName.StartsWith(FilesPrefix, StringComparison.Ordinal) || !ContentRef.IsHash(entry.FullName[FilesPrefix.Length..])
                    || !files.TryAdd(entry.FullName[FilesPrefix.Length..], entry))
                    throw new WorldLoadException($"The file holds something unexpected ('{(entry.FullName.Length > 80 ? entry.FullName[..80] + "…" : entry.FullName)}'), so nothing was imported.");
                CheckSize(entry.Length, limits);
                total += entry.Length;
                if (total > limits.MaxWorldBytes)
                    throw TooLarge(limits);
            }
            if (document is null)
                throw new WorldLoadException($"The file holds no {documentName}.");
            if (document.Length > WorldFormat.MaxFileBytes)
                throw new WorldLoadException($"Its {documentName} is larger than {WorldFormat.MaxFileBytes / (1024 * 1024)} MB.");
            using var stream = document.Open();
            var bytes = new byte[document.Length];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() >= 0)
                throw new WorldLoadException($"Its {documentName} is larger than it says.");
            return new Reader(zip, bytes, files);
        }
        catch (Exception ex)
        {
            zip?.Dispose();
            if (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
                throw new WorldLoadException($"The file could not be read: {ex.Message}", inner: ex);
            throw;
        }
    }

    public static void CheckSize(long bytes, WorldFileLimits limits)
    {
        if (bytes > limits.MaxFileBytes)
            throw new WorldLoadException($"One of its files is {WorldFileLimits.Describe(bytes)}; at most {WorldFileLimits.Describe(limits.MaxFileBytes)} is allowed. Raise \"One file\" in Settings, World files to import it.");
    }

    public static WorldLoadException TooLarge(WorldFileLimits limits) =>
        new($"Its files are more than {WorldFileLimits.Describe(limits.MaxWorldBytes)} together. Raise \"One world\" in Settings, World files to import it.");

    public sealed class Reader(ZipArchive zip, byte[] document, IReadOnlyDictionary<string, ZipArchiveEntry> files) : IDisposable
    {
        public byte[] Document { get; } = document;

        /// <summary>Stores exactly the contents the document names, checking each. The caller removes what was stored when this fails.</summary>
        /// <exception cref="WorldLoadException">One is missing, extra, or not what it should be.</exception>
        public void Extract(IEnumerable<ContentRef> named, IContentStore to, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            var wanted = named.DistinctBy(c => c.Hash).ToList();
            foreach (var content in wanted)
                if (!files.TryGetValue(content.Hash, out var entry) || entry.Length != content.Size)
                    throw new WorldLoadException("The contents of one of its files are missing or have another size, so nothing was imported.");
            if (wanted.Count != files.Count)
                throw new WorldLoadException("The file holds contents that none of its files use, so nothing was imported.");
            var total = Math.Max(1, wanted.Sum(c => c.Size));
            long done = 0;
            foreach (var content in wanted)
            {
                try
                {
                    using var stream = files[content.Hash].Open();
                    if (to.Add(stream, content.Size, cancellationToken) != content)
                        throw new WorldLoadException("The contents of one of its files are damaged (the hash is wrong), so nothing was imported.");
                }
                catch (InvalidDataException ex)
                {
                    throw new WorldLoadException($"The file is damaged: {ex.Message}", inner: ex);
                }
                done += content.Size;
                progress?.Report((double)done / total);
            }
        }

        public void Dispose() => zip.Dispose();
    }
}
