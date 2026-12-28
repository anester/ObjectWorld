namespace ObjectWorld.Extensions.Music.Decoding;

/// <summary>Reads one or more formats. A new format is one more class in <see cref="AudioFile.Decoders"/>.</summary>
public interface IAudioDecoder
{
    /// <summary>Whether it is meant for this format. Opening can still fail.</summary>
    bool CanRead(AudioFormat format);

    /// <summary>Opens a stream that can seek and is at its start. Any exception means that the file can't be played.</summary>
    /// <param name="stream">The caller closes it after the audio.</param>
    IAudioStream Open(Stream stream);
}

/// <summary>Audio that is being read, as samples between -1 and 1. Used by one thread at a time.</summary>
public interface IAudioStream : IDisposable
{
    int SampleRate { get; }
    int Channels { get; }

    /// <summary>Null when the file doesn't say.</summary>
    TimeSpan? Duration { get; }

    TimeSpan Position { get; }

    /// <summary>Reads samples of all channels, one after the other. 0 at the end.</summary>
    int Read(Span<float> samples);

    void Seek(TimeSpan position);

    /// <summary>What the file says about itself, or null. Text from outside.</summary>
    string? Title => null;

    /// <inheritdoc cref="Title"/>
    string? Artist => null;
}

/// <summary>A file that can't be played, with a message for people. It never says where the file is.</summary>
public sealed class AudioException(string message, Exception? inner = null) : Exception(message, inner);
