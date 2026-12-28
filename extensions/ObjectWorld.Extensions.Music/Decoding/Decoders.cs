using Concentus;
using Concentus.Oggfile;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NLayer;
using NVorbis;

namespace ObjectWorld.Extensions.Music.Decoding;

internal sealed class Mp3Decoder : IAudioDecoder
{
    public bool CanRead(AudioFormat format) => format == AudioFormat.Mp3;
    public IAudioStream Open(Stream stream) => new Audio(stream);

    private sealed class Audio : IAudioStream
    {
        private readonly MpegFile _file;
        private readonly (string? Title, string? Artist) _tags;
        private float[] _buffer = [];

        public Audio(Stream stream)
        {
            _tags = Id3.Read(stream);
            stream.Position = 0;
            _file = new MpegFile(new KeptOpen(stream));
        }

        public int SampleRate => _file.SampleRate;
        public int Channels => _file.Channels;
        public TimeSpan? Duration => _file.Duration;
        public TimeSpan Position => _file.Time;
        public string? Title => _tags.Title;
        public string? Artist => _tags.Artist;

        public int Read(Span<float> samples)
        {
            if (_buffer.Length < samples.Length)
                _buffer = new float[samples.Length];
            var read = _file.ReadSamples(_buffer, 0, samples.Length);
            _buffer.AsSpan(0, read).CopyTo(samples);
            return read;
        }

        public void Seek(TimeSpan position) => _file.Time = position;
        public void Dispose() => _file.Dispose();
    }
}

internal sealed class VorbisDecoder : IAudioDecoder
{
    public bool CanRead(AudioFormat format) => format == AudioFormat.Vorbis;
    public IAudioStream Open(Stream stream) => new Audio(new VorbisReader(new KeptOpen(stream), closeOnDispose: false));

    private sealed class Audio(VorbisReader file) : IAudioStream
    {
        private bool _atEnd;

        public int SampleRate => file.SampleRate;
        public int Channels => file.Channels;
        public TimeSpan? Duration => file.TotalTime;
        public TimeSpan Position => _atEnd ? file.TotalTime : file.TimePosition;
        public string? Title => file.Tags.Title;
        public string? Artist => file.Tags.Artist;
        public int Read(Span<float> samples) => _atEnd ? 0 : file.ReadSamples(samples);

        public void Seek(TimeSpan position)
        {
            _atEnd = position >= file.TotalTime; // the library never comes back from a seek to the very end
            if (!_atEnd)
                file.TimePosition = position;
        }

        public void Dispose() => file.Dispose();
    }
}

internal sealed class OpusDecoder : IAudioDecoder
{
    public bool CanRead(AudioFormat format) => format == AudioFormat.Opus;
    public IAudioStream Open(Stream stream) => new Audio(stream);

    /// <summary>Opus always decodes at 48 kHz, and to two channels whatever is in the file.</summary>
    private sealed class Audio : IAudioStream
    {
        private const int Rate = 48_000;
        private readonly Stream _stream;
        private readonly IOpusDecoder _decoder;
        private OpusOggReadStream _file;
        private short[] _packet = [];
        private int _at;
        private long _frames;

        public Audio(Stream stream)
        {
            _stream = stream;
            _decoder = OpusCodecFactory.CreateDecoder(Rate, 2);
            _file = Start();
            if (!_file.HasNextPacket)
                throw new AudioException("There is no sound in the file.");
        }

        public int SampleRate => Rate;
        public int Channels => 2;
        public TimeSpan? Duration => _file.TotalTime;
        public TimeSpan Position => TimeSpan.FromSeconds((double)_frames / Rate);
        public string? Title => Tag("title");
        public string? Artist => Tag("artist");

