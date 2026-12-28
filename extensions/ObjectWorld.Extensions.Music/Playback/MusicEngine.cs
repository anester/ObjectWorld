using System.Threading.Channels;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensions.Music.Decoding;

namespace ObjectWorld.Extensions.Music.Playback;

public enum PlayState
{
    Stopped,
    Playing,
    Paused,
}

public enum RepeatMode
{
    None,
    One,
    All,
}

/// <summary>What the player does at one moment.</summary>
/// <param name="Index">Of the current track in the playlist; -1 for none.</param>
/// <param name="Error">The last thing that went wrong; null once something plays again.</param>
public sealed record PlayStatus(PlayState State, Track? Track, int Index, string? Title, string? Artist, TimeSpan Position, TimeSpan? Duration, string? Error)
{
    public static readonly PlayStatus Nothing = new(PlayState.Stopped, null, -1, null, null, TimeSpan.Zero, null, null);
}

/// <summary>
/// Plays a playlist (Spec 43 §4). Everything is done one after the other on a worker, so a slow drive never holds up the caller: a method only
/// asks, and the events, raised on the worker, tell what came of it. It has a file and the device open only while it plays or is paused.
/// </summary>
public sealed class MusicEngine : IAsyncDisposable
{
    /// <summary>Previous goes back to the start of a track when it is further in than this.</summary>
    public static readonly TimeSpan BackToStart = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan ReportEvery = TimeSpan.FromMilliseconds(250);

    private readonly ISoundOutput _output;
    private readonly Func<Track, IFileItem?> _find;
    private readonly Random _random;
    private readonly Channel<Action> _work = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _worker;

    // Only the worker uses these.
    private readonly Dictionary<Track, string> _failed = [];
    private readonly List<Track> _history = []; // in the order played, for shuffle
    private readonly HashSet<Track> _round = []; // what shuffle has played in this round
    private Playlist _playlist;
    private Playing? _playing;
    private int _back; // how far Previous went back in the history

    private volatile PlayStatus _status = PlayStatus.Nothing;
    private volatile float _gain = 1;
    private volatile bool _shuffle, _disposed;
    private volatile RepeatMode _repeat;

    /// <param name="find">Finds the file of a track; null when it is gone. Called on the worker.</param>
    public MusicEngine(ISoundOutput output, Func<Track, IFileItem?> find, Random? random = null)
    {
        (_output, _find, _random) = (output, find, random ?? Random.Shared);
        _playlist = Playlist;
        _playlist.Changed += OnPlaylistChanged;
        _worker = Task.Run(WorkAsync);
    }

    /// <summary>A file and the device it plays on.</summary>
    private sealed class Playing(AudioFile audio)
    {
        public readonly Lock Lock = new();
        public AudioFile Audio => audio;
        public ISoundDevice? Device;
        public TimeSpan Reported;
        public string? Error;
        public bool AtEnd, Closed, Restarted;
    }

    public PlayStatus Status => _status;
    public Playlist Playlist { get; private set; } = new();

    /// <summary>From 0 to 1, as it is heard: 0 while muted.</summary>
    public float Volume
    {
        get => _gain;
        set => _gain = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    }

    public RepeatMode Repeat { get => _repeat; set => _repeat = value; }

