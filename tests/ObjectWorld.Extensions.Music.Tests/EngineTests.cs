using ObjectWorld.Core.Files;
using ObjectWorld.Extensions.Music.Playback;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>Spec 43 §4, with a device whose time the test makes.</summary>
public sealed class EngineTests : IAsyncLifetime
{
    private sealed class Watched(byte[] bytes, Action closed) : MemoryStream(bytes, writable: false)
    {
        private bool _closed;

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
                closed();
            _closed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class Song(EngineTests test, string path) : IFileItem
    {
        public string Name => path[1..];
        public bool IsFolder => false;
        public bool IsMounted => false;
        public string Reference => path;
        public IReadOnlyList<IFileItem> List() => [];

        public bool TryOpenRead([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Stream? stream)
        {
            stream = null;
            if (!test._files.TryGetValue(path, out var bytes))
                return false;
            Interlocked.Increment(ref test._open);
            stream = new Watched(bytes, () => Interlocked.Decrement(ref test._open));
            return true;
        }
    }

    private static readonly byte[] TenSeconds = Tone.Wav(8000, 1, 10);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly FakeOutput _output = new();
    private readonly MusicEngine _engine;
    private readonly List<string> _log = [];
    private int _open;

    public EngineTests()
    {
        _engine = new MusicEngine(_output, t => new Song(this, t.Reference), new Random(43));
        _engine.TrackChanged += s => _log.Add(s.Track?.Name ?? "-");
        _engine.StateChanged += s => _log.Add(s.State.ToString());
        _engine.Ended += () => _log.Add("Ended");
        _engine.Failed += (t, _) => _log.Add($"Failed {t.Name}");
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        Assert.Equal(0, _open); // it always lets go
        Assert.False(_output.IsOpen);
    }

    private Playlist Load(params string[] names)
    {
        foreach (var name in names)
            _files.TryAdd("/" + name, name.StartsWith("bad", StringComparison.Ordinal) ? "No audio at all."u8.ToArray() : TenSeconds);
        var list = Playlist.Of([.. names.Select(n => new Song(this, "/" + n))]);
        _engine.Load(list);
        return list;
    }

    private async Task<string> Now(double seconds = 0)
    {
        await _output.PlayAsync(_engine, seconds);
        await _engine.WhenIdle();
        var s = _engine.Status;
        return $"{s.State} {s.Track?.Name ?? "-"} {s.Position.TotalSeconds:0}";
    }

    private async Task<string> Log()
    {
        await _engine.WhenIdle();
        var log = string.Join(",", _log);
        _log.Clear();
        return log;
    }

    [Fact]
    public async Task It_plays_to_the_end_and_lets_go()
    {
        Load("a", "b");
        Assert.Equal("Stopped - 0", await Now(1)); // nothing by itself
        Assert.Equal(0, _output.Opened);
        _engine.Play();
        Assert.Equal("Playing a 4", await Now(4));
        Assert.Equal(TimeSpan.FromSeconds(10), _engine.Status.Duration);
        Assert.Equal("Playing b 2", await Now(8.1));
        Assert.Equal("Stopped - 0", await Now(9));
        Assert.Equal("a,Playing,b,-,Stopped,Ended", await Log());
        Assert.Equal(0, _open);
        _engine.Play();
        Assert.Equal("Playing a 1", await Now(1)); // from the beginning
    }

    [Fact]
    public async Task Pause_seek_stop_next_and_previous()
    {
        Load("a", "b", "c");
        _engine.Play();
        await Now(2);
        _engine.Pause();
        Assert.Equal("Paused a 2", await Now(5));
        _engine.Seek(TimeSpan.FromSeconds(7));
        Assert.Equal("Paused a 7", await Now());
        _engine.Play();
        Assert.Equal("Playing a 8", await Now(1));
        _engine.Previous(); // more than three seconds in
        Assert.Equal("Playing a 0", await Now());
        _engine.Next();
        Assert.Equal("Playing b 2", await Now(2));
        _engine.Previous();
        Assert.Equal("Playing a 0", await Now());
        _engine.Previous(); // there is none before it
        Assert.Equal("Playing a 0", await Now());
        _engine.PlayAt(2);
        _engine.PlayAt(9);
        Assert.Equal("Playing c 1", await Now(1));
        _engine.Seek(TimeSpan.FromHours(1));
        Assert.Equal("Stopped - 0", await Now(0.1));
        _engine.PlayAt(1);
        _engine.Stop();
        Assert.Equal("Stopped b 0", await Now(1));
        Assert.Equal(0, _open);
        _engine.Play();
        Assert.Equal("Playing b 1", await Now(1));
        _engine.Next();
        _engine.Next();
        Assert.Equal("Stopped - 0", await Now());
    }

    [Fact]
    public async Task Seeking_back_after_the_last_sample_was_read_goes_on()
    {
        Load("a");
        _engine.Play();
        await Now(10); // the next read says it is the end
        await _output.PlayAsync(_engine, 0);
        _engine.Seek(TimeSpan.FromSeconds(5));
        Assert.Equal("Playing a 6", await Now(1));
    }

    [Fact]
    public async Task Volume_is_what_is_heard()
    {
        Load("a");
        _engine.Play();
        await Now(1);
        Assert.InRange(_output.Loudest, 0.45f, 0.55f);
        (_engine.Volume, _output.Loudest) = (0.5f, 0);
        await Now(1);
        Assert.InRange(_output.Loudest, 0.2f, 0.3f);
        (_engine.Volume, _output.Loudest) = (0, 0);
        await Now(1);
        Assert.Equal(0, _output.Loudest);
        _engine.Volume = 7;
        Assert.Equal(1, _engine.Volume);
        _engine.Volume = float.NaN;
        Assert.Equal(0, _engine.Volume);
    }

    [Fact]
    public async Task Repeat_one_and_all()
    {
        Load("a", "b");
        _engine.Repeat = RepeatMode.One;
        _engine.Play();
        Assert.Equal("Playing a 1", await Now(11.1));
        Assert.Equal("a,Playing,a", await Log());
        _engine.Next(); // the user still gets on
        Assert.Equal("Playing b 0", await Now());
        _engine.Repeat = RepeatMode.All;
        Assert.Equal("Playing a 1", await Now(11.1));
        _engine.Previous();
        Assert.Equal("Playing b 0", await Now());
    }

    [Fact]
    public async Task Shuffle_plays_each_once_and_Previous_follows_what_was_played()
    {
        var names = Enumerable.Range(0, 12).Select(i => $"s{i:00}").ToArray();
        Load(names);
        _engine.Shuffle = true;
        _engine.Play();
        await _engine.WhenIdle();
        for (var i = 1; i < names.Length; i++)
            _engine.Next();
        var played = (await Log()).Split(',').Where(e => e[0] == 's').ToArray();
        Assert.Equal(names, played.Order());
        Assert.NotEqual(names, played);
        _engine.Previous();
        _engine.Previous();
        _engine.Next();
        Assert.Equal($"{played[^2]},{played[^3]},{played[^2]}", await Log());
        _engine.Next();
        _engine.Next(); // all were played
        Assert.EndsWith("Ended", await Log());

        _engine.Repeat = RepeatMode.All;
        _engine.Play();
        for (var i = 1; i < 24; i++)
            _engine.Next();
        played = [.. (await Log()).Split(',').Where(e => e[0] == 's')];
        Assert.Equal(names, played[..12].Order());
        Assert.Equal(names, played[12..].Order());
        Assert.NotEqual(played[11], played[12]);
    }

    [Fact]
    public async Task The_playlist_can_change_while_it_plays()
    {
        var list = Load("a", "b", "c");
        _engine.Play();
        await Now(1);
        list.Move(0, 2);
        Assert.Equal("Playing a 1", await Now());
        Assert.Equal(2, _engine.Status.Index);
        list.Move(2, 0);
        list.RemoveAt(1);
        Assert.Equal("Playing c 0", await Now(9.1)); // what comes next is another one
        list.Insert(0, new Song(this, "/b"));
        await _engine.WhenIdle();
        list.RemoveAt(2);
        Assert.Equal("Stopped - 0", await Now()); // the last one was taken out while it played
        _engine.PlayAt(0);
        await Now(1);
        list.RemoveAt(0);
        Assert.Equal("Playing a 0", await Now()); // on to the one that is in its place
        _engine.Pause();
        list.Clear();
        Assert.Equal("Stopped - 0", await Now());
        Assert.Equal(0, _open);
        _engine.Load(new Playlist());
        list.Add(new Song(this, "/a")); // no longer its own
        _engine.Play();
        Assert.Equal("Stopped - 0", await Now());
    }

    [Theory]
    [InlineData(RepeatMode.None)]
    [InlineData(RepeatMode.One)]
    [InlineData(RepeatMode.All)]
    public async Task What_cant_be_played_is_skipped_and_when_nothing_can_it_stops(RepeatMode repeat)
    {
        Load("bad1", "a", "bad2");
        _engine.Repeat = repeat;
        _engine.Play();
        Assert.Equal("Playing a 0", await Now());
        Assert.Contains("isn't audio", _engine.Failures.Single().Value);
        _engine.PlayAt(2);
        Assert.Equal(repeat == RepeatMode.None ? "Stopped - 0" : "Playing a 0", await Now());

        var list = Load("bad1", "bad2", "gone");
        list.Insert(0, new Track("https://example.com/a.mp3", "a.mp3", null, null, mounted: false));
        _files.Remove("/gone");
        await Log();
        foreach (var shuffle in new[] { false, true })
        {
            _engine.Shuffle = shuffle;
            _engine.Play();
            Assert.Equal("Stopped - 0", await Now());
            Assert.Equal(4, _engine.Failures.Count);
            var log = await Log();
            Assert.EndsWith("Ended", log);
            Assert.Equal(4, log.Split(',').Count(e => e.StartsWith("Failed", StringComparison.Ordinal)));
            Assert.NotNull(_engine.Status.Error);
        }
    }

    [Fact]
    public async Task A_device_that_changes_is_followed_and_one_that_is_lost_pauses()
    {
        Load("a");
        _output.IsMissing = true;
        _engine.Play();
        Assert.Equal("Paused a 0", await Now(1));
        Assert.Contains("no sound device", _engine.Status.Error);
        Assert.Empty(_engine.Failures); // it isn't the track's fault
        _output.IsMissing = false;
        _engine.Play();
        Assert.Equal("Playing a 2", await Now(2));
        Assert.Null(_engine.Status.Error);

        await _output.EndAsync(_engine, SoundEnd.Changed);
        Assert.Equal("Playing a 3", await Now(1));
        await _output.EndAsync(_engine, SoundEnd.Lost); // there is another
        await _output.EndAsync(_engine, SoundEnd.Lost); // which doesn't play either
        Assert.Equal("Paused a 3", await Now(1));
        Assert.Contains("lost", _engine.Status.Error);
        _engine.Play();
        Assert.Equal("Playing a 4", await Now(1));
        _output.IsMissing = true;
        await _output.EndAsync(_engine, SoundEnd.Lost);
        Assert.Equal("Paused a 4", await Now(1));
    }

    [Fact]
    public async Task A_listener_that_throws_doesnt_stop_it_and_after_the_end_nothing_happens()
    {
        Load("a");
        _engine.Changed += _ => throw new InvalidOperationException("Mine.");
        _engine.Play();
        Assert.Equal("Playing a 1", await Now(1));
        await _engine.DisposeAsync();
        Assert.Equal(0, _open);
        _engine.Play();
        await _engine.WhenIdle();
        Assert.False(_output.IsOpen);
        await _engine.DisposeAsync();
    }
}
