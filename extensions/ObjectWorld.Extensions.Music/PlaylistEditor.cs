using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Music;

/// <summary>Edits a playlist file of the world (Spec 43 §3): add, remove and reorder. It holds files of the world only.</summary>
public sealed class PlaylistEditor : UserControl, IDisposable
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    private readonly IFileContext _file;
    private readonly AutoCompleteBox _path = new() { PlaceholderText = "/Music/song.mp3", FilterMode = AutoCompleteFilterMode.Contains, MinWidth = 200, MaxDropDownHeight = 240 };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 8, 6), IsVisible = false };
    private readonly Button _add, _remove, _up, _down;
    private bool _readable;

    public PlaylistEditor(IFileContext file)
    {
        _file = file;
        _add = Button("Add", "Add this file to the playlist", () => Add(_path.Text));
        _remove = Button("Remove", "Remove the track from the playlist", () => Edit(i => { Playlist.RemoveAt(i); return Math.Min(i, Playlist.Count - 1); }));
        _up = Button("Up", "Move the track up", () => Edit(i => { Playlist.Move(i, i - 1); return i - 1; }));
        _down = Button("Down", "Move the track down", () => Edit(i => { Playlist.Move(i, i + 1); return i + 1; }));
        AutomationProperties.SetName(List, "Tracks");
        AutomationProperties.SetName(_path, "File of the world to add");
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
        List.SelectionChanged += (_, _) => Enable();
        _path.GotFocus += (_, _) => _path.ItemsSource = AudioFiles();
        var bar = new WrapPanel { Margin = new Thickness(6), IsVisible = !file.IsReadOnly };
        bar.Children.AddRange([_path, _add, _up, _down, _remove]);
        var panel = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        panel.Children.AddRange([bar, _message, List]);
        Content = panel;
        file.Changed += OnFileChanged;
        Read();
    }

    /// <summary>What is in the file now.</summary>
    public Playlist Playlist { get; private set; } = new();

    public ListBox List { get; } = new();

    /// <summary>Why the last thing wasn't done; null when it was.</summary>
    public string? Message => _message.IsVisible ? _message.Text : null;

    private static Button Button(string text, string name, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private void OnFileChanged(object? sender, EventArgs e) => Read();

    private void Read()
    {
        try
        {
            using var stream = _file.OpenRead();
            if (stream.Length > MaxBytes)
                throw new FormatException("The file is too large for a playlist.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Playlist = Playlist.ParseFile(reader.ReadToEnd());
            _readable = true;
            Say(null);
        }
        catch (Exception ex) when (ex is IOException or FormatException or WorldFileException)
        {
            _readable = false; // and then nothing is written over it
            Say(ex.Message);
        }
        Show(List.SelectedIndex);
    }

    private void Show(int selected)
    {
        List.ItemsSource = Playlist.Tracks.Select(Row).ToList();
        List.SelectedIndex = Math.Min(selected, Playlist.Count - 1);
        Enable();
    }

    private static TextBlock Row(Track track)
    {
        var row = new TextBlock { Text = track.Problem is null ? track.Label : $"⚠ {track.Reference}", Opacity = track.Problem is null ? 1 : 0.6, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(row, track.Problem ?? track.Reference);
        return row;
    }

    private void Enable()
    {
        var (index, can) = (List.SelectedIndex, _readable && !_file.IsReadOnly);
        _add.IsEnabled = can;
        _remove.IsEnabled = can && index >= 0;
        _up.IsEnabled = can && index > 0;
        _down.IsEnabled = can && index >= 0 && index < Playlist.Count - 1;
    }

    private IReadOnlyList<string> AudioFiles()
    {
        if (_file.World?.WorldFiles.Files is not { } files)
            return [];
        return [.. files.Entries.Values.Where(e => !e.IsFolder && Playlist.IsAudio(e.Name) && !files.IsDeleted(e.Id)).Select(e => files.PathOf(e.Id)).Order(WorldPath.Comparer).Take(Playlist.MaxTracks)];
    }

    /// <summary>Adds a file of the world by its path.</summary>
    public void Add(string? path)
    {
        path = path?.Trim() ?? "";
        if (Core.Mounts.MountReference.IsIn(Core.Values.WorldValue.Of(path)))
            Say("That is a file of a mounted folder. A playlist in the world can only have files of the world: copy it into the world first.");
        else if (Track.ProblemOf(path) is { } problem)
            Say(problem);
        else if (_file.World is { } world && world.FindFile(path) is not { IsFolder: false })
            Say($"There is no file '{path}' in the world.");
        else if (Playlist.Count >= Playlist.MaxTracks)
            Say($"A playlist has at most {Playlist.MaxTracks:N0} tracks.");
        else
        {
            var at = List.SelectedIndex < 0 ? Playlist.Count : List.SelectedIndex + 1;
            Playlist.Insert(at, new Track(path, path[(path.LastIndexOf('/') + 1)..], null, null, mounted: false));
            if (Save(at))
                _path.Text = "";
        }
    }

    private void Edit(Func<int, int> change)
    {
        if (List.SelectedIndex >= 0)
            Save(change(List.SelectedIndex));
    }

    private bool Save(int selected)
    {
        if (!_file.Save(Encoding.UTF8.GetBytes(Playlist.ToFileText()), out var error))
        {
            Read();
            Say(error);
            return false;
        }
        Say(null);
        Show(selected);
        return true;
    }

    private void Say(string? message) => (_message.Text, _message.IsVisible) = (message, message is not null);

    public void Dispose() => _file.Changed -= OnFileChanged;
}
