using System.Text;
using ObjectWorld.Extensions.Music.Decoding;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>Spec 43.2: every format is recognized by its contents, decodes to the tone that was made, and does no harm when it is broken.</summary>
public class DecoderTests
{
    private static byte[] Make(string kind) => kind switch
    {
        "wav" => Tone.Wav(),
        "wav float stereo" => Tone.Wav(48_000, 2, floats: true),
        "aiff" => Tone.Aiff(channels: 2),
        "vorbis" => Tone.Vorbis(),
        "vorbis 48" => Tone.Vorbis(48_000),
        "opus" => Tone.Opus(),
        "flac" => Tone.Flac(),
        _ => Tone.Kept($"tone.{kind}"),
    };

    private sealed class Watched(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public bool IsClosed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsClosed = true;
            base.Dispose(disposing);
        }
    }

    private static float[] ReadAll(AudioFile audio, int most = 20_000_000)
    {
        var all = new List<float>();
        var buffer = new float[audio.SampleRate / 10 * audio.Channels];
        while (audio.Read(buffer) is > 0 and var read)
        {
            all.AddRange(buffer.AsSpan(0, read));
            Assert.True(all.Count <= most, "It never ends.");
        }
        return [.. all];
    }

    /// <summary>The pitch in the middle of it, by how often the first channel goes up through zero.</summary>
    private static double Pitch(float[] samples, int rate, int channels)
    {
        var one = samples.Where((_, i) => i % channels == 0).ToArray();
        var middle = one[(one.Length / 4)..(one.Length * 3 / 4)];
        return middle.Zip(middle.Skip(1)).Count(p => p.First < 0 && p.Second >= 0) / ((double)middle.Length / rate);
    }

    private static void SoundsRight(string kind, AudioFormat format)
    {
        var stream = new Watched(Make(kind));
        var audio = AudioFile.Open(stream);
        Assert.Equal(format, audio.Format);
        Assert.InRange(audio.Duration!.Value.TotalSeconds, 0.45, 0.7);
        var samples = ReadAll(audio);
        Assert.InRange((double)samples.Length / audio.Channels / audio.SampleRate, 0.45, 0.7);
        Assert.InRange(Pitch(samples, audio.SampleRate, audio.Channels), 425, 455);
        Assert.InRange(samples.Max(), 0.3f, 0.7f);

        // Back to the middle: about half of it is left. Windows Media can only start at a few places.
        audio.Seek(TimeSpan.FromSeconds(0.25));
        Assert.InRange(audio.Position.TotalSeconds, 0.15, 0.35);
        Assert.InRange((double)ReadAll(audio).Length / audio.Channels / audio.SampleRate, 0.15, format == AudioFormat.Wma ? 0.7 : 0.45);
        audio.Seek(TimeSpan.FromHours(1)); // past the end is the end
        Assert.InRange((double)ReadAll(audio).Length / audio.Channels / audio.SampleRate, 0, format == AudioFormat.Wma ? 0.7 : 0.1);
        audio.Seek(TimeSpan.Zero);
        Assert.InRange((double)ReadAll(audio).Length / audio.Channels / audio.SampleRate, 0.4, 0.7);
        Assert.False(stream.IsClosed);
        audio.Dispose();
        Assert.True(stream.IsClosed);
    }

    [Theory]
    [InlineData("wav", AudioFormat.Wav)]
    [InlineData("wav float stereo", AudioFormat.Wav)]
    [InlineData("aiff", AudioFormat.Aiff)]
    [InlineData("vorbis", AudioFormat.Vorbis)]
    [InlineData("vorbis 48", AudioFormat.Vorbis)]
    [InlineData("opus", AudioFormat.Opus)]
    [InlineData("mp3", AudioFormat.Mp3)]
    public void A_tone_sounds_right(string kind, object format) => SoundsRight(kind, (AudioFormat)format);

    /// <summary>These need decoders of Windows, which a server may not have.</summary>
    [Theory]
    [InlineData("flac", AudioFormat.Flac)]
    [InlineData("m4a", AudioFormat.Mp4)]
    [InlineData("wma", AudioFormat.Wma)]
    public void A_tone_that_Windows_decodes_sounds_right(string kind, object format)
    {
        try { AudioFile.Open(new MemoryStream(Make(kind))).Dispose(); }
        catch (AudioException ex) when (ex.Message.Contains("Windows", StringComparison.Ordinal)) { Assert.Skip("Windows has no decoder for it here."); }
        SoundsRight(kind, (AudioFormat)format);
        if (kind == "flac")
            SeeksRight(Tone.Flac(seconds: 20));
    }

    [Fact]
    public void Seeking_in_a_longer_file_lands_where_it_should()
    {
        foreach (var bytes in new[] { Tone.Opus(20), Tone.Vorbis(seconds: 20), Tone.Wav(seconds: 20) })
            SeeksRight(bytes);
    }

    private static void SeeksRight(byte[] bytes)
    {
        using (var audio = AudioFile.Open(new MemoryStream(bytes)))
        {
            foreach (var to in new[] { 13.0, 2.5, 19.5, 0 })
            {
                audio.Seek(TimeSpan.FromSeconds(to));
                Assert.InRange(audio.Position.TotalSeconds, to - 0.1, to + 0.1);
                Assert.InRange((double)ReadAll(audio).Length / audio.Channels / audio.SampleRate, 20 - to - 0.2, 20 - to + 0.2);
            }
        }
    }

    /// <summary>Windows' reader of MP4 files takes the process down on some that are damaged, so these must not get there.</summary>
    [Fact]
    public void An_MP4_with_boxes_that_dont_fit_never_gets_to_Windows()
    {
        var whole = Tone.Kept("tone.m4a");
        Assert.True(Mp4Check.IsSound(new MemoryStream(whole)));
        foreach (var (at, value) in new[] { (6511, 53), (6564, 60), (6255, 1), (6371, 200), (6471, 0) }) // sizes of boxes; the first two crashed
        {
            var bytes = (byte[])whole.Clone();
            Assert.NotEqual(value, bytes[at]);
            bytes[at] = (byte)value;
            Assert.False(Mp4Check.IsSound(new MemoryStream(bytes)));
            Assert.Contains("damaged", Assert.Throws<AudioException>(() => AudioFile.Open(new MemoryStream(bytes))).Message);
        }
        foreach (var length in new[] { 20, 3000, 6300, whole.Length - 1 })
            Assert.False(Mp4Check.IsSound(new MemoryStream(whole[..length])));
    }

    [Fact]
    public void What_is_not_audio_says_so_and_is_closed()
    {
        foreach (var (bytes, says) in new (byte[], string)[]
        {
            ([], "empty"), ([1], "isn't audio"), ("Just a text, whatever its name is."u8.ToArray(), "isn't audio"), (new byte[100_000], "isn't audio"),
            ([.. "OggS"u8, .. new byte[200]], "isn't audio"),
        })
        {
            var stream = new Watched(bytes);
            Assert.Contains(says, Assert.Throws<AudioException>(() => AudioFile.Open(stream)).Message);
            Assert.True(stream.IsClosed);
        }
    }

    [Theory]
    [InlineData("wav")]
    [InlineData("aiff")]
    [InlineData("vorbis")]
    [InlineData("opus")]
    [InlineData("mp3")]
    [InlineData("flac")]
    [InlineData("m4a")]
    [InlineData("wma")]
    public void Broken_and_cut_off_files_end_with_a_message_or_early(string kind)
    {
        var whole = Make(kind);
        var random = new Random(43);
        var broken = new List<byte[]>();
        foreach (var part in new[] { 5, 12, 30, 60, 200, 1000, whole.Length / 2, whole.Length - 3 })
            broken.Add(whole[..Math.Min(part, whole.Length)]);
        for (var i = 0; i < 25; i++)
        {
            var bytes = (byte[])whole.Clone();
            for (var n = 0; n < 1 + i; n++)
                bytes[random.Next(i % 2 == 0 ? 12 : 0, i % 3 == 0 ? Math.Min(200, bytes.Length) : bytes.Length)] = (byte)random.Next(256);
            broken.Add(bytes);
        }
        foreach (var bytes in broken)
        {
            var stream = new Watched(bytes);
            try
            {
                using var audio = AudioFile.Open(stream);
                Assert.All(ReadAll(audio), s => Assert.InRange(s, -1f, 1f));
                audio.Seek(TimeSpan.FromSeconds(0.2));
                ReadAll(audio);
            }
            catch (AudioException ex) { Assert.NotEmpty(ex.Message); }
            Assert.True(stream.IsClosed);
        }
    }

    [Fact]
    public void Title_and_artist_come_from_the_file_and_are_plain_and_short()
    {
        static (string?, string?) Says(byte[] bytes)
        {
            using var audio = AudioFile.Open(new MemoryStream(bytes));
            return (audio.Title, audio.Artist);
        }
        Assert.Equal(("Evening", "The Testers"), Says(Tone.Vorbis(title: "Evening", artist: "The Testers")));
        Assert.Equal(("Matinée", "Nobody"), Says(Tone.Opus(title: "Matinée", artist: "Nobody")));
        Assert.Equal((null, null), Says(Tone.Wav()));

        var mp3 = Tone.Kept("tone.mp3");
        mp3 = mp3[(int)AudioFormats.TagLength(mp3)..];
        static byte[] Frame(string id, byte encoding, byte[] text) => [.. Encoding.Latin1.GetBytes(id), 0, 0, (byte)(text.Length + 1 >> 7), (byte)(text.Length + 1 & 0x7F), 0, 0, encoding, .. text];
        static byte[] Tagged(params byte[][] frames)
        {
            byte[] all = [.. frames.SelectMany(f => f), .. new byte[20]];
            return [.. "ID3"u8, 4, 0, 0, 0, 0, (byte)(all.Length >> 7), (byte)(all.Length & 0x7F), .. all];
        }
        Assert.Equal(("Noon", "Zoë"), Says([.. Tagged(Frame("TIT2", 3, "Noon"u8.ToArray()), Frame("TPE1", 1, [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("Zoë\0Other")])), .. mp3]));
        Assert.Equal((new string('x', 200), null), Says([.. Tagged(Frame("TIT2", 3, Encoding.UTF8.GetBytes("\u202E\u0007" + new string('x', 500)))), .. mp3]));
        var old = new byte[128];
        "TAG"u8.CopyTo(old);
        "Old one"u8.CopyTo(old.AsSpan(3));
        "Old artist"u8.CopyTo(old.AsSpan(33));
        Assert.Equal(("Old one", "Old artist"), Says([.. mp3, .. old]));
        // A tag that lies about its size takes nothing with it.
        Assert.Equal((null, null), Says([.. Tagged([.. "TIT2"u8, 0x7F, 0x7F, 0x7F, 0x7F, 0, 0, 3]), .. mp3]));
    }
}
