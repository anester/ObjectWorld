namespace ObjectWorld.Extensions.Music.Decoding;

/// <summary>What a file is by its contents.</summary>
public enum AudioFormat
{
    Unknown,
    Mp3,
    Vorbis,
    Opus,
    Flac,
    Wav,
    Aiff,
    Aac,
    Mp4,
    Wma,
}

/// <summary>Recognizes audio by its first bytes; the name of a file says nothing here.</summary>
public static class AudioFormats
{
    /// <summary>How much of a file is looked at, after a tag at its start.</summary>
    public const int HeadBytes = 4096;

    /// <summary>The length of an ID3v2 tag that these bytes begin, or 0.</summary>
    public static long TagLength(ReadOnlySpan<byte> head) =>
        head.Length >= 10 && head.StartsWith("ID3"u8) && ((head[6] | head[7] | head[8] | head[9]) & 0x80) == 0
            ? 10 + ((long)head[6] << 21 | (long)head[7] << 14 | (long)head[8] << 7 | head[9]) + ((head[5] & 0x10) != 0 ? 10 : 0) : 0;

    /// <summary>The format of a stream that can seek; it is left at its start.</summary>
    public static AudioFormat Of(Stream stream)
    {
        var head = Head(stream, 0);
        var tag = TagLength(head);
        if (tag > 0)
            head = Head(stream, tag);
        stream.Position = 0;
        var format = Of(head);
        return tag > 0 && format == AudioFormat.Unknown ? AudioFormat.Mp3 : format; // some have padding after the tag
    }

    private static byte[] Head(Stream stream, long at)
    {
        if (at >= stream.Length)
            return [];
        stream.Position = at;
        var head = new byte[HeadBytes];
        return head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
    }

    public static AudioFormat Of(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("OggS"u8))
        {
            // The first packet is after the table of segment sizes.
            var packet = head.Length > 27 && head.Length > 27 + head[26] ? head[(27 + head[26])..] : [];
            return packet.StartsWith("OpusHead"u8) ? AudioFormat.Opus : packet.StartsWith("\u0001vorbis"u8) ? AudioFormat.Vorbis : AudioFormat.Unknown;
        }
        if (head.StartsWith("fLaC"u8))
            return AudioFormat.Flac;
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..].StartsWith("WAVE"u8))
            return AudioFormat.Wav;
        if (head.Length >= 12 && head.StartsWith("FORM"u8) && (head[8..].StartsWith("AIFF"u8) || head[8..].StartsWith("AIFC"u8)))
            return AudioFormat.Aiff;
        if (head.Length >= 8 && head[4..].StartsWith("ftyp"u8))
            return AudioFormat.Mp4;
        if (head.StartsWith((ReadOnlySpan<byte>)[0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11]))
            return AudioFormat.Wma;
        // A frame of MPEG audio: eleven bits set, then a version, a layer, a bit rate and a sample rate that exist. AAC has layer 0.
        if (head.Length >= 4 && head[0] == 0xFF && (head[1] & 0xE0) == 0xE0)
        {
            if ((head[1] & 0xF6) == 0xF0)
                return AudioFormat.Aac;
            if ((head[1] & 0x18) != 0x08 && (head[1] & 0x06) != 0 && (head[2] & 0xF0) != 0xF0 && (head[2] & 0x0C) != 0x0C)
                return AudioFormat.Mp3;
        }
        return AudioFormat.Unknown;
    }
}