        private string? Tag(string name) => _file.Tags?.Fields.FirstOrDefault(f => string.Equals(f.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        public int Read(Span<float> samples)
        {
            var read = 0;
            while (read < samples.Length)
            {
                if (_at == _packet.Length)
                {
                    if (!_file.HasNextPacket)
                        break;
                    (_packet, _at) = (_file.DecodeNextPacket() ?? [], 0); // null for a packet that is broken
                    continue;
                }
                var count = Math.Min(samples.Length - read, _packet.Length - _at);
                for (var i = 0; i < count; i++)
                    samples[read + i] = _packet[_at + i] / 32768f;
                (read, _at) = (read + count, _at + count);
            }
            _frames += read / 2;
            return read;
        }

        public void Seek(TimeSpan position)
        {
            // The library goes to the page before the place, some seconds long, and past everything when that is the last one. The rest is read away.
            _file = Start();
            var from = TimeSpan.Zero;
            if (position > TimeSpan.Zero)
            {
                _file.SeekTo(position);
                from = _file.CurrentTime;
                if (!_file.HasNextPacket || from > position)
                    (_file, from) = (Start(), TimeSpan.Zero);
            }
            (_packet, _at, _frames) = ([], 0, (long)(from.TotalSeconds * Rate));
            var skipped = new float[Rate / 5 * 2];
            for (var left = (long)(position.TotalSeconds * Rate) - _frames; left > 0;)
            {
                var read = Read(skipped.AsSpan(0, (int)Math.Min(skipped.Length, left * 2))) / 2;
                if (read == 0)
                    break;
                left -= read;
            }
        }

        private OpusOggReadStream Start()
        {
            _stream.Position = 0;
            _decoder.ResetState();
            return new OpusOggReadStream(_decoder, new KeptOpen(_stream));
        }

        public void Dispose() => _decoder.Dispose();
    }
}

/// <summary>Plain samples in a WAV file. What else a WAV can hold is left to Windows.</summary>
internal sealed class WavDecoder : IAudioDecoder
{
    public bool CanRead(AudioFormat format) => format == AudioFormat.Wav;

    public IAudioStream Open(Stream stream)
    {
        var file = new WaveFileReader(new KeptOpen(stream));
        return file.WaveFormat.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible
            ? new WaveAudio(file) : throw new NotSupportedException();
    }
}

internal sealed class AiffDecoder : IAudioDecoder
{
    public bool CanRead(AudioFormat format) => format == AudioFormat.Aiff;
    public IAudioStream Open(Stream stream) => new WaveAudio(new AiffFileReader(new KeptOpen(stream)));
}

/// <summary>What Windows itself can decode (Media Foundation), for formats without a decoder here: FLAC, AAC, ALAC, WMA, and a WAV with anything but plain samples.</summary>
internal sealed class WindowsDecoder : IAudioDecoder
{
    /// <summary>It may wait for something that never comes. Then it is left alone, and the file counts as one that can't be played.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private const string None = "Windows on this computer has no decoder for this file.";

    public bool CanRead(AudioFormat format) => format is AudioFormat.Flac or AudioFormat.Aac or AudioFormat.Mp4 or AudioFormat.Wma or AudioFormat.Wav;

    public IAudioStream Open(Stream stream)
    {
        if (!OperatingSystem.IsWindows())
            throw new AudioException("This kind of file needs a decoder that only Windows has.");
        var format = AudioFormats.Of(stream);
        if (format == AudioFormat.Mp4 && !Mp4Check.IsSound(stream))
            throw new AudioException(AudioFile.Broken);
        var length = FlacLength(stream);
        var kept = new KeptOpen(stream);
        try
        {
            return new Patient(InTime(() =>
            {
                MediaFoundationApi.Startup();
                return new WaveAudio(Reader(kept), () => Reader(kept));
            }), length, format == AudioFormat.Flac);
        }
        catch (Exception ex) when (ex is not (AudioException or OutOfMemoryException)) // some editions of Windows don't have it at all
        {
            throw new AudioException(None, ex);
        }
    }

    private static StreamMediaFoundationReader Reader(Stream stream)
    {
        stream.Position = 0;
        return new StreamMediaFoundationReader(stream, new MediaFoundationReader.MediaFoundationReaderSettings { RequestFloatOutput = true });
    }

