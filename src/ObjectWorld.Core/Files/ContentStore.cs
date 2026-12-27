using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace ObjectWorld.Core.Files;

/// <summary>What names some stored contents: the SHA-256 hash, as 64 lower-case hexadecimal characters, and the size in bytes.</summary>
public readonly record struct ContentRef(string Hash, long Size)
{
    public const int HashLength = 64;

    /// <summary>
    /// Whether a text is a hash as the store writes it. Only such a text ever becomes part of a path on the
    /// computer, so nothing named in a world can point outside the store.
    /// </summary>
    public static bool IsHash(string? text) =>
        text is { Length: HashLength } && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>The hash of these bytes, without storing them.</summary>
    public static ContentRef Of(ReadOnlySpan<byte> bytes) => new(Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length);
}

/// <summary>One stored content, as listed by <see cref="IContentStore.List"/>.</summary>
/// <param name="AddedAt">When it was last added (adding the same contents again counts), so clean-up can leave recent ones alone.</param>
public sealed record StoredContent(string Hash, long Size, DateTimeOffset AddedAt);

/// <summary>A content is missing, damaged, too large or couldn't be written. The message can be shown to the user.</summary>
public sealed class ContentStoreException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>
/// File contents by hash (Spec 41 §1). The same contents are kept once, and a stored content is never
/// modified. Safe from any thread; the methods block, so call them off the UI thread for big contents.
/// </summary>
public interface IContentStore
{
    /// <summary>
    /// Stores everything left in <paramref name="source"/>. When this returns, the contents are safely written.
    /// </summary>
    /// <param name="maxBytes">Refuses a longer source; nothing is stored then.</param>
    /// <exception cref="ContentStoreException">Too large, or it couldn't be written. Nothing was changed.</exception>
    ContentRef Add(Stream source, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default);

    /// <summary>A seekable, read-only stream. The size is checked, not the hash (<see cref="ContentStoreExtensions.Verify"/>).</summary>
    /// <exception cref="ContentStoreException">It is missing, unreadable, or not the size it should be.</exception>
    Stream Open(ContentRef content);

    bool Exists(string hash);

    /// <summary>Removes a content. False when it wasn't there or is in use.</summary>
    bool Delete(string hash);

    IReadOnlyList<StoredContent> List();
}

public static class ContentStoreExtensions
{
    /// <summary>Contents up to this size may be read whole, and then their hash is checked.</summary>
    public const int MaxWholeRead = 2 * 1024 * 1024;

    public static ContentRef Add(this IContentStore store, byte[] bytes) => store.Add(new MemoryStream(bytes, writable: false));

    /// <summary>Reads a content whole, checking its hash.</summary>
    /// <exception cref="ContentStoreException">It is missing, damaged, or larger than <paramref name="maxBytes"/>.</exception>
    public static byte[] ReadAll(this IContentStore store, ContentRef content, long maxBytes = MaxWholeRead)
    {
        if (content.Size > maxBytes)
            throw new ContentStoreException($"The contents are {content.Size:N0} bytes; at most {maxBytes:N0} can be read whole.");
        using var stream = store.Open(content);
        var bytes = new byte[content.Size];
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (IOException ex)
        {
            throw new ContentStoreException($"The contents couldn't be read: {ex.Message}", ex);
        }
        return ContentRef.Of(bytes) == content ? bytes : throw Damaged(content);
    }

    /// <summary>Reads a content through and checks its hash; null when it is as it should be, or what is wrong.</summary>
    public static string? Verify(this IContentStore store, ContentRef content, CancellationToken cancellationToken = default)
    {
        try
        {
            using var stream = store.Open(content);
            return HashOf(stream, cancellationToken) == content.Hash ? null : Damaged(content).Message;
        }
        catch (IOException ex)
        {
            return ex.Message;
        }
    }

    public static ContentStoreException Damaged(ContentRef content) =>
        new($"The stored contents {content.Hash[..Math.Min(12, content.Hash.Length)]}… are damaged: they no longer match their hash.");

    internal static string HashOf(Stream stream, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

/// <summary>A content store in memory: for tests, and for a world that isn't in a library.</summary>
public sealed class InMemoryContentStore(TimeProvider? time = null) : IContentStore
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (byte[] Bytes, DateTimeOffset AddedAt)> _contents = new(StringComparer.Ordinal);

    public ContentRef Add(Stream source, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (copy.Length + read > maxBytes)
                throw new ContentStoreException($"The contents are larger than {maxBytes:N0} bytes.");
            copy.Write(buffer, 0, read);
        }
        var bytes = copy.ToArray();
        var content = ContentRef.Of(bytes);
        _contents[content.Hash] = (bytes, _time.GetUtcNow());
        return content;
    }

    public Stream Open(ContentRef content) =>
        !_contents.TryGetValue(content.Hash, out var found) ? throw new ContentStoreException("The stored contents are missing.")
        : found.Bytes.Length != content.Size ? throw ContentStoreExtensions.Damaged(content)
        : new MemoryStream(found.Bytes, writable: false);

    public bool Exists(string hash) => _contents.ContainsKey(hash);

    public bool Delete(string hash) => _contents.TryRemove(hash, out _);

    public IReadOnlyList<StoredContent> List() => [.. _contents.Select(c => new StoredContent(c.Key, c.Value.Bytes.Length, c.Value.AddedAt))];
}
