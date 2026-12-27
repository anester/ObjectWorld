using System.Security.Cryptography;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Persistence;

/// <summary>
/// One world's file contents on disk (Spec 41 §1): <c>&lt;folder&gt;/&lt;first two characters&gt;/&lt;hash&gt;</c>.
/// Contents are streamed to a temporary file beside their place, flushed, then moved in, so a file with a
/// hash for a name is always whole. No name or path from a world is ever used here, only checked hashes.
/// </summary>
public sealed class DiskContentStore : IContentStore
{
    private const string TemporaryExtension = ".tmp";
    private readonly TimeProvider _time;

    /// <summary>Held while contents are found to be there already, and while clean-up decides to delete some.</summary>
    private readonly Lock _deleting = new();

    /// <param name="folder">Created when the first content is added.</param>
    public DiskContentStore(string folder, TimeProvider? time = null)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new ArgumentException("The content folder is empty.", nameof(folder));
        Folder = Path.GetFullPath(folder);
        _time = time ?? TimeProvider.System;
    }

    public string Folder { get; }

    /// <summary>For tests: called with each step of <see cref="Add"/> before it happens; throwing stops it there, as a crash or a full disk would.</summary>
    internal Action<string>? BeforeStep { get; set; }

    internal string PathOf(string hash) =>
        ContentRef.IsHash(hash) ? Path.Combine(Folder, hash[..2], hash) : throw new ContentStoreException("That is not the hash of stored contents.");

    public ContentRef Add(Stream source, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default)
    {
        string? temp = null;
        try
        {
            // The hash, and so the folder, is only known at the end; the store's own folder is on the same volume.
            Directory.CreateDirectory(Folder);
            temp = Path.Combine(Folder, $"{Guid.NewGuid():N}{TemporaryExtension}");
            BeforeStep?.Invoke("write");
            var content = Write(source, temp, maxBytes, cancellationToken);
            var target = PathOf(content.Hash);
            BeforeStep?.Invoke("move");
            // The same contents may be there already. They are kept, unless they turn out to be damaged: then
            // the good copy just written replaces them.
            if (Refresh(target) && this.Verify(content, cancellationToken) is null)
                return content;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            try
            {
                File.Move(temp, target, overwrite: true);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && this.Verify(content, cancellationToken) is null)
            {
                // Another thread stored the same contents just now, and someone is already reading them.
            }
            return content;
        }
        catch (Exception ex) when (ex is IOException and not ContentStoreException or UnauthorizedAccessException)
        {
            throw new ContentStoreException($"The contents couldn't be stored: {ex.Message}", ex);
        }
        finally
        {
            if (temp is not null)
                TryDelete(temp);
        }
    }

    private ContentRef Write(Stream source, string temp, long maxBytes, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long size = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            size += read;
            if (size > maxBytes)
                throw new ContentStoreException($"The contents are larger than {maxBytes:N0} bytes.");
            hash.AppendData(buffer, 0, read);
            file.Write(buffer, 0, read);
        }
        BeforeStep?.Invoke("flush");
        file.Flush(flushToDisk: true);
        return new ContentRef(Convert.ToHexStringLower(hash.GetHashAndReset()), size);
    }

    /// <summary>
    /// Marks contents that are added again as recent, so clean-up leaves them alone until the world that names them is saved.
    /// False when they aren't there or that isn't possible; the caller then writes them again.
    /// </summary>
    private bool Refresh(string path)
    {
        try
        {
            lock (_deleting)
            {
                if (!File.Exists(path))
                    return false;
                File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Stream Open(ContentRef content)
    {
        var path = PathOf(content.Hash);
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, FileOptions.None);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ContentStoreException("The stored contents are missing.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ContentStoreException($"The stored contents couldn't be opened: {ex.Message}", ex);
        }
        if (stream.Length == content.Size)
            return stream;
        stream.Dispose();
        throw ContentStoreExtensions.Damaged(content);
    }

    public bool Exists(string hash) => ContentRef.IsHash(hash) && File.Exists(PathOf(hash));

    public bool Delete(string hash)
    {
        if (!Exists(hash))
            return false;
        TryDelete(PathOf(hash));
        return !Exists(hash);
    }

    /// <summary>Deletes a content unless it was added, or added again, since <paramref name="before"/>.</summary>
    internal bool DeleteIfOlder(string hash, DateTimeOffset before)
    {
        lock (_deleting)
            return Exists(hash) && File.GetLastWriteTimeUtc(PathOf(hash)) < before.UtcDateTime && Delete(hash);
    }

    /// <summary>
    /// Takes over a content from another store without copying it. Safe because neither store ever changes a file:
    /// deleting it in one leaves the other's.
    /// </summary>
    internal bool TryLink(DiskContentStore from, string hash)
    {
        try
        {
            if (!from.Exists(hash))
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(hash))!);
            return HardLink.TryCreate(PathOf(hash), from.PathOf(hash));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Every stored content. A file that isn't named by a hash, or isn't where its hash says, is ignored.</summary>
    /// <exception cref="ContentStoreException">The folder couldn't be read.</exception>
    public IReadOnlyList<StoredContent> List()
    {
        if (!Directory.Exists(Folder))
            return [];
        try
        {
            return [.. new DirectoryInfo(Folder).EnumerateDirectories()
                .SelectMany(d => d.EnumerateFiles().Where(f => ContentRef.IsHash(f.Name) && f.Name[..2] == d.Name))
                .Select(f => new StoredContent(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ContentStoreException($"The stored contents couldn't be listed: {ex.Message}", ex);
        }
    }

    /// <summary>Removes temporary files that an interrupted write left behind, older than <paramref name="before"/>.</summary>
    public void DeleteLeftovers(DateTimeOffset before)
    {
        if (!Directory.Exists(Folder))
            return;
        foreach (var file in Directory.EnumerateFiles(Folder, "*" + TemporaryExtension))
            if (File.GetLastWriteTimeUtc(file) < before.UtcDateTime)
                TryDelete(file);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