    /// <summary>Plays every track once, in any order, before one comes again.</summary>
    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value)
                return;
            _shuffle = value;
            Do(NewRound);
        }
    }

    /// <summary>The state, position or track may be different; about four times a second while it plays.</summary>
    public event Action<PlayStatus>? Changed;
    public event Action<PlayStatus>? TrackChanged;
    public event Action<PlayStatus>? StateChanged;

    /// <summary>Another playlist, other tracks in it, or other <see cref="Failures"/>. On the worker.</summary>
    public event Action? ListChanged;

    /// <summary>The playlist came to its end.</summary>
    public event Action? Ended;

    /// <summary>A track can't be played, and why.</summary>
    public event Action<Track, string>? Failed;

    /// <summary>Why a track couldn't be played, for the list; asked on the worker or after <see cref="WhenIdle"/>.</summary>
    public IReadOnlyDictionary<Track, string> Failures { get; private set; } = new Dictionary<Track, string>();

    // ---- What can be asked ----

    /// <summary>Stops, and takes another playlist.</summary>
    public void Load(Playlist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        Playlist = playlist;
        Do(() =>
        {
            Close();
            _playlist.Changed -= OnPlaylistChanged;
            _playlist = playlist;
            playlist.Changed += OnPlaylistChanged;
            _failed.Clear();
            Failures = new Dictionary<Track, string>();
            NewRound();
            Tell(PlayStatus.Nothing);
            Raise(() => ListChanged?.Invoke());
        });
    }

    /// <summary>Goes on after a pause, or starts the current track, or the first.</summary>
    public void Play() => Do(() =>
    {
        if (_status.State == PlayState.Playing)
            return;
        if (_playing is { } playing && _status.State == PlayState.Paused)
        {
            if (Start(playing))
                Tell(_status with { State = PlayState.Playing, Error = null });
            return;
        }
        _failed.Clear(); // they may be there again
        Failures = new Dictionary<Track, string>();
        Raise(() => ListChanged?.Invoke());
        Go(_status.Track is { } track && _playlist.Tracks.Contains(track) ? track : Choose(-1, wraps: false));
    });

    public void PlayAt(int index) => Do(() =>
    {
        if (index >= 0 && index < _playlist.Count)
            Go(_playlist.Tracks[index]);
    });

    public void Pause() => Do(() =>
    {
        if (_status.State != PlayState.Playing || _playing is not { } playing)
            return;
        try { playing.Device?.Pause(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CloseDevice(playing); }
        Tell(_status with { State = PlayState.Paused, Position = playing.Audio.Position });
    });

    public void Stop() => Do(() => Halt(null));

    public void Next() => Do(() => Advance(asked: true));

    /// <summary>Back to the start of the track, or to the one before it: with shuffle, the one that was played before it.</summary>
    public void Previous() => Do(() =>
    {
        if (_status.Position > BackToStart)
        {
            SeekTo(TimeSpan.Zero);
            return;
        }
        var tracks = _playlist.Tracks;
        if (_shuffle)
        {
            while (_history.Count - 2 - _back >= 0)
            {
                _back++;
                var before = _history[_history.Count - 1 - _back];
                if (tracks.Contains(before) && !_failed.ContainsKey(before))
                {
                    Go(before, fromHistory: true);
                    return;
                }
            }
        }
        else
        {
            var index = _status.Index;
            for (var n = 1; n <= tracks.Count; n++)
            {
                var at = index - n;
                if (at < 0 && _repeat == RepeatMode.None)
                    break;
                var before = tracks[((at % tracks.Count) + tracks.Count) % tracks.Count];
                if (!_failed.ContainsKey(before) && before != _status.Track)
                {
                    Go(before);
                    return;
                }
            }
        }
        SeekTo(TimeSpan.Zero);
    });

    public void Seek(TimeSpan position) => Do(() => SeekTo(position));

    /// <summary>Done when everything asked before is done.</summary>
    public Task WhenIdle()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_work.Writer.TryWrite(done.SetResult))
            done.SetResult();
        return done.Task;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true; // what is still asked for is dropped
            _work.Writer.TryWrite(() => { });
            _work.Writer.TryComplete();
        }
        await _worker.ConfigureAwait(false);
    }

    // ---- The worker ----

    private void Do(Action work) => _work.Writer.TryWrite(() =>
    {
        if (!_disposed)
            work();
    });

    private async Task WorkAsync()
    {
        await foreach (var work in _work.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { work(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Halt("It can't be played: " + ex.Message); }
        }
        Close();
        _playlist.Changed -= OnPlaylistChanged;
    }

    private void NewRound()
    {
        _history.Clear();
        _round.Clear();
        _back = 0;
        if (_status.Track is { } track && _status.State != PlayState.Stopped)
        {
            _history.Add(track);
            _round.Add(track);
        }
    }

    private void Tell(PlayStatus status)
    {
        var before = _status;
        _status = status;
        Raise(() => Changed?.Invoke(status));
        if (status.Track != before.Track)
            Raise(() => TrackChanged?.Invoke(status));
        if (status.State != before.State)
            Raise(() => StateChanged?.Invoke(status));
    }

    private static void Raise(Action tell)
    {
        try { tell(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // a listener's mistake doesn't stop the music
    }

    /// <summary>Plays this track, or the first after it that can be played.</summary>
    private void Go(Track? track, bool fromHistory = false)
    {
        while (track is not null && !_disposed)
        {
            Close();
            if (!fromHistory)
            {
                _history.RemoveRange(_history.Count - _back, _back);
                _back = 0;
                if (_history.Count > Playlist.MaxTracks)
                    _history.RemoveAt(0);
                _history.Add(track);
            }
            _round.Add(track);
            var index = IndexOf(track);
            if (Open(track, out var error) is { } audio)
            {
                if (_failed.Remove(track))
                {
                    Failures = new Dictionary<Track, string>(_failed);
                    Raise(() => ListChanged?.Invoke());
                }
                var playing = _playing = new Playing(audio);
                var status = new PlayStatus(PlayState.Playing, track, index, track.Title ?? audio.Title ?? Path.GetFileNameWithoutExtension(track.Name), track.Artist ?? audio.Artist, TimeSpan.Zero, audio.Duration, null);
                if (_status.Track == track && _status.State == PlayState.Playing)
                    _status = _status with { Track = null }; // the same one again is a track of its own
                if (Start(playing, status))
                    Tell(status);
                return;
            }
            Fail(track, error);
            _status = _status with { Track = track, Index = index };
            (track, fromHistory) = (Choose(index, wraps: _repeat != RepeatMode.None), false);
        }
        End();
    }

    private AudioFile? Open(Track track, out string error)
    {
        try
        {
            error = track.Problem ?? "";
            if (error.Length > 0)
                return null;
            if (_find(track) is { IsFolder: false } file && file.TryOpenRead(out var stream))
                return AudioFile.Open(stream);
            error = "The file isn't there any more, or can't be read.";
        }
        catch (Exception ex) when (ex is AudioException or IOException or WorldFileException or UnauthorizedAccessException) { error = ex.Message; }
        return null;
    }

    private void Fail(Track track, string error)
    {
        _failed[track] = error;
        Failures = new Dictionary<Track, string>(_failed);
        _status = _status with { Error = $"{track.Name}: {error}" };
        Raise(() => ListChanged?.Invoke());
        Raise(() => Failed?.Invoke(track, error));
    }

    private int IndexOf(Track track)
    {
        var tracks = _playlist.Tracks;
        for (var i = 0; i < tracks.Count; i++)
            if (tracks[i] == track)
                return i;
        return -1;
    }

    /// <summary>What comes after this place; null at the end. Never one that failed.</summary>
    private Track? Choose(int index, bool wraps)
    {
        var tracks = _playlist.Tracks;
        if (_shuffle)
        {
            var left = tracks.Where(t => !_round.Contains(t) && !_failed.ContainsKey(t)).ToList();
            if (left.Count == 0 && wraps)
            {
                _round.Clear();
                left = [.. tracks.Where(t => !_failed.ContainsKey(t))];
                if (left.Count > 1)
                    left.RemoveAll(t => t == _status.Track);
            }
            return left.Count == 0 ? null : left[_random.Next(left.Count)];
        }
        return tracks.Skip(index + 1).Concat(wraps ? tracks.Take(index + 1) : []).FirstOrDefault(t => !_failed.ContainsKey(t));
    }

    private void Advance(bool asked)
    {
        if (!asked && _repeat == RepeatMode.One && _status.Track is { } same && !_failed.ContainsKey(same))
        {
            Go(same, fromHistory: true);
            return;
        }
        if (_shuffle && _back > 0)
        {
            _back--;
            var again = _history[_history.Count - 1 - _back];
            if (IndexOf(again) >= 0 && !_failed.ContainsKey(again))
            {
                Go(again, fromHistory: true);
                return;
            }
        }
        Go(Choose(_status.Index, wraps: _repeat != RepeatMode.None));
    }

    /// <summary>Nothing comes any more. The next Play starts from the beginning.</summary>
    private void End()
    {
        var error = _status.Error;
        Close();
        _round.Clear();
        Tell(PlayStatus.Nothing with { Error = error });
        Raise(() => Ended?.Invoke());
    }

    private void Halt(string? error)
    {
        Close();
        Tell(_status with { State = PlayState.Stopped, Position = TimeSpan.Zero, Error = error ?? _status.Error });
    }

    private void SeekTo(TimeSpan position)
    {
        if (_playing is not { } playing)
            return;
        try
        {
            TimeSpan now;
            bool restart;
            lock (playing.Lock)
            {
                playing.Audio.Seek(position);
                now = playing.Reported = playing.Audio.Position;
                restart = playing.AtEnd;
                playing.AtEnd = false;
            }
            if (restart) // the device got its last sample, and is about to finish
                CloseDevice(playing);
            if (_status.State == PlayState.Playing && playing.Device is null && !Start(playing))
                return;
            Tell(_status with { Position = now });
        }
        catch (AudioException ex) { Broken(playing, ex.Message); }
    }

    private void Broken(Playing playing, string error)
    {
        if (_playing != playing || _status.Track is not { } track)
            return;
        Close();
        Fail(track, error);
        Advance(asked: true);
    }

    /// <summary>Starts or goes on with the device. Without one it is a pause, not a fault of the track.</summary>
    private bool Start(Playing playing, PlayStatus? status = null)
    {
        try
        {
            if (playing.Device is null)
            {
                ISoundDevice? device = null;
                device = _output.Open(playing.Audio.SampleRate, playing.Audio.Channels, (buffer, offset, count) => Fill(playing, buffer.AsSpan(offset, count)),
                    end => Do(() => OnEnded(playing, device, end)));
                playing.Device = device;
            }
            playing.Device.Play();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CloseDevice(playing);
            Tell((status ?? _status) with { State = PlayState.Paused, Error = ex is AudioException ? ex.Message : "The sound device doesn't work." });
            return false;
        }
    }

    /// <summary>On the device's thread.</summary>
    private int Fill(Playing playing, Span<float> samples)
    {
        TimeSpan position;
        int read;
        lock (playing.Lock)
        {
            if (playing.Closed)
                return 0;
            try { read = playing.Audio.Read(samples); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                playing.Error = ex is AudioException ? ex.Message : AudioFile.Broken;
                read = 0;
            }
            playing.AtEnd = read == 0;
            position = playing.Audio.Position;
            if ((position - playing.Reported).Duration() < ReportEvery)
                position = TimeSpan.MinValue;
            else
                playing.Reported = position;
        }
        var gain = _gain;
        foreach (ref var sample in samples[..read])
            sample *= gain;
        if (position != TimeSpan.MinValue)
            Do(() =>
            {
                if (_playing != playing || _status.State != PlayState.Playing)
                    return;
                playing.Restarted = false;
                Tell(_status with { Position = position });
            });
        return read;
    }

    private void OnEnded(Playing playing, ISoundDevice? device, SoundEnd end)
    {
        if (_playing != playing || playing.Device != device)
            return;
        if (end == SoundEnd.Finished)
        {
            if (playing.Error is { } error)
                Broken(playing, error);
            else
                Advance(asked: false);
            return;
        }
        CloseDevice(playing);
        if (_status.State != PlayState.Playing)
            return; // it opens the new one when it goes on
        if (playing.Restarted) // again, and nothing was heard in between
        {
            Tell(_status with { State = PlayState.Paused, Error = "The sound device was lost." });
            return;
        }
        playing.Restarted = true;
        Start(playing);
    }

    private void OnPlaylistChanged() => Do(() =>
    {
        foreach (var gone in _failed.Keys.Except(_playlist.Tracks).ToList())
            _failed.Remove(gone);
        Failures = new Dictionary<Track, string>(_failed);
        Raise(() => ListChanged?.Invoke());
        if (_status.Track is not { } track)
            return;
        var index = IndexOf(track);
        if (index >= 0)
        {
            if (index != _status.Index)
                Tell(_status with { Index = index });
        }
        else if (_status.State == PlayState.Playing)
            Go(Choose(_status.Index - 1, wraps: _repeat != RepeatMode.None)); // what is in its place now
        else
        {
            Close();
            Tell(PlayStatus.Nothing);
        }
    });

    private static void CloseDevice(Playing playing)
    {
        var device = playing.Device;
        playing.Device = null;
        try { device?.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { } // it is gone either way
    }

    private void Close()
    {
        if (_playing is not { } playing)
            return;
        _playing = null;
        CloseDevice(playing);
        lock (playing.Lock)
        {
            playing.Closed = true;
            playing.Audio.Dispose();
        }
    }
}
