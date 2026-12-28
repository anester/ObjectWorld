using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ObjectWorld.Extensions.Music.Playback;
using Path = Avalonia.Controls.Shapes.Path;
using Shape = Avalonia.Controls.Shapes.Shape;

namespace ObjectWorld.Extensions.Music;

/// <summary>What a <see cref="PlayerControl"/> shows and how it plays; what the user can change goes through <see cref="PlayerControl.Changed"/>.</summary>
public sealed record PlayerSettings(double Volume = 80, bool Muted = false, bool Shuffle = false, string Repeat = "none", bool ShowPlaylist = true, bool Compact = false);

/// <summary>The buttons, sliders and list of a player, for any engine (Spec 43 §5). It follows the engine; it keeps nothing itself.</summary>
public sealed class PlayerControl : UserControl, IDisposable
{
    private const double SeekStep = 5;
    private const string PlayIcon = "M3 2L14 8L3 14Z";
    private const string PauseIcon = "M3 2H6V14H3ZM10 2H13V14H10Z";
    private const string Speaker = "M1 6H4L8 2V14L4 10H1Z";
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x7A));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0x00, 0x20));

    /// <summary>A track in the list.</summary>
    public sealed class Row(Track track, int index) : INotifyPropertyChanged
    {
        public Track Track => track;
        public int Index => index;
        public bool IsCurrent { get; private set; }
        public string? Error { get; private set; }
        public string Text => (Error is not null ? "⚠ " : IsCurrent ? "▶ " : "") + track.Label;
        public string? Tip => Error;
        public FontWeight Weight => IsCurrent ? FontWeight.SemiBold : FontWeight.Normal;
        public double Shade => Error is null ? 1 : 0.6;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal void Set(bool current, string? error)
        {
            if ((IsCurrent, Error) == (current, error))
                return;
            (IsCurrent, Error) = (current, error);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        public override string ToString() => Text; // what UI Automation calls it
    }

    private readonly Button _previous, _play, _stop, _next, _shuffle, _repeat, _mute;
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _error = new() { TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ErrorBrush, FontSize = 12, IsVisible = false };
    private readonly TextBlock _elapsed = Time(), _total = Time();
    private readonly Slider _seek = new() { Minimum = 0, Maximum = 1, IsEnabled = false, MinWidth = 60, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Width = 80, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _root = new() { Background = Brushes.White, Padding = new Thickness(6), Focusable = true };
    private PlayerSettings _settings = new();
    private MusicEngine? _engine;
    private IReadOnlyList<Track>? _tracks;
    private string? _otherError;
    private bool _applying, _dragging, _disposed;
    private int _pending;

    public PlayerControl()
    {
        _previous = Button("M3 2H5V14H3ZM14 2V14L5.5 8Z", "Previous", e => e.Previous());
        _play = Button(PlayIcon, "Play", _ => PlayOrPause());
        _stop = Button("M3 3H13V13H3Z", "Stop", e => e.Stop());
        _next = Button("M2 2L10.5 8L2 14ZM11 2H13V14H11Z", "Next", e => e.Next());
        _shuffle = Button("M1 3H4.5L10 10.5H12V8.5L15 11.5L12 14.5V12.5H9L3.5 5H1ZM12 1L15 4L12 7V5H10L8.6 6.9L7.4 5.3L9 3H12ZM1 10.5H3.5L4.9 8.6L6.1 10.2L4.5 12.5H1Z", "Shuffle",
            _ => Change(_settings with { Shuffle = !_settings.Shuffle }));
        _repeat = Button("M3 3H11V1L15 4L11 7V5H5V8H3ZM13 13H5V15L1 12L5 9V11H11V8H13Z", "Repeat", _ => Change(_settings with
        {
            Repeat = PlayerType.RepeatModes[(Array.IndexOf(PlayerType.RepeatModes, _settings.Repeat.ToLowerInvariant()) + 1) % PlayerType.RepeatModes.Length],
        }));
        _mute = Button(Speaker, "Mute", _ => Change(_settings with { Muted = !_settings.Muted }));
        AutomationProperties.SetName(_seek, "Position");
        AutomationProperties.SetName(_volume, "Volume");
        AutomationProperties.SetName(_title, "Current track");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);

        _seek.ValueChanged += (_, _) => { if (!_applying && !_dragging) Seek(_seek.Value); };
        _seek.AddHandler(Thumb.DragStartedEvent, (_, _) => _dragging = true);
        _seek.AddHandler(Thumb.DragCompletedEvent, (_, _) =>
        {
            _dragging = false;
            Seek(_seek.Value);
        });
        _volume.ValueChanged += (_, _) => { if (!_applying) Change(_settings with { Volume = Math.Round(_volume.Value), Muted = false }); };

        List = new ListBox
        {
            Margin = new Thickness(0, 6, 0, 0),
            ItemTemplate = new FuncDataTemplate<Row>((_, _) =>
            {
                var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                text.Bind(TextBlock.TextProperty, new Binding(nameof(Row.Text)));
                text.Bind(TextBlock.FontWeightProperty, new Binding(nameof(Row.Weight)));
                text.Bind(OpacityProperty, new Binding(nameof(Row.Shade)));
                text.Bind(ToolTip.TipProperty, new Binding(nameof(Row.Tip)));
                return text;
            }),
        };
        List.Styles.Add(new Avalonia.Styling.Style(s => Avalonia.Styling.Selectors.OfType<ListBoxItem>(s))
        {
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(6, 3)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) },
        });
        AutomationProperties.SetName(List, "Playlist");
        List.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual at && at.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
                PlaySelected();
        };
        _root.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Content = _root;
        Arrange();
        Refresh();
    }

    /// <summary>The user changed a setting. Who shows the control keeps it, and gives it back with <see cref="Apply"/>.</summary>
    public event Action<PlayerSettings>? Changed;

    /// <summary>The part that takes the keys and the pointer.</summary>
    public Control Root => _root;

    public ListBox List { get; }

    public string TitleText => _title.Text ?? "";
    public string? ErrorText => _error.IsVisible ? _error.Text : null;
    public string TimeText => $"{_elapsed.Text} / {_total.Text}";

    /// <summary>Follows this engine from now on.</summary>
    public MusicEngine? Engine
    {
        get => _engine;
        set
        {
            if (_engine == value)
                return;
            Follow(false);
            _engine = value;
            Follow(true);
            Refresh();
        }
    }

    private void Follow(bool on)
    {
        if (_engine is not { } engine)
            return;
        if (on)
        {
            engine.Changed += OnEngineChanged;
            engine.ListChanged += OnListChanged;
        }
        else
        {
            engine.Changed -= OnEngineChanged;
            engine.ListChanged -= OnListChanged;
        }
    }

    /// <param name="otherError">What is wrong besides what the engine says, such as a missing playlist file.</param>
    public void Apply(PlayerSettings settings, string? otherError = null)
    {
        var arrange = (settings.Compact, settings.ShowPlaylist) != (_settings.Compact, _settings.ShowPlaylist);
        (_settings, _otherError) = (settings, otherError);
        if (arrange)
            Arrange();
        Refresh();
    }

    // ---- Look ----

    private static TextBlock Time() => new() { Text = "0:00", FontSize = 12, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };

    private Button Button(string icon, string name, Action<MusicEngine> click)
    {
        var button = new Button
        {
            Content = new Path { Data = Geometry.Parse(icon), Width = 16, Height = 16, [!Shape.FillProperty] = this[!ForegroundProperty] },
            Width = 30,
            Height = 28,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Call(button, name);
        button.Click += (_, _) => { if (_engine is { } engine) click(engine); };
        return button;
    }

    private static void Call(Button button, string name)
    {
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
    }

    private void Arrange()
    {
        foreach (var control in new Control[] { _previous, _play, _stop, _next, _shuffle, _repeat, _mute, _title, _error, _elapsed, _total, _seek, _volume, List })
            (control.Parent as Panel)?.Children.Remove(control);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _previous, _play, _stop, _next, _shuffle, _repeat } };
        var sound = new StackPanel { Orientation = Orientation.Horizontal, Children = { _mute, _volume } };
        var time = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { _elapsed, _seek, _total } };
        Grid.SetColumn(_seek, 1);
        Grid.SetColumn(_total, 2);
        if (_settings.Compact)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0), Children = { _title, _error } };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*,Auto"), Children = { buttons, words, time, sound } };
            Grid.SetColumn(words, 1);
            Grid.SetColumn(time, 2);
            Grid.SetColumn(sound, 3);
            _root.Child = row;
            return;
        }
        var bar = new DockPanel { LastChildFill = false, Children = { buttons, sound } };
        DockPanel.SetDock(sound, Dock.Right);
        var panel = new DockPanel { LastChildFill = _settings.ShowPlaylist };
        foreach (var part in new Control[] { _title, _error, time, bar })
        {
            DockPanel.SetDock(part, Dock.Top);
            panel.Children.Add(part);
        }
        if (_settings.ShowPlaylist)
            panel.Children.Add(List);
        _root.Child = panel;
    }

    /// <summary>1:05, or 1:01:05.</summary>
    public static string Format(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);

    // On the engine's worker. Many changes in a short time are shown once.
    private void OnEngineChanged(PlayStatus status) => OnListChanged();

    private void OnListChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0)
            Dispatcher.UIThread.Post(Refresh);
    }

    /// <summary>Shows what the engine does now.</summary>
    private void Refresh()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (_disposed)
            return;
        var status = _engine?.Status ?? PlayStatus.Nothing;
        var list = _engine?.Playlist ?? new Playlist();
        _applying = true;
        try
        {
            _title.Text = status.Track is not null ? status.Artist is null ? status.Title ?? status.Track.Label : $"{status.Title} – {status.Artist}"
                : list.Count == 0 ? "No playlist" : list.ToString();
            _title.Opacity = status.Track is null ? 0.6 : 1;
            _error.Text = status.Error ?? _otherError;
            _error.IsVisible = _error.Text is { Length: > 0 };
            ToolTip.SetTip(_error, _error.Text);
            var playing = status.State == PlayState.Playing;
            Call(_play, playing ? "Pause" : "Play");
            ((Path)_play.Content!).Data = Geometry.Parse(playing ? PauseIcon : PlayIcon);
            _play.IsEnabled = _previous.IsEnabled = _next.IsEnabled = list.Count > 0;
            _stop.IsEnabled = status.State != PlayState.Stopped;

            _shuffle.Opacity = _settings.Shuffle ? 1 : 0.4;
            Call(_shuffle, _settings.Shuffle ? "Shuffle: on" : "Shuffle: off");
            _repeat.Opacity = _settings.Repeat.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0.4 : 1;
            var one = _settings.Repeat.Equals("one", StringComparison.OrdinalIgnoreCase);
            Call(_repeat, "Repeat: " + (one ? "one track" : _repeat.Opacity < 1 ? "off" : "all"));
            ((Path)_repeat.Content!).Data = Geometry.Parse("M3 3H11V1L15 4L11 7V5H5V8H3ZM13 13H5V15L1 12L5 9V11H11V8H13Z" + (one ? "M7.4 6H8.8V10H7.4Z" : ""));
            Call(_mute, _settings.Muted ? "Unmute" : "Mute");
            ((Path)_mute.Content!).Data = Geometry.Parse(Speaker + (_settings.Muted ? "M10 5.5L11 4.5L15 9.5L14 10.5ZM14 4.5L15 5.5L11 10.5L10 9.5Z" : "M10 5C12 6.5 12 9.5 10 11L10.8 12C13.6 10 13.6 6 10.8 4Z"));
            _volume.Value = _settings.Volume;

            _total.Text = status.Duration is { } length ? Format(length) : status.Track is null ? "0:00" : "–";
            _seek.IsEnabled = status.Duration is not null && status.State != PlayState.Stopped;
            if (!_dragging)
            {
                _elapsed.Text = Format(status.Position);
                _seek.Maximum = Math.Max(0.01, status.Duration?.TotalSeconds ?? 1);
                _seek.SmallChange = SeekStep;
                _seek.LargeChange = SeekStep * 4;
                _seek.Value = Math.Min(status.Position.TotalSeconds, _seek.Maximum);
            }
            ShowList(list.Tracks, status);
        }
        finally { _applying = false; }
    }

    private IReadOnlyList<Row> _rows = [];

    private void ShowList(IReadOnlyList<Track> tracks, PlayStatus status)
    {
        if (_tracks is null || !_tracks.SequenceEqual(tracks))
        {
            var selected = (List.SelectedItem as Row)?.Track;
            _tracks = tracks;
            _rows = [.. tracks.Select((t, i) => new Row(t, i))];
            List.ItemsSource = _rows;
            List.SelectedItem = selected is null ? null : _rows.FirstOrDefault(r => r.Track == selected);
        }
        var failed = _engine?.Failures ?? new Dictionary<Track, string>();
        foreach (var row in _rows)
            row.Set(row.Track == status.Track, row.Track.Problem ?? failed.GetValueOrDefault(row.Track));
    }

    // ---- What the user does ----

    private void Change(PlayerSettings settings)
    {
        Apply(settings, _otherError);
        Changed?.Invoke(settings);
    }

    public void PlayOrPause()
    {
        if (_engine is not { } engine)
            return;
        if (engine.Status.State == PlayState.Playing)
            engine.Pause();
        else
            engine.Play();
    }

    /// <summary>What a double-click in the list does.</summary>
    public void PlaySelected()
    {
        if (List.SelectedItem is Row row)
            _engine?.PlayAt(row.Index);
    }

    private void Seek(double seconds) => _engine?.Seek(TimeSpan.FromSeconds(Math.Max(0, seconds)));

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || e.Source is not Visual at)
            return;
        switch (e.Key)
        {
            case Key.Space when at.FindAncestorOfType<Button>(includeSelf: true) is null: // a button does its own
                PlayOrPause();
                break;
            case Key.Left or Key.Right when at != _volume && !_volume.IsVisualAncestorOf(at):
                if (_engine is { } engine)
                    Seek(engine.Status.Position.TotalSeconds + (e.Key == Key.Left ? -SeekStep : SeekStep));
                break;
            case Key.Enter when at == List || List.IsVisualAncestorOf(at):
                PlaySelected();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    public void Dispose()
    {
        _disposed = true;
        Follow(false);
    }
}
