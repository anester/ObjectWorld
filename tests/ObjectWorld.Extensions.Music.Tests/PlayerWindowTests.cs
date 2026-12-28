using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>Spec 43 §6: the player for files opened from a list, which has no world.</summary>
public sealed class PlayerWindowTests
{
    private readonly FakeOutput _output = new();

    private async Task<string> PassAsync(PlayerWindowView view, double seconds)
    {
        await _output.PlayAsync(view.Engine, seconds);
        Dispatcher.UIThread.RunJobs();
        var status = view.Engine.Status;
        return $"{status.State} {((PlayerControl)view.Control).TitleText} {status.Position.TotalSeconds:0}";
    }

    [AvaloniaFact]
    public async Task It_plays_what_is_opened_and_the_next_files_instead()
    {
        var song = Tone.Wav(8000, 1, 10);
        var kept = new PlayerSettings(Volume: 0);
        var view = new PlayerWindowView(_output, kept, s => kept = s);
        view.Show([FakeItem.Mounted("a.wav", song)]);
        Assert.Equal("Playing a 1", await PassAsync(view, 1));
        Assert.Equal(0, _output.Loudest);
        view.Show([new FakeItem("/b.wav", song), new FakeItem("/gone.wav"), new FakeItem("/c.wav", song)]);
        Assert.Equal("Playing b 1", await PassAsync(view, 1));
        Assert.Equal("Playing c 1", await PassAsync(view, 10.1));
        view.Engine.Next();
        Assert.Equal("Stopped 3 tracks 0", await PassAsync(view, 1));

        view.Engine.PlayAt(0);
        await PassAsync(view, 1);
        view.Dispose();
        await view.Engine.DisposeAsync();
        Assert.False(_output.IsOpen);
    }

    [Fact]
    public void Many_files_are_a_playlist_at_once()
    {
        Assert.Equal(Playlist.MaxTracks, Playlist.Of([.. Enumerable.Range(0, Playlist.MaxTracks).Select(i => new FakeItem($"/{i}.mp3"))]).Count);
        Assert.Throws<InvalidOperationException>(() => Playlist.Of([.. Enumerable.Range(0, Playlist.MaxTracks + 1).Select(i => new FakeItem($"/{i}.mp3"))]));
    }
}
