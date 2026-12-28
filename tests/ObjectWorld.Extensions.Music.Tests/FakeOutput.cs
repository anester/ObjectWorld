using ObjectWorld.Extensions.Music.Decoding;
using ObjectWorld.Extensions.Music.Playback;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>A sound device that plays when the test lets time pass, and hears nothing else.</summary>
internal sealed class FakeOutput : ISoundOutput
{
    private readonly Lock _lock = new();
    private Device? _device;

    public bool IsMissing { get; set; }
    public int Opened { get; private set; }
    public bool IsOpen => Now is not null;
    public bool IsPlaying => Now is { Plays: true };
    public float Loudest { get; set; }

    private Device? Now { get { lock (_lock) return _device; } }

    public ISoundDevice Open(int sampleRate, int channels, Func<float[], int, int, int> read, Action<SoundEnd> ended)
    {
        if (IsMissing)
            throw new AudioException("There is no sound device that can be used.");
        lock (_lock)
        {
            Assert.Null(_device); // never two at once
            Opened++;
            return _device = new Device(this, sampleRate * channels / 10, read, ended);
        }
    }

    /// <summary>Plays this many seconds, a tenth at a time, and waits each time until the engine has dealt with it.</summary>
    public async Task PlayAsync(MusicEngine engine, double seconds)
    {
        await engine.WhenIdle();
        for (var n = 0; n < Math.Round(seconds * 10); n++)
        {
            if (Now is { Plays: true } device)
            {
                var buffer = new float[device.Tenth];
                var read = device.Read(buffer, 0, buffer.Length);
                Loudest = Math.Max(Loudest, buffer.Max());
                if (read == 0)
                    device.Ended(SoundEnd.Finished);
            }
            await engine.WhenIdle();
        }
    }

    public async Task EndAsync(MusicEngine engine, SoundEnd end)
    {
        Now!.Ended(end);
        await engine.WhenIdle();
    }

    private sealed class Device(FakeOutput owner, int tenth, Func<float[], int, int, int> read, Action<SoundEnd> ended) : ISoundDevice
    {
        public int Tenth => tenth;
        public bool Plays { get; private set; }
        public Func<float[], int, int, int> Read => read;
        public Action<SoundEnd> Ended => ended;
        public void Play() => Plays = true;
        public void Pause() => Plays = false;

        public void Dispose()
        {
            lock (owner._lock)
                owner._device = null;
        }
    }
}
