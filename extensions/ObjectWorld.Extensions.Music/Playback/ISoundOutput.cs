namespace ObjectWorld.Extensions.Music.Playback;

/// <summary>Why a device doesn't play any more.</summary>
public enum SoundEnd
{
    /// <summary>It was given no more samples, and has played all it got.</summary>
    Finished,

    /// <summary>The user or Windows chose another default device.</summary>
    Changed,

    /// <summary>The device is gone or failed.</summary>
    Lost,
}

/// <summary>Where sound goes. Tests have one with a clock of its own.</summary>
public interface ISoundOutput
{
    /// <summary>Opens the default device for samples of this kind; it doesn't play yet.</summary>
    /// <param name="read">Gives the next samples, interleaved; 0 at the end. Called on a thread of the device.</param>
    /// <param name="ended">Told once, on any thread, and not after it was disposed on purpose.</param>
    /// <exception cref="Decoding.AudioException">There is no device, or it can't be used.</exception>
    ISoundDevice Open(int sampleRate, int channels, Func<float[], int, int, int> read, Action<SoundEnd> ended);
}

public interface ISoundDevice : IDisposable
{
    void Play();
    void Pause();
}