    /// <summary>The length a FLAC file gives in its first block, which Windows only says in whole seconds; null for others.</summary>
    private static TimeSpan? FlacLength(Stream stream)
    {
        var head = new byte[26];
        stream.Position = 0;
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (read < head.Length || !head.AsSpan().StartsWith("fLaC"u8) || (head[4] & 0x7F) != 0)
            return null;
        var about = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(18));
        var (rate, samples) = (about >> 44, about & 0xF_FFFF_FFFF);
        return rate == 0 || samples == 0 ? null : TimeSpan.FromSeconds((double)samples / rate);
    }

    private static T InTime<T>(Func<T> work)
    {
        var working = Task.Run(work);
        if (((IAsyncResult)working).AsyncWaitHandle.WaitOne(Patience))
            return working.GetAwaiter().GetResult();
        working.ContinueWith(late => _ = late.Exception, TaskScheduler.Default);
        throw new AudioException(AudioFile.Broken);
    }

    /// <param name="readsAway">Windows starts a FLAC file over wherever it is asked to go. It reads one very fast, though, so what comes before the place is read away.</param>
    private sealed class Patient(IAudioStream audio, TimeSpan? length, bool readsAway) : IAudioStream
    {
        private long _frames;
        private float[] _buffer = [];
        private bool _stuck;

        public int SampleRate => audio.SampleRate;
        public int Channels => audio.Channels;
        public TimeSpan? Duration { get; } = length ?? audio.Duration;
        public TimeSpan Position => _stuck ? TimeSpan.Zero : readsAway ? TimeSpan.FromSeconds((double)_frames / SampleRate) : audio.Position;

        public int Read(Span<float> samples)
        {
            var count = samples.Length;
            if (_buffer.Length < count)
                _buffer = new float[count];
            var buffer = _buffer;
            var read = Try(() => audio.Read(buffer.AsSpan(0, count)));
            buffer.AsSpan(0, read).CopyTo(samples);
            _frames += read / Channels;
            return read;
        }

        public void Seek(TimeSpan position)
        {
            var frame = (long)(position.TotalSeconds * SampleRate);
            if (!readsAway || frame < _frames)
            {
                Try(() =>
                {
                    audio.Seek(readsAway ? TimeSpan.Zero : position);
                    return 0;
                });
                _frames = 0;
            }
            if (!readsAway)
                return;
            var skipped = new float[SampleRate * Channels];
            while (_frames < frame && Read(skipped.AsSpan(0, (int)Math.Min(skipped.Length, (frame - _frames) * Channels))) > 0) { }
        }

        private int Try(Func<int> work)
        {
            if (_stuck)
                throw new AudioException(AudioFile.Broken);
            _stuck = true; // until it came back
            var done = false;
            try
            {
                var result = InTime(() => { try { return work(); } finally { done = true; } });
                return result;
            }
            finally { _stuck = !done; }
        }

        public void Dispose()
        {
            if (!_stuck) // what hangs would hang this too
                audio.Dispose();
        }
    }
}

/// <param name="again">Opens the file once more, for a reader that can't go back after it came to the end.</param>
internal sealed class WaveAudio(WaveStream file, Func<WaveStream>? again = null) : IAudioStream
{
    private WaveStream _file = file;
    private ISampleProvider _samples = file.ToSampleProvider();
    private bool _ended;
    private float[] _buffer = [];

    public int SampleRate => _file.WaveFormat.SampleRate;
    public int Channels => _file.WaveFormat.Channels;
    public TimeSpan? Duration => _file.TotalTime;
    public TimeSpan Position => _file.CurrentTime;

    public int Read(Span<float> samples)
    {
        if (_buffer.Length < samples.Length)
            _buffer = new float[samples.Length];
        var read = _samples.Read(_buffer, 0, samples.Length);
        _ended |= read == 0;
        _buffer.AsSpan(0, read).CopyTo(samples);
        return read;
    }

    public void Seek(TimeSpan position)
    {
        if (_ended && again is not null)
        {
            _file.Dispose();
            _file = again();
            _samples = _file.ToSampleProvider();
        }
        _ended = false;
        _file.CurrentTime = position;
    }

    public void Dispose() => _file.Dispose();
}
