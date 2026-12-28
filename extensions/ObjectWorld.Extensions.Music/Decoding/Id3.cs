using System.Text;

namespace ObjectWorld.Extensions.Music.Decoding;

/// <summary>Title and artist from ID3 tags, version 1 and 2.2 to 2.4. Anything odd gives nothing.</summary>
internal static class Id3
{
    /// <summary>A tag can hold large pictures; title and artist are looked for in this much of it.</summary>
    private const int MaxTagBytes = 1024 * 1024;

    public static (string? Title, string? Artist) Read(Stream stream)
    {
        try
        {
            var (title, artist) = Second(stream);
            if (title is not null && artist is not null)
                return (title, artist);
            var (oldTitle, oldArtist) = First(stream);
            return (title ?? oldTitle, artist ?? oldArtist);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or IndexOutOfRangeException) { return default; }
    }

    private static (string? Title, string? Artist) First(Stream stream)
    {
        var tag = new byte[128];
        if (stream.Length < tag.Length)
            return default;
        stream.Position = stream.Length - tag.Length;
        stream.ReadExactly(tag);
        return tag.AsSpan().StartsWith("TAG"u8) ? (Text(Encoding.Latin1, tag.AsSpan(3, 30)), Text(Encoding.Latin1, tag.AsSpan(33, 30))) : default;
    }

    private static (string? Title, string? Artist) Second(Stream stream)
    {
        stream.Position = 0;
        var head = new byte[10];
        if (stream.ReadAtLeast(head, 10, throwOnEndOfStream: false) < 10 || AudioFormats.TagLength(head) is not (> 0 and var length))
            return default;
        var (version, flags) = (head[3], head[5]);
        if (version is < 2 or > 4 || (flags & 0x80) != 0 && version < 4)
            return default; // changed as a whole, which nobody does any more
        var tag = new byte[Math.Min(MaxTagBytes, Math.Min(length, stream.Length) - 10)];
        var data = tag.AsSpan(0, stream.ReadAtLeast(tag, tag.Length, throwOnEndOfStream: false));
        if ((flags & 0x40) != 0 && version > 2 && data.Length >= 4)
        {
            var extended = version == 4 ? Size(data, 4, 7) : Size(data, 4, 8) + 4;
            data = extended >= 0 && extended <= data.Length ? data[(int)extended..] : [];
        }

        string? title = null, artist = null;
        var (idLength, headLength) = version == 2 ? (3, 6) : (4, 10);
        while (data.Length > headLength && data[0] != 0 && (title is null || artist is null))
        {
            var id = Encoding.Latin1.GetString(data[..idLength]);
            var size = Size(data[idLength..], idLength, version == 4 ? 7 : 8);
            if (size < 0 || size > data.Length - headLength)
                break;
            var content = data.Slice(headLength, (int)size);
            var plain = version == 2 || data[9] == 0; // not compressed, encrypted or changed
            if (plain && id is "TIT2" or "TT2")
                title = Text(content);
            else if (plain && id is "TPE1" or "TP1")
                artist = Text(content);
            data = data[(headLength + (int)size)..];
        }
        return (title, artist);
    }

    private static long Size(ReadOnlySpan<byte> bytes, int count, int bits)
    {
        long size = 0;
        for (var i = 0; i < count; i++)
            size = size << bits | bytes[i];
        return size;
    }

    private static string? Text(ReadOnlySpan<byte> content) => content.Length < 2 ? null : content[0] switch
    {
        0 => Text(Encoding.Latin1, content[1..]),
        1 when content.Length >= 3 => Text(content[1] == 0xFE ? Encoding.BigEndianUnicode : Encoding.Unicode, content[3..]),
        2 => Text(Encoding.BigEndianUnicode, content[1..]),
        3 => Text(Encoding.UTF8, content[1..]),
        _ => null,
    };

    /// <summary>Up to the first zero: a second text after it is another artist or nothing.</summary>
    private static string? Text(Encoding encoding, ReadOnlySpan<byte> bytes)
    {
        var text = encoding.GetString(bytes);
        text = (text.IndexOf('\0', StringComparison.Ordinal) is >= 0 and var end ? text[..end] : text).Trim();
        return text.Length == 0 ? null : text;
    }
}
