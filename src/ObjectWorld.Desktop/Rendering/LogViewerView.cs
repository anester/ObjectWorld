using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

public enum LogLevel
{
    Info,
    Debug,
    Warning,
    Error,
}

/// <summary>One shown line. Each is its own object, so the list can tell equal texts apart.</summary>
public sealed class LogLine(long number, string text)
{
    public long Number { get; } = number;
    public string Text { get; } = text;
    public LogLevel Level { get; } = LevelOf(text);

    private static readonly (LogLevel Level, string[] Words)[] Levels =
    [
        (LogLevel.Error, ["error", "err", "fatal", "critical", "fail", "failed", "exception"]),
        (LogLevel.Warning, ["warn", "warning", "wrn"]),
        (LogLevel.Debug, ["debug", "trace", "dbg", "trc"]),
    ];

    /// <summary>
    /// The level named by the first level word near the start of the line, where loggers write it;
    /// <see cref="LogLevel.Info"/> when there is none or it says info.
    /// </summary>
    public static LogLevel LevelOf(string text)
    {
        var head = text.AsSpan(0, Math.Min(text.Length, 120));
        var start = 0;
        for (var i = 0; i <= head.Length; i++)
        {
            if (i < head.Length && char.IsLetter(head[i]))
                continue;
            var word = head[start..i];
            start = i + 1;
            if (word.Length is < 3 or > 9)
                continue;
            if (word.Equals("info", StringComparison.OrdinalIgnoreCase) || word.Equals("inf", StringComparison.OrdinalIgnoreCase))
                return LogLevel.Info;
            foreach (var (level, words) in Levels)
            {
                foreach (var name in words)
                {
                    if (word.Equals(name, StringComparison.OrdinalIgnoreCase))
                        return level;
                }
            }
        }
        return LogLevel.Info;
    }
}

