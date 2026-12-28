using System.Buffers.Binary;

namespace ObjectWorld.Extensions.Music.Decoding;

/// <summary>
/// Looks whether the boxes of an MP4 file fit in each other and its tables agree. Windows' own reader of these files can take the whole
/// process down on a damaged one, which nothing here could catch, so it only gets files that are sound in this way.
/// </summary>
public sealed class Mp4Check(Stream stream)
{
    private const int MaxBoxes = 20_000;
    /// <summary>The boxes a track needs, each once and in its place. A damaged size can hide one in another, or show it one level too high.</summary>
    private static readonly string[] s_needed =
        ["trak/tkhd", "trak/mdia", "mdia/mdhd", "mdia/hdlr", "mdia/minf", "minf/dinf", "dinf/dref", "minf/stbl", "stbl/stsd", "stbl/stts", "stbl/stsc", "stbl/stsz"];

    private const int MaxTableBytes = 64 * 1024 * 1024;

    private int _boxes, _tracks;

    public static bool IsSound(Stream stream)
    {
        try
        {
            var check = new Mp4Check(stream);
            return check.Walk(0, stream.Length, "", null) && check._tracks > 0;
        }
        catch (Exception ex) when (ex is IOException or OverflowException) { return false; }
        finally { stream.Position = 0; }
    }

    /// <summary>What the tables of one track say.</summary>
    private sealed class Track
    {
        public long? Samples, TimedSamples, Chunks;
        public (uint First, uint Count)[] Runs = [];
        public uint Descriptions;
        public bool HasScale;
        public readonly HashSet<string> Seen = [];

        public bool Agrees()
        {
            if (!s_needed.All(Seen.Contains) || !HasScale || Descriptions == 0 || Samples is not { } samples || TimedSamples != samples || Chunks is not { } chunks)
                return false;
            long inChunks = 0;
            for (var i = 0; i < Runs.Length; i++)
            {
                var next = i + 1 < Runs.Length ? Runs[i + 1].First : chunks + 1;
                if (next <= Runs[i].First || next > chunks + 1)
                    return false;
                inChunks = checked(inChunks + (next - Runs[i].First) * Runs[i].Count);
            }
            return inChunks == samples && (Runs.Length == 0 ? chunks == 0 : Runs[0].First == 1);
        }
    }

