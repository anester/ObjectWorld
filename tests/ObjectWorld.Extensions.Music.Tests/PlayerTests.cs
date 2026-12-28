using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;
using Keys = ObjectWorld.Extensions.Music.PlayerType.Keys;

namespace ObjectWorld.Extensions.Music.Tests;

/// <summary>A world with one player in it, whose sound the test makes.</summary>
internal sealed class PlayerWorld : IAsyncDisposable
{
    private sealed class Events(List<string> log) : IObjectEventSink
    {
        public void Raise(ObjectId source, string slot, WorldValue? data = null) =>
            log.Add(data is MapValue map ? $"{slot} {string.Join(" ", map.Entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Value is StringValue s ? s.Value : e.Value.AsInt().ToString()))}" : slot);
    }

    private sealed class Screen(PlayerWorld owner) : IRenderContext
    {
        private CanvasMode _mode = CanvasMode.Interact;

        public WorldRuntime World => owner.World;

        public CanvasMode Mode
        {
            get => _mode;
            set
            {
                _mode = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
            }
        }

        public ObjectId? SelectedId { get; set; }
        public CommandResult Run(WorldCommand command) => World.Execute(command);
        public void ReportError(string message, ObjectId? objectId = null) => Assert.Fail(message);
        public void RaiseObjectEvent(ObjectId target, string slot, WorldValue? data = null) { }
        public event EventHandler<HostObjectEvent>? HostEventRaised { add { } remove { } }
        public Extensibility.Data.IDataSource? GetDataSource(ObjectId id) => null;
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly ManualDispatcher _dispatcher = new();
    private readonly ObjectRuntimeManager _runtimes;
    private readonly ExtensionServices _services;
    private readonly Screen _screen;
    private readonly bool _views;

    /// <param name="views">Whether the player is also shown; that needs a UI thread.</param>
    public PlayerWorld(bool views = false)
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.music", new MusicExtension(() => Output), typeof(MusicExtension).Assembly)]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        World = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        _services = new ExtensionServices(World.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => Trusted };
        _runtimes = new ObjectRuntimeManager(World, catalog, new Events(Log), _services);
        _screen = new Screen(this);
        _views = views;
        Id = World.Execute(new CreateObjectCommand(PlayerType.TypeKey, "Player")).ObjectId!.Value;
        Player = new MusicPlayerObject(World, Id);
        Runtime = World.GetRuntime<PlayerRuntime>(Id);
    }

    public FakeOutput Output { get; } = new();
    public WorldRuntime World { get; }
    public ObjectId Id { get; }
    public MusicPlayerObject Player { get; }
    public PlayerRuntime Runtime { get; }
    public List<string> Log { get; } = [];
    public bool Trusted { get; set; } = true;
    public void TrustChanged() => _services.RaiseTrustChanged();
    public CanvasMode Mode { set => _screen.Mode = value; }

    public PlayerView Show()
    {
        var view = new PlayerView(_screen, Id);
        view.Apply(World.GetSnapshot(Id));
        World.Changed += (_, change) =>
        {
            if (change.ObjectId == Id && !view.IsDisposed && World.TryGetSnapshot(Id) is { } now)
                view.Apply(now);
        };
        return view;
    }

    public FileId AddFile(string name, byte[] contents, FileId? parent = null) => World.Files.Entries.Values.FirstOrDefault(e => e.Name == name) is { } old
        ? Run(new WriteFileCommand(old.Id, Store(contents), DateTimeOffset.UnixEpoch), old.Id)
        : Run(new CreateFileCommand(parent, name, Store(contents), null, DateTimeOffset.UnixEpoch, FileId.New()), null);

    private ContentRef Store(byte[] contents) => World.Contents.Add(new MemoryStream(contents), long.MaxValue, default);

    private FileId Run(FileCommand command, FileId? id)
    {
        var result = World.Execute(command);
        Assert.True(result.Succeeded, result.Error);
        return id ?? ((CreateFileCommand)command).Id!.Value;
    }

