using System.Diagnostics.CodeAnalysis;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensions.Music.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace ObjectWorld.Extensions.Music.Tests;

public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>A file or folder that is made up.</summary>
internal sealed record FakeItem(string Reference, byte[]? Contents = null, bool IsMounted = false, params IFileItem[] Items) : IFileItem
{
    public string Name { get; init; } = Reference[(Reference.LastIndexOf('/') + 1)..];
    public bool IsFolder => Items.Length > 0;
    public IReadOnlyList<IFileItem> List() => Items;

    public bool TryOpenRead([NotNullWhen(true)] out Stream? stream)
    {
        stream = Contents is null ? null : new MemoryStream(Contents, writable: false);
        return stream is not null;
    }

    public static FakeItem Mounted(string name, byte[]? contents = null) => new(MountReference.Write(new Guid(43, 0, 0, new byte[8]), "Music", name), contents, true) { Name = name };
}

/// <summary>Spec 43 §3: the only thing the player takes.</summary>
public sealed class PlaylistTests
{
    private static string Names(Playlist list) => string.Join(",", list.Tracks.Select(t => t.Name));

    [Fact]
    public void Tracks_are_added_moved_and_removed_and_each_change_is_told()
    {
        var list = Playlist.Of(new FakeItem("/a.mp3"), new FakeItem("/b.mp3"));
        var changes = 0;
        list.Changed += () => changes++;
        var before = list.Tracks;
        list.Insert(0, new FakeItem("/c.mp3"));
        var again = list.Add(new FakeItem("/a.mp3"));
        Assert.Equal("c.mp3,a.mp3,b.mp3,a.mp3", Names(list));
        list.Move(0, 2);
        Assert.Equal("a.mp3,b.mp3,c.mp3,a.mp3", Names(list));
        Assert.True(list.Remove(again)); // that one, not the other with the same file
        Assert.False(list.Remove(again));
        Assert.Equal("a.mp3,b.mp3,c.mp3", Names(list));
        list.RemoveAt(1);
        Assert.Equal("a.mp3,c.mp3", Names(list));
        Assert.Equal(6, changes);
        Assert.Equal(2, before.Count);
        Assert.ThrowsAny<ArgumentException>(() => list.Move(0, 2));
        Assert.ThrowsAny<ArgumentException>(() => list.RemoveAt(5));
        list.Clear();
        Assert.Equal(0, list.Count);
    }

    [Fact]
    public void A_folder_gives_its_audio_files_by_name_and_is_no_track()
    {
        var folder = new FakeItem("/Music", null, false, new FakeItem("/Music/b.MP3"), new FakeItem("/Music/cover.png"), new FakeItem("/Music/a.flac"), new FakeItem("/Music/Sub", null, false, new FakeItem("/Music/Sub/x.mp3")));
        Assert.Equal("a.flac,b.MP3", Names(Playlist.FromFolder(folder)));
        Assert.Throws<ArgumentException>(() => Playlist.Of(folder));
        Assert.Throws<ArgumentException>(() => Playlist.FromFolder(new FakeItem("/a.mp3")));
    }

    [Fact]
    public void Text_brings_everything_back()
    {
        var list = new Playlist();
        list.Add(new FakeItem("/Music/Ärger, und so.mp3"), "One, two", "A – B");
        list.Add(new FakeItem("/Music/#1.mp3"));
        list.Add(FakeItem.Mounted("Far away.ogg"), artist: "Someone");
        list.Add(new FakeItem("/x.mp3"), "Two\nlines\n/evil.mp3");
        foreach (var text in new[] { list.ToText(), list.ToText().Replace("\n", "\r\n") })
        {
            var back = Playlist.Parse(text);
            Assert.Equal(list.Tracks.Select(t => (t.Reference, t.Name, t.Title, t.Artist, t.IsMounted)), back.Tracks.Select(t => (t.Reference, t.Name, t.Title, t.Artist, t.IsMounted)));
            Assert.All(back.Tracks, t => Assert.Null(t.Problem));
        }
        Assert.Equal(0, Playlist.Parse("").Count);
    }

    [Fact]
    public void Other_playlists_are_read_and_what_isnt_in_the_world_can_never_be_played()
    {
        var list = Playlist.Parse("\uFEFF#EXTM3U\n#EXTINF:123,Some one - Song\n/Music/a.mp3\n\n#EXT-X-OTHER\nhttps://example.com/a.mp3\nC:\\Music\\a.mp3\n\\\\server\\share\\a.mp3\n../a.mp3\n/../a.mp3\n//server/a.mp3\nfile:///C:/a.mp3\n");
        Assert.Equal("Some one - Song", list.Tracks[0].Title);
        Assert.Null(list.Tracks[0].Problem);
        Assert.Equal(8, list.Count);
        Assert.All(list.Tracks.Skip(1), t => Assert.NotNull(t.Problem));
        Assert.Contains("web address", list.Tracks[1].Problem);
    }

