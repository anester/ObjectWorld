using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using ObjectWorld.Extensions.Music.Decoding;

namespace ObjectWorld.Extensions.Music.Playback;

/// <summary>The default sound device of Windows. It tells when another one becomes the default.</summary>
internal sealed class WindowsOutput : ISoundOutput
{
    private const int LatencyMs = 200;

    public ISoundDevice Open(int sampleRate, int channels, Func<float[], int, int, int> read, Action<SoundEnd> ended)
    {
        if (!OperatingSystem.IsWindows())
            throw new AudioException("Sound can only be played on Windows.");
        try { return new Device(new Samples(WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels), read), ended); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new AudioException("There is no sound device that can be used.", ex); }
    }

    private sealed class Samples(WaveFormat format, Func<float[], int, int, int> read) : ISampleProvider
    {
        public WaveFormat WaveFormat => format;
        public int Read(float[] buffer, int offset, int count) => read(buffer, offset, count);
    }

    private sealed class Device : ISoundDevice, IMMNotificationClient
    {
        private readonly MMDeviceEnumerator _devices = new();
        private readonly WasapiOut _out;
        private readonly Action<SoundEnd> _ended;
        private int _told;

        public Device(ISampleProvider samples, Action<SoundEnd> ended)
        {
            _ended = ended;
            try
            {
                _out = new WasapiOut(_devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia), AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
                try
                {
                    _out.PlaybackStopped += (_, e) => Tell(e.Exception is null ? SoundEnd.Finished : SoundEnd.Lost);
                    _out.Init(samples);
                    _devices.RegisterEndpointNotificationCallback(this);
                }
                catch
                {
                    _out.Dispose();
                    throw;
                }
            }
            catch
            {
                _devices.Dispose();
                throw;
            }
        }

        private void Tell(SoundEnd end)
        {
            if (Interlocked.Exchange(ref _told, 1) == 0)
                _ended(end);
        }

        public void Play() => _out.Play();
        public void Pause() => _out.Pause();

        public void Dispose()
        {
            Interlocked.Exchange(ref _told, 1);
            _devices.UnregisterEndpointNotificationCallback(this);
            _out.Dispose();
            _devices.Dispose();
        }

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia)
                Tell(SoundEnd.Changed);
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
