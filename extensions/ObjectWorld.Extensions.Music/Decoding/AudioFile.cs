namespace ObjectWorld.Extensions.Music.Decoding;

/// <summary>
/// An opened audio file. Files come from outside and may be broken in any way, so whatever a decoder throws becomes an
/// <see cref="AudioException"/>, and what it says of itself is checked.
/// </summary>
public sealed class AudioFile : IAudioStream
{
    /// <summary>In the order in which they are tried; Windows comes last, for what the others don't know or can't read.</summary>
    public static IReadOnlyList<IAudioDecoder> Decoders { get; } =
        [new Mp3Decoder(), new VorbisDecoder(), new OpusDecoder(), new WavDecoder(), new AiffDecoder(), new WindowsDecoder()];

    private const int MaxText = 200;
    internal const string Broken = "The file is damaged or cut off.";

    private readonly Stream _stream;
    private readonly IAudioStream _audio;
    private bool _disposed;

    private AudioFile(Stream stream, AudioFormat format, IAudioStream audio) => (_stream, Format, _audio) = (stream, format, audio);

    public AudioFormat Format { get; }

    /// <summary>Opens audio and takes over the stream, which is closed also when this fails.</summary>
    /// <exception cref="AudioException">It can't be played; the message says why.</exception>
    public static AudioFile Open(Stream stream) => Open(stream, Decoders);

    /// <inheritdoc cref="Open(Stream)"/>
    public static AudioFile Open(Stream stream, IReadOnlyList<IAudioDecoder> decoders)
    {
        try
        {
            if (!stream.CanSeek)
                throw new AudioException("This file can't be read out of order, which playing needs.");
            if (stream.Length == 0)
                throw new AudioException("The file is empty.");
            var format = AudioFormats.Of(stream);
            if (format == AudioFormat.Unknown)
                throw new AudioException("This isn't audio of a kind that can be played here.");
            Exception? why = null;
            foreach (var decoder in decoders.Where(d => d.CanRead(format)).TakeWhile(_ => why is null or NotSupportedException))
            {
                IAudioStream? audio = null;
                try
                {
                    stream.Position = 0;
                    audio = decoder.Open(stream);
                    if (audio.SampleRate is < 1000 or > 768_000 || audio.Channels is < 1 or > 32)
                        throw new AudioException(Broken);
                    return new AudioFile(stream, format, audio);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    audio?.Dispose();
                    why = ex; // only what a decoder doesn't know goes on to the next one, not what is broken
                }
            }
            throw why as AudioException ?? new AudioException(Broken, why);
        }
        catch (Exception ex)
        {
            stream.Dispose();
            if (ex is IOException or UnauthorizedAccessException)
                throw new AudioException("The file can't be read. It may be gone or in use.", ex);
            throw;
        }
    }

    public int SampleRate => _audio.SampleRate;
    public int Channels => _audio.Channels;
    public TimeSpan? Duration => Safe(() => _audio.Duration) is { } length && length > TimeSpan.Zero ? length : null;
    public TimeSpan Position => Safe(() => _audio.Position);
    public string? Title => Plain(Safe(() => _audio.Title));
    public string? Artist => Plain(Safe(() => _audio.Artist));

    public int Read(Span<float> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int read;
        try { read = _audio.Read(samples[..(samples.Length - samples.Length % Channels)]); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AudioException)) { throw new AudioException(Broken, ex); }
        foreach (ref var sample in samples[..read])
            sample = float.IsFinite(sample) ? Math.Clamp(sample, -1, 1) : 0; // a damaged file isn't a loud one
        return read;
    }

    public void Seek(TimeSpan position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (Duration is { } length && position > length)
            position = length;
        try { _audio.Seek(position); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AudioException)) { throw new AudioException(Broken, ex); }
    }

    private static T? Safe<T>(Func<T> ask)
    {
        try { return ask(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return default; }
    }

    /// <summary>Text from a file as it can be shown: one line, and not long.</summary>
    internal static string? Plain(string? text)
    {
        if (text is null)
            return null;
        var plain = new string([.. text.Take(MaxText * 4).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim();
        if (plain.Length > MaxText)
            plain = plain[..(char.IsHighSurrogate(plain[MaxText - 1]) ? MaxText - 1 : MaxText)];
        return plain.Length == 0 ? null : plain;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { _audio.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // the file is closed whatever the decoder thinks
        finally { _stream.Dispose(); }
    }
}

/// <summary>A decoder may close its stream; the file does that itself, after it.</summary>
internal sealed class KeptOpen(Stream inner) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override int Read(Span<byte> buffer) => inner.Read(buffer);
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