    /// <summary>Songs of ten seconds in the root folder of the world.</summary>
    public Playlist Songs(params string[] names)
    {
        foreach (var name in names)
            AddFile(name, Tone.Wav(8000, 1, 10));
        return Playlist.Of([.. names.Select(n => World.FindFile("/" + n)!)]);
    }

    public void Set(string key, WorldValue value)
    {
        var result = World.Execute(new SetPropertyCommand(Id, key, value));
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>Lets this many seconds pass, until everything that came of it is done.</summary>
    public async Task<string> PassAsync(double seconds = 0)
    {
        Settle();
        await Output.PlayAsync(Runtime.Engine, seconds);
        await Runtime.Engine.WhenIdle();
        Settle();
        return $"{(Player.Playing ? "Playing" : "Quiet")} {Player.Title} {Player.Position:0}/{Player.Duration:0} {Player.Index}";
    }

    private void Settle()
    {
        _dispatcher.RunPending();
        if (_views)
        {
            Dispatcher.UIThread.RunJobs();
            _dispatcher.RunPending();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    public async ValueTask DisposeAsync()
    {
        World.Close();
        Assert.True(await _runtimes.ShutdownAsync());
        Assert.False(Output.IsOpen);
    }
}

/// <summary>Spec 43 §5: the control, its script handle, and who may start it.</summary>
public sealed class PlayerTests
{
    [AvaloniaFact]
    public async Task Tracks_added_before_anything_was_loaded_play()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        var songs = w.Songs("a.wav", "b.wav");
        w.Player.Playlist.Insert(0, songs.Tracks[1]);
        w.Player.Play();
        Assert.Equal("Playing b 2/10 0", await w.PassAsync(2));
        w.Player.Playlist.Insert(0, songs.Tracks[0]);
        Assert.Equal("Playing b 3/10 1", await w.PassAsync(1));
        w.Player.Playlist.Clear();
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(1));
    }

    [AvaloniaFact]
    public async Task A_script_plays_a_playlist_and_the_properties_tell()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        w.Player.Load(w.Songs("a.wav", "b.wav"));
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(1));
        w.Player.Play();
        Assert.Equal("Playing a 2/10 0", await w.PassAsync(2));
        w.Player.Seek(8);
        w.Player.Pause();
        Assert.Equal("Quiet a 8/10 0", await w.PassAsync(1));
        w.Player.Next();
        Assert.Equal("Playing b 1/10 1", await w.PassAsync(1));
        w.Player.PlayAt(0);
        Assert.Throws<ArgumentOutOfRangeException>(() => w.Player.PlayAt(2));
        w.Player.Stop();
        await w.PassAsync();
        Assert.Equal(["TrackChanged  0 a", "StateChanged playing", "StateChanged paused", "TrackChanged  1 b", "StateChanged playing", "TrackChanged  0 a", "StateChanged stopped"], w.Log);
        Assert.Same(w.Player.Playlist, w.Runtime.Engine.Playlist);
    }

    [AvaloniaFact]
    public async Task The_end_and_what_fails_are_told()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        var list = w.Songs("a.wav");
        w.AddFile("bad.mp3", "nothing"u8.ToArray());
        list.Insert(0, w.World.FindFile("/bad.mp3")!);
        w.Player.Load(list);
        w.Player.Play();
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(11));
        Assert.Contains(w.Log, l => l.StartsWith("Failed", StringComparison.Ordinal) && l.EndsWith(" 0 bad.mp3", StringComparison.Ordinal));
        Assert.Equal("Ended", w.Log[^1]);
    }

    [AvaloniaFact]
    public async Task Settings_reach_the_sound()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        w.Player.Load(w.Songs("a.wav"));
        (w.Player.Volume, w.Player.Repeat, w.Player.Shuffle) = (50, "one", true);
        w.Player.Play();
        Assert.Equal("Playing a 1/10 0", await w.PassAsync(11.1));
        Assert.InRange(w.Output.Loudest, 0.2f, 0.3f);
        (w.Player.Muted, w.Output.Loudest) = (true, 0);
        await w.PassAsync(1);
        Assert.Equal(0, w.Output.Loudest);
        Assert.ThrowsAny<Exception>(() => w.Player.Volume = 101);
        Assert.ThrowsAny<Exception>(() => w.Player.Repeat = "some");
    }

    [AvaloniaFact]
    public async Task A_script_starts_nothing_in_design_mode_or_an_untrusted_world_but_the_users_click_does()
    {
        await using var w = new PlayerWorld();
        w.Player.Load(w.Songs("a.wav"));
        w.Runtime.Show(this, live: false);
        foreach (var play in new Action[] { w.Player.Play, w.Player.Next, w.Player.Previous, () => w.Player.PlayAt(0) })
            Assert.Equal(PlayerRuntime.NotNow, Assert.Throws<InvalidOperationException>(play).Message);
        w.Trusted = false;
        w.TrustChanged();
        w.Runtime.Show(this, live: true);
        Assert.Throws<InvalidOperationException>(w.Player.Play);
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(1));
        Assert.Equal(0, w.Output.Opened);

        w.Runtime.Engine.Play(); // the button
        w.TrustChanged();
        Assert.Equal("Playing a 1/10 0", await w.PassAsync(1));
        w.Trusted = true;
        w.TrustChanged();
        Assert.Equal("Playing a 2/10 0", await w.PassAsync(1));
        w.Trusted = false; // safe mode
        w.TrustChanged();
        Assert.Equal("Quiet a 2/10 0", await w.PassAsync(1));
    }

    [AvaloniaFact]
    public async Task What_a_script_asks_before_the_control_is_there_waits_for_it()
    {
        await using var w = new PlayerWorld();
        w.Player.Load(w.Songs("a.wav"));
        w.Player.Play();
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(1));
        w.Runtime.Show(this, live: true);
        Assert.Equal("Playing a 1/10 0", await w.PassAsync(1));

        await using var design = new PlayerWorld();
        design.Player.Load(design.Songs("a.wav"));
        design.Player.Play();
        design.Runtime.Show(this, live: false); // opened in design mode: dropped, not kept for later
        design.Runtime.Show(this, live: true);
        Assert.Equal("Quiet  0/0 -1", await design.PassAsync(1));
    }

    [AvaloniaFact]
    public async Task Design_mode_and_closing_the_control_pause()
    {
        await using var w = new PlayerWorld();
        w.Player.Load(w.Songs("a.wav"));
        w.Runtime.Show(this, live: true);
        w.Player.Play();
        await w.PassAsync(1);
        w.Runtime.Show(this, live: false);
        Assert.Equal("Quiet a 1/10 0", await w.PassAsync(1));
        var other = new object();
        w.Runtime.Show(other, live: true);
        w.Player.Play();
        w.Runtime.Hide(this); // the old one, late
        Assert.Equal("Playing a 2/10 0", await w.PassAsync(1));
        w.Runtime.Hide(other);
        Assert.Equal("Quiet a 2/10 0", await w.PassAsync(1));
        Assert.Throws<InvalidOperationException>(w.Player.Play);
    }

    [AvaloniaFact]
    public async Task Deleting_the_player_lets_go()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        w.Player.Load(w.Songs("a.wav"));
        w.Player.Play();
        await w.PassAsync(1);
        Assert.True(w.Output.IsOpen);
        w.World.Execute(new DeleteCommand(w.Id));
        await w.Runtime.Engine.DisposeAsync(); // done when the worker is
        Assert.False(w.Output.IsOpen);
    }

    [AvaloniaFact]
    public async Task A_playlist_file_is_played_and_what_changes_in_it_too()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        w.Songs("a.wav", "b.wav", "c.wav");
        var file = w.AddFile("mine.m3u8", "#EXTM3U\n/a.wav\n/b.wav\n"u8.ToArray());
        w.Set(Keys.Playlist, WorldValue.Of(new FileReference(file).ToString()));
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync(1)); // it doesn't start by itself
        w.Player.Play();
        Assert.Equal("Playing a 1/10 0", await w.PassAsync(1));
        w.AddFile("mine.m3u8", "#EXTM3U\n/c.wav\n/a.wav\nhttps://example.com/x.mp3\n"u8.ToArray());
        Assert.Equal("Playing a 2/10 1", await w.PassAsync(1)); // goes on
        w.Player.Previous();
        Assert.Equal("Playing c 0/10 0", await w.PassAsync());
        w.World.Execute(new DeleteFileCommand(file, DateTimeOffset.UnixEpoch));
        await w.PassAsync();
        Assert.Equal("The playlist file is missing.", w.Player.LastError);
        w.World.Execute(new RestoreFileCommand(file, DateTimeOffset.UnixEpoch));
        await w.PassAsync();
        Assert.Equal("", w.Player.LastError);
        w.Set(Keys.Playlist, WorldValue.Of(""));
        Assert.Equal("Quiet  0/0 -1", await w.PassAsync());
        Assert.Equal(0, w.Player.Playlist.Count);
    }

    [AvaloniaFact]
    public async Task What_a_script_loads_is_not_saved_and_no_file_change_takes_it_away()
    {
        await using var w = new PlayerWorld();
        w.Runtime.Show(this, live: true);
        w.Songs("a.wav", "b.wav");
        w.Set(Keys.Playlist, WorldValue.Of(new FileReference(w.AddFile("mine.m3u8", "/a.wav\n"u8.ToArray())).ToString()));
        await w.PassAsync();
        var mounted = FakeItem.Mounted("secret song.wav", Tone.Wav(8000, 1, 10));
        w.World.MountedFiles = r => r == mounted.Reference ? mounted : null;
        w.Player.Load(Playlist.Of(mounted));
        w.Player.Play();
        Assert.Equal("Playing secret song 1/10 0", await w.PassAsync(1));
        w.AddFile("mine.m3u8", "/b.wav\n"u8.ToArray());
        Assert.Equal("Playing secret song 2/10 0", await w.PassAsync(1));

        var type = PlayerType.Definition;
        foreach (var (key, value) in w.World.GetSnapshot(w.Id).Properties)
            if (type.Properties[key].Persisted)
                Assert.DoesNotContain("secret", value is StringValue s ? s.Value : "");
        Assert.False(w.World.Execute(new SetPropertyCommand(w.Id, Keys.Playlist, WorldValue.Of(mounted.Reference))).Succeeded);
    }

    // ---- The control ----

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name)
        ?? throw new InvalidOperationException($"No '{name}'. There are: {string.Join(", ", root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).Select(c => AutomationProperties.GetName(c)))}");

    private static void Click(Control root, string name)
    {
        var button = Named<Button>(root, name);
        Assert.True(button.IsEffectivelyEnabled, name + " is disabled.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Press(Control on, Key key) => on.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = on });

    [AvaloniaFact]
    public async Task The_buttons_and_keys_do_what_they_say()
    {
        await using var w = new PlayerWorld(views: true);
        var view = w.Show();
        var window = new Window { Content = view, Width = 500, Height = 400 };
        window.Show();
        try
        {
            await w.PassAsync();
            Assert.Equal("No playlist", view.Player.TitleText);
            Assert.False(Named<Button>(view, "Play").IsEnabled);
            w.Player.Load(w.Songs("a.wav", "b.wav", "c.wav"));
            await w.PassAsync();
            Assert.Equal("3 tracks", view.Player.TitleText);
            Click(view, "Play");
            Assert.Equal("Playing a 1/10 0", await w.PassAsync(1.3));
            Assert.Equal(("a", "0:01 / 0:10"), (view.Player.TitleText, view.Player.TimeText));
            Click(view, "Next");
            await w.PassAsync();
            Assert.Equal("▶ b", view.Player.List.Items.Cast<PlayerControl.Row>().Single(r => r.IsCurrent).Text);
            Press(view.Player.Root, Key.Space);
            Assert.Equal("Quiet b 0/10 1", await w.PassAsync(1));
            Press(view.Player.Root, Key.Right);
            Assert.Equal("Quiet b 5/10 1", await w.PassAsync());
            Press(Named<Slider>(view, "Position"), Key.Left);
            Assert.Equal("Quiet b 0/10 1", await w.PassAsync());
            Named<Slider>(view, "Position").Value = 7;
            Assert.Equal("Quiet b 7/10 1", await w.PassAsync());
            view.Player.List.SelectedIndex = 2;
            Press(view.Player.List, Key.Enter);
            Assert.Equal("Playing c 0/10 2", await w.PassAsync());

            Click(view, "Shuffle: off");
            Click(view, "Repeat: off");
            await w.PassAsync();
            Click(view, "Repeat: all");
            Click(view, "Mute");
            await w.PassAsync();
            Assert.Equal((true, "one", true), (w.Player.Shuffle, w.Player.Repeat, w.Player.Muted));
            Named<Slider>(view, "Volume").Value = 30;
            await w.PassAsync();
            Assert.Equal((30.0, false), (w.Player.Volume, w.Player.Muted));
            Named<Button>(view, "Repeat: one track");
            Click(view, "Stop");
            Assert.Equal("Quiet c 0/10 2", await w.PassAsync());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task What_fails_is_marked_in_the_list()
    {
        await using var w = new PlayerWorld(views: true);
        var view = w.Show();
        w.AddFile("bad.mp3", "nothing"u8.ToArray());
        w.Player.Load(Playlist.Of(w.World.FindFile("/bad.mp3")!));
        w.Player.Play();
        await w.PassAsync();
        var row = Assert.Single(view.Player.List.Items.Cast<PlayerControl.Row>());
        Assert.Equal("⚠ bad", row.Text);
        Assert.NotNull(row.Tip);
        Assert.Contains("bad.mp3", view.Player.ErrorText);
    }

    [AvaloniaFact]
    public async Task Compact_the_list_and_the_controls_can_be_turned_off_and_the_mode_counts()
    {
        await using var w = new PlayerWorld(views: true);
        var view = w.Show();
        var window = new Window { Content = view, Width = 700, Height = 400 };
        window.Show();
        try
        {
            w.Player.Load(w.Songs("a.wav"));
            await w.PassAsync();
            Assert.True(view.Player.List.IsEffectivelyVisible);
            w.Player.ShowPlaylist = false;
            await w.PassAsync();
            Assert.Null(view.Player.List.GetVisualParent());
            (w.Player.ShowPlaylist, w.Player.Compact) = (true, true);
            await w.PassAsync();
            Assert.Null(view.Player.List.GetVisualParent());
            Click(view, "Play");
            Assert.Equal("Playing a 1/10 0", await w.PassAsync(1));
            w.Player.ShowControls = false;
            await w.PassAsync();
            Assert.False(view.Player.IsEffectivelyVisible);
            Assert.Equal("Playing a 2/10 0", await w.PassAsync(1)); // the author's own buttons go on with it
            w.Mode = CanvasMode.Design;
            Assert.Equal("Quiet a 2/10 0", await w.PassAsync(1));
            Assert.Throws<InvalidOperationException>(w.Player.Play);
            w.Mode = CanvasMode.Interact;
            w.Player.Play();
            Assert.Equal("Playing a 3/10 0", await w.PassAsync(1));
            view.Dispose();
            Assert.Equal("Quiet a 3/10 0", await w.PassAsync(1));
        }
        finally { window.Close(); }
    }

    [Fact]
    public void Time_is_written_as_people_do()
    {
        Assert.Equal("0:05", PlayerControl.Format(TimeSpan.FromSeconds(5.9)));
        Assert.Equal("1:01:01", PlayerControl.Format(TimeSpan.FromSeconds(3661)));
    }
}