/// <summary>
/// A log viewer: the lines of its <c>source</c> log, or of its own, with search, highlight, colour by
/// level, follow, pause, wrap and copy. New lines are added at most a few times a second.
/// </summary>
public sealed class LogViewerView : ObjectView
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0x00, 0x20));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0x55, 0x00));
    private static readonly IBrush HighlightBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0x80));

    private readonly AvaloniaList<LogLine> _shown = [];
    private readonly ListBox _list;
    private readonly TextBox _search = new() { PlaceholderText = "Search", MinWidth = 80, FontSize = 12, MinHeight = 24, Padding = new Thickness(6, 2) };
    private readonly ToggleButton _follow = Toggle("Follow");
    private readonly ToggleButton _pause = Toggle("Pause");
    private readonly ToggleButton _wrap = Toggle("Wrap");
    private readonly Button _copy = new() { Content = "Copy", FontSize = 12, Padding = new Thickness(8, 1) };
    private readonly ComboBox _choices = new() { FontSize = 12, MinHeight = 24, Padding = new Thickness(6, 1), MinWidth = 90, IsVisible = false };
    private ILogChoices? _chooser;
    private bool _listing;
    private readonly TextBlock _footer = new() { FontSize = 11, Foreground = Brushes.Gray, Margin = new Thickness(6, 2), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DockPanel _content;
    private ObjectSnapshot? _snapshot;
    private LogBuffer? _log;
    private long _next;
    private int _pending;
    private DateTime _refreshed;
    private string _shownSearch = "";
    private string _shape = "";
    private bool _disposed;

    public LogViewerView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _list = new ListBox
        {
            SelectionMode = SelectionMode.Multiple,
            ItemsSource = _shown,
            ItemTemplate = new FuncDataTemplate<LogLine>((line, _) => LineControl(line)),
            Padding = new Thickness(0),
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 12,
        };
        _list.Styles.Add(new Avalonia.Styling.Style(s => Avalonia.Styling.Selectors.OfType<ListBoxItem>(s))
        {
            Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(6, 0)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) },
        });
        _list.KeyDown += OnKeyDown;

        AutomationProperties.SetName(_search, "Search log");
        AutomationProperties.SetName(_choices, "Container");
        _choices.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LogChoice.Label));
        _choices.SelectionChanged += (_, _) =>
        {
            if (!_listing && Context.Mode == CanvasMode.Interact && _choices.SelectedItem is LogChoice choice)
                _chooser?.Choose(choice.Key);
        };
        _search.TextChanged += (_, _) => Write("search", WorldValue.Of(_search.Text ?? ""));
        _follow.IsCheckedChanged += (_, _) => Write("follow", WorldValue.Of(_follow.IsChecked == true));
        _pause.IsCheckedChanged += (_, _) => Write("paused", WorldValue.Of(_pause.IsChecked == true));
        _wrap.IsCheckedChanged += (_, _) => Write("wrap", WorldValue.Of(_wrap.IsChecked == true));
        _copy.Click += async (_, _) => await CopyAsync();

        var bar = new DockPanel { Margin = new Thickness(4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 0, 0, 0), Children = { _choices, _follow, _pause, _wrap, _copy } };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(_search);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        _content = new DockPanel { Children = { bar, _footer, _list } };
        SetContent(new Border { Background = Brushes.White, BorderBrush = Brushes.Silver, BorderThickness = new Thickness(1), Child = _content });
    }

    protected override Control InteractiveContent => _content;

    /// <summary>The lines shown now.</summary>
    public IReadOnlyList<LogLine> Lines => _shown;

    public string FooterText => _footer.Text ?? "";

    /// <summary>The source's logs to pick from; empty when there is nothing to pick.</summary>
    public IReadOnlyList<LogChoice> Choices => _choices.IsVisible ? _chooser!.Choices : [];

    /// <summary>What picking one in the list does in interact mode.</summary>
    public void Choose(string key) => _choices.SelectedItem = _chooser?.Choices.FirstOrDefault(c => c.Key == key);

    private static ToggleButton Toggle(string label) => new() { Content = label, FontSize = 12, Padding = new Thickness(8, 1) };

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        Follow(snapshot);
        _shownSearch = snapshot.GetProperty("search").AsString();
        if ((_search.Text ?? "") != _shownSearch && !_search.IsFocused)
            _search.Text = _shownSearch;
        _follow.IsChecked = snapshot.GetProperty("follow").AsBool();
        _pause.IsChecked = snapshot.GetProperty("paused").AsBool();
        _wrap.IsChecked = snapshot.GetProperty("wrap").AsBool();
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, _wrap.IsChecked == true ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);

        // Anything that changes which lines show, or how, starts over.
        var shape = string.Join('\u0001', _shownSearch, snapshot.GetProperty("highlight").AsString(),
            snapshot.GetProperty("wrap").AsBool(), snapshot.GetProperty("levelColors").AsBool());
        if (shape != _shape)
        {
            _shape = shape;
            Reset();
        }
        Refresh();
    }

    /// <summary>Switches to the log of the source, or back to the viewer's own.</summary>
    private void Follow(ObjectSnapshot snapshot)
    {
        var target = snapshot.References.TryGetValue("source", out var source) ? source : Id;
        ILogSource? runtime = null;
        try
        {
            if (!Context.World.IsClosed && Context.World.Contains(target) && Context.World.RuntimeProvider is not null)
                runtime = Context.World.GetRuntime<ILogSource>(target);
        }
        catch (WorldException)
        {
        }
        var log = runtime?.Log;
        if (ReferenceEquals(log, _log))
            return;
        if (_chooser is not null)
            _chooser.ChoicesChanged -= OnChoicesChanged;
        _chooser = runtime as ILogChoices;
        if (_chooser is not null)
            _chooser.ChoicesChanged += OnChoicesChanged;
        ListChoices();
        if (_log is not null)
            _log.Changed -= OnLogChanged;
        _log = log;
        if (log is not null)
            log.Changed += OnLogChanged;
        Reset();
    }

    // Any thread.
    private void OnChoicesChanged() => Dispatcher.UIThread.Post(ListChoices);

    private void ListChoices()
    {
        if (_disposed)
            return;
        var choices = _chooser?.Choices ?? [];
        _listing = true;
        try
        {
            if (!choices.SequenceEqual(_choices.ItemsSource as IReadOnlyList<LogChoice> ?? []))
                _choices.ItemsSource = choices;
            _choices.SelectedItem = choices.FirstOrDefault(c => c.Key == _chooser!.Chosen);
            _choices.IsVisible = choices.Count > 1;
        }
        finally { _listing = false; }
    }

    private void Reset()
    {
        _shown.Clear();
        _next = 0;
    }

    // Any thread. Many lines in a short time make one refresh.
    private void OnLogChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            var wait = RefreshInterval - (DateTime.UtcNow - _refreshed);
            if (wait <= TimeSpan.Zero)
                Refresh();
            else
                DispatcherTimer.RunOnce(Refresh, wait);
        });
    }

    /// <summary>Shows what has been added since last time, unless paused.</summary>
    public void Refresh()
    {
        Interlocked.Exchange(ref _pending, 0);
        if (_disposed || _snapshot is not { } s)
            return;
        var paused = s.GetProperty("paused").AsBool();
        if (_log is not null && (!paused || _shown.Count == 0))
        {
            _refreshed = DateTime.UtcNow;
            var (oldest, first, next, lines) = _log.Read(_next);
            // Lines that fell out of the buffer (or were cleared) go from the list too.
            var gone = 0;
            while (gone < _shown.Count && _shown[gone].Number < oldest)
                gone++;
            if (gone > 0)
                _shown.RemoveRange(0, gone);
            var added = lines.Select((text, i) => new LogLine(first + i, text))
                .Where(l => _shownSearch.Length == 0 || l.Text.Contains(_shownSearch, StringComparison.CurrentCultureIgnoreCase))
                .ToList();
            _next = next;
            if (added.Count > 0)
            {
                _shown.AddRange(added);
                if (s.GetProperty("follow").AsBool())
                    _list.ScrollIntoView(_shown.Count - 1);
            }
        }
        var total = _log?.Count ?? 0;
        _footer.Text = _log is null ? "No log. Set this viewer's source, or append lines from a script."
            : $"{(_shownSearch.Length > 0 ? $"{_shown.Count:N0} of " : "")}{total:N0} line{(total == 1 ? "" : "s")}{(paused ? " · paused" : "")}";
    }

    private Control LineControl(LogLine? line)
    {
        if (line is null || _snapshot is not { } s)
            return new TextBlock();
        var highlight = s.GetProperty("highlight").AsString();
        var colors = s.GetProperty("levelColors").AsBool();
        var block = new TextBlock
        {
            Text = line.Text,
            TextWrapping = s.GetProperty("wrap").AsBool() ? TextWrapping.Wrap : TextWrapping.NoWrap,
            Foreground = !colors ? Brushes.Black : line.Level switch
            {
                LogLevel.Error => ErrorBrush,
                LogLevel.Warning => WarningBrush,
                LogLevel.Debug => Brushes.Gray,
                _ => Brushes.Black,
            },
        };
        return highlight.Length > 0 && line.Text.Contains(highlight, StringComparison.CurrentCultureIgnoreCase)
            ? new Border { Background = HighlightBrush, Child = block }
            : block;
    }

    private void Write(string key, WorldValue value)
    {
        if (Context.Mode == CanvasMode.Interact && _snapshot is { } s && !s.GetProperty(key).Equals(value))
            Context.Run(new SetPropertyCommand(Id, key, value));
    }

    /// <summary>The selected lines, or all shown when none are selected.</summary>
    public string SelectedText()
    {
        var selected = _list.SelectedItems?.OfType<LogLine>().OrderBy(l => l.Number).ToList() ?? [];
        return string.Join('\n', (selected.Count > 0 ? selected : [.. _shown]).Select(l => l.Text));
    }

    private async Task CopyAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(SelectedText());
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;
        e.Handled = true;
        await CopyAsync();
    }

    public override void Dispose()
    {
        _disposed = true;
        if (_chooser is not null)
            _chooser.ChoicesChanged -= OnChoicesChanged;
        if (_log is not null)
            _log.Changed -= OnLogChanged;
        base.Dispose();
    }
}