    private bool Walk(long at, long end, string parent, Track? track)
    {
        var head = new byte[16];
        while (end - at >= 8)
        {
            if (++_boxes > MaxBoxes)
                return false;
            stream.Position = at;
            stream.ReadExactly(head, 0, 8);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var type = System.Text.Encoding.Latin1.GetString(head, 4, 4);
            var body = at + 8;
            if (size == 0 && parent == "udta")
                return true; // an old way to end a list
            if (size == 1)
            {
                if (end - at < 16)
                    return false;
                stream.ReadExactly(head, 8, 8);
                (size, body) = (BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)), at + 16);
            }
            else if (size == 0 && parent.Length == 0)
                size = end - at;
            if (size < body - at || size > end - at || type.Any(c => c is < ' '))
                return false;
            if (!Box(type, body, at + size, parent, track))
                return false;
            at += size;
        }
        return parent.Length > 0 || at == end;
    }

    private bool Box(string type, long body, long end, string parent, Track? track)
    {
        if (track is not null && !track.Seen.Add($"{parent}/{type}") && parent is "trak" or "mdia" or "minf" or "stbl")
            return false;
        if (type is "smhd" && end - body != 8 || type is "hdlr" && end - body < 24)
            return false;
        switch (type)
        {
            case "trak" when parent == "moov":
                var own = new Track();
                _tracks++;
                return Walk(body, end, type, own) && own.Agrees();
            case "moov" when parent.Length == 0:
            case "mdia" or "minf" or "stbl" or "udta" or "edts" or "dinf" or "ilst":
                return Walk(body, end, type, track);
            case "meta":
                return end - body >= 4 && Walk(body + 4, end, type, track);
            case "mdhd" when track is not null:
                var times = Bytes(body, Math.Min(end, body + 24));
                var scale = times.Length >= 24 ? BinaryPrimitives.ReadUInt32BigEndian(times.AsSpan(times[0] == 1 ? 20 : 12)) : 0;
                track.HasScale = scale > 0;
                return true;
            case "stsd" when track is not null && parent == "stbl":
                var about = Table(body, end, 0);
                track.Descriptions = Count(about);
                return track.Descriptions is > 0 and < 100 && Descriptions(body + 8, end, track.Descriptions);
            case "stts" when track is not null && parent == "stbl":
                var times2 = Table(body, end, 8);
                track.TimedSamples = Entries(times2, 8).Sum(e => (long)e[0]);
                return true;
            case "stsc" when track is not null && parent == "stbl":
                track.Runs = [.. Entries(Table(body, end, 12), 12).Select(e => (e[0], e[1]))];
                return Entries(Table(body, end, 12), 12).All(e => e[1] > 0 && e[2] > 0 && e[2] <= 100);
            case "stsz" when track is not null && parent == "stbl":
                var sizes = Bytes(body, end);
                if (sizes.Length < 12)
                    return false;
                var (all, count) = (BinaryPrimitives.ReadUInt32BigEndian(sizes.AsSpan(4)), BinaryPrimitives.ReadUInt32BigEndian(sizes.AsSpan(8)));
                track.Samples = count;
                if (all != 0)
                    return all * (long)count <= stream.Length;
                if (sizes.Length - 12 < count * 4L)
                    return false;
                long total = 0;
                for (var i = 0; i < count; i++)
                    total += BinaryPrimitives.ReadUInt32BigEndian(sizes.AsSpan(12 + i * 4));
                return total <= stream.Length;
            case "stco" or "co64" when track is not null && parent == "stbl":
                var wide = type == "co64" ? 8 : 4;
                var places = Table(body, end, wide);
                track.Chunks = Count(places);
                for (var i = 0; i < track.Chunks; i++)
                {
                    var place = wide == 8 ? BinaryPrimitives.ReadInt64BigEndian(places.AsSpan(8 + i * 8)) : BinaryPrimitives.ReadUInt32BigEndian(places.AsSpan(8 + i * 4));
                    if (place < 0 || place >= stream.Length)
                        return false;
                }
                return true;
            default:
                return true;
        }
    }

    /// <summary>The descriptions of how the sound is coded: each in its own box, with boxes in it after the 28 bytes of a sound.</summary>
    private bool Descriptions(long at, long end, uint count)
    {
        for (var i = 0; i < count; i++)
        {
            if (end - at < 8)
                return false;
            var size = BinaryPrimitives.ReadUInt32BigEndian(Bytes(at, at + 8));
            if (size < 16 || size > end - at)
                return false;
            var type = System.Text.Encoding.Latin1.GetString(Bytes(at + 4, at + 8));
            if (type is "mp4a" or "alac" && (size < 36 || !Walk(at + 36, at + size, type, null)))
                return false;
            at += size;
        }
        return true;
    }

    private byte[] Bytes(long from, long to)
    {
        if (to - from > MaxTableBytes)
            throw new IOException("Too large.");
        var bytes = new byte[to - from];
        stream.Position = from;
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>A table with its version and count, which must have room for its entries.</summary>
    private byte[] Table(long body, long end, int entry)
    {
        var bytes = Bytes(body, end);
        return bytes.Length >= 8 && Count(bytes) * (long)entry <= bytes.Length - 8 ? bytes : throw new IOException("A table is cut off.");
    }

    private static uint Count(byte[] table) => BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(4));

    private static IEnumerable<uint[]> Entries(byte[] table, int entry)
    {
        for (var i = 0; i < Count(table); i++)
            yield return [.. Enumerable.Range(0, entry / 4).Select(n => BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(8 + i * entry + n * 4)))];
    }
}
