using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using NAudio.Wave;
using OggVorbisEncoder;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>Makes short tones of 440 Hz in every format, so that no recorded music is needed.</summary>
internal static class Tone
{
    public const double Hertz = 440;

    public static float[] Samples(int rate, int channels, double seconds)
    {
        var samples = new float[(int)(rate * seconds) * channels];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (float)(Math.Sin(i / channels * 2 * Math.PI * Hertz / rate) * 0.5);
        return samples;
    }

    private static short[] Shorts(int rate, int channels, double seconds) => [.. Samples(rate, channels, seconds).Select(s => (short)(s * short.MaxValue))];

    public static byte[] Wav(int rate = 44_100, int channels = 1, double seconds = 0.5, bool floats = false)
    {
        using var file = new MemoryStream();
        using (var writer = new WaveFileWriter(file, floats ? WaveFormat.CreateIeeeFloatWaveFormat(rate, channels) : new WaveFormat(rate, 16, channels)))
            writer.WriteSamples(Samples(rate, channels, seconds), 0, (int)(rate * seconds) * channels);
        return file.ToArray();
    }

    public static byte[] Aiff(int rate = 44_100, int channels = 1, double seconds = 0.5)
    {
        using var file = new MemoryStream();
        using (var writer = new AiffFileWriter(file, new WaveFormat(rate, 16, channels)))
            writer.WriteSamples(Samples(rate, channels, seconds), 0, (int)(rate * seconds) * channels);
        return file.ToArray();
    }

    /// <summary>In two channels: NVorbis doesn't take what this encoder makes of one.</summary>
    public static byte[] Vorbis(int rate = 44_100, double seconds = 0.5, string? title = null, string? artist = null)
    {
        const int channels = 2;
        var info = VorbisInfo.InitVariableBitRate(channels, rate, 0.4f);
        var comments = new Comments();
        if (title is not null)
            comments.AddTag("TITLE", title);
        if (artist is not null)
            comments.AddTag("ARTIST", artist);
        var ogg = new OggStream(1);
        ogg.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        ogg.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(comments));
        ogg.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        using var file = new MemoryStream();
        void Flush(bool all)
        {
            while (ogg.PageOut(out var page, all))
            {
                file.Write(page.Header);
                file.Write(page.Body);
            }
        }
        Flush(true);
        var state = ProcessingState.Create(info);
        var samples = Samples(rate, 1, seconds);
        for (var at = 0; at < samples.Length; at += 1024)
        {
            var part = samples[at..Math.Min(samples.Length, at + 1024)];
            state.WriteData([.. Enumerable.Repeat(part, channels)], part.Length);
            Drain();
        }
        state.WriteEndOfStream();
        Drain();
        Flush(true);
        return file.ToArray();

        void Drain()
        {
            while (!ogg.Finished && state.PacketOut(out var packet))
            {
                ogg.PacketIn(packet);
                Flush(false);
            }
        }
    }

    public static byte[] Opus(double seconds = 0.5, string? title = null, string? artist = null)
    {
        using var file = new MemoryStream();
        var tags = new OpusTags { Comment = "tone" };
        if (title is not null)
            tags.Fields[OpusTagName.Title] = title;
        if (artist is not null)
            tags.Fields[OpusTagName.Artist] = artist;
        using var encoder = OpusCodecFactory.CreateEncoder(48_000, 1, OpusApplication.OPUS_APPLICATION_AUDIO);
        var writer = new OpusOggWriteStream(encoder, file, tags, 48_000, leaveOpen: true);
        var samples = Shorts(48_000, 1, seconds);
        writer.WriteSamples(samples, 0, samples.Length);
        writer.Finish();
        return file.ToArray();
    }

    /// <summary>The simplest FLAC there is: samples as they are, in frames of 4096.</summary>
    public static byte[] Flac(int rate = 44_100, double seconds = 0.5)
    {
        const int block = 4096;
        var samples = Shorts(rate, 1, seconds);
        var file = new List<byte>("fLaC"u8.ToArray());
        file.AddRange([0x80, 0, 0, 34, block >> 8, block & 0xFF, block >> 8, block & 0xFF, 0, 0, 0, 0, 0, 0]);
        var rest = (ulong)rate << 44 | 15ul << 36 | (uint)samples.Length; // rate, one channel, 16 bits, the number of samples
        for (var shift = 56; shift >= 0; shift -= 8)
            file.Add((byte)(rest >> shift));
        file.AddRange(new byte[16]); // no checksum
        for (var (at, frame) = (0, 0); at < samples.Length; at += block, frame++)
        {
            var count = Math.Min(block, samples.Length - at);
            List<byte> bytes = [0xFF, 0xF8, 0x70, 0x08, .. System.Text.Encoding.UTF8.GetBytes(char.ToString((char)frame)), (byte)(count - 1 >> 8), (byte)(count - 1)];
            bytes.Add((byte)Crc(bytes, 0x07, 8));
            bytes.Add(0x02);
            foreach (var sample in samples.AsSpan(at, count))
                bytes.AddRange([(byte)(sample >> 8), (byte)sample]);
            var crc = Crc(bytes, 0x8005, 16);
            bytes.AddRange([(byte)(crc >> 8), (byte)crc]);
            file.AddRange(bytes);
        }
        return [.. file];
    }

    private static int Crc(List<byte> bytes, int polynomial, int bits)
    {
        var crc = 0;
        foreach (var each in bytes)
        {
            crc ^= each << bits - 8;
            for (var i = 0; i < 8; i++)
                crc = ((crc & 1 << bits - 1) != 0 ? crc << 1 ^ polynomial : crc << 1) & (1 << bits) - 1;
        }
        return crc;
    }

    /// <summary>One of the tones that are kept as files.</summary>
    public static byte[] Kept(string name)
    {
        using var stream = typeof(Tone).Assembly.GetManifestResourceStream(name)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