    [Fact]
    public void A_file_of_the_world_never_gets_a_mounted_track()
    {
        var mounted = Playlist.Of(FakeItem.Mounted("Far.ogg"));
        Assert.Contains("copy it into the world", Assert.Throws<InvalidOperationException>(mounted.ToFileText).Message);
        var file = Playlist.ParseFile(mounted.ToText()); // written by hand, or by a script
        Assert.NotNull(Assert.Single(file.Tracks).Problem);
        Assert.False(file.Tracks[0].IsMounted);
    }

    [Fact]
    public void There_is_a_limit()
    {
        var many = string.Concat(Enumerable.Repeat("/a.mp3\n", Playlist.MaxTracks));
        var list = Playlist.Parse(many);
        Assert.Throws<InvalidOperationException>(() => list.Add(new FakeItem("/b.mp3")));
        Assert.Equal(Playlist.MaxTracks, list.Count);
        Assert.Throws<FormatException>(() => Playlist.Parse(many + "/b.mp3"));
    }

    private sealed class FakeFile(string text) : IFileContext
    {
        public string Text { get; private set; } = text;
        public string? Refuses { get; set; }
        public string Name => "Mine.m3u8";
        public string? TypeId => "music.playlist";
        public long Size => Text.Length;
        public bool IsReadOnly { get; init; }
        public Stream OpenRead() => new MemoryStream(Encoding.UTF8.GetBytes(Text));
        public event EventHandler? Changed;

        public bool Save(byte[] contents, out string? error)
        {
            error = Refuses;
            if (error is not null)
                return false;
            Text = Encoding.UTF8.GetString(contents);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }
    }

    private static void Click(PlaylistEditor editor, string text)
    {
        var button = editor.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == text);
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [AvaloniaFact]
    public void The_editor_adds_removes_and_reorders_and_refuses_what_isnt_in_the_world()
    {
        var file = new FakeFile("#EXTM3U\n/a.mp3\nhttp://example.com/x.mp3\n");
        using var editor = new PlaylistEditor(file);
        var window = new Window { Content = editor };
        window.Show();
        Assert.Equal(2, editor.List.ItemCount);

        editor.Add("/b.mp3");
        Assert.Null(editor.Message);
        Assert.Equal("#EXTM3U\n/a.mp3\nhttp://example.com/x.mp3\n/b.mp3\n", file.Text);
        Click(editor, "Up"); // what was added is selected
        Click(editor, "Up");
        Assert.Equal("#EXTM3U\n/b.mp3\n/a.mp3\nhttp://example.com/x.mp3\n", file.Text);
        editor.List.SelectedIndex = 2;
        Click(editor, "Remove");
        Click(editor, "Up");
        Click(editor, "Down");
        Assert.Equal("#EXTM3U\n/b.mp3\n/a.mp3\n", file.Text);

        foreach (var (wrong, says) in new[] { (FakeItem.Mounted("m.mp3").Reference, "copy it into the world"), ("https://example.com/a.mp3", "web address"), ("C:\\a.mp3", "file of the world"), ("", "file of the world") })
        {
            editor.Add(wrong);
            Assert.Contains(says, editor.Message);
        }
        file.Refuses = "It is full.";
        editor.Add("/c.mp3");
        Assert.Equal("It is full.", editor.Message);
        Assert.Equal(2, editor.Playlist.Count);
        Assert.Equal("#EXTM3U\n/b.mp3\n/a.mp3\n", file.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void The_editor_only_shows_a_read_only_file_and_never_overwrites_one_it_cant_read()
    {
        using var only = new PlaylistEditor(new FakeFile("/a.mp3") { IsReadOnly = true });
        Assert.Equal(1, only.List.ItemCount);
        Assert.False(only.GetLogicalDescendants().OfType<WrapPanel>().First().IsVisible);

        using var many = new PlaylistEditor(new FakeFile(string.Concat(Enumerable.Repeat("/a\n", Playlist.MaxTracks + 1))));
        Assert.Contains("at most", many.Message);
        Assert.All(many.GetLogicalDescendants().OfType<Button>().Where(b => b.Content is "Add" or "Remove" or "Up" or "Down"), b => Assert.False(b.IsEnabled));
    }
}
