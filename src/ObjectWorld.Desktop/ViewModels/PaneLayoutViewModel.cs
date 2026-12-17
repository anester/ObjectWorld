using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

public enum DeveloperTab
{
    Workspace,
    Diagnostics,
    SharedCode,
    Bus,
}

/// <summary>
/// Which panes are open and how big they are (spec 1 §3). Every pane can be collapsed; sizes are
/// clamped to sensible minimums, and dragging a pane below its minimum collapses it instead. The
/// layout is saved per user. Also counts diagnostics problems the user hasn't looked at yet.
/// </summary>
public sealed class PaneLayoutViewModel : ObservableObject, IDisposable
{
    public const double MinSideWidth = 180;
    public const double MinDeveloperHeight = 120;
    public const double MaxSideWidth = 900;
    public const double MaxDeveloperHeight = 900;

    private readonly UserSettingsStore _settings;
    private readonly ShellViewModel _shell;
    private ShellLayout _layout;
    private DeveloperTab _developerTab = DeveloperTab.Workspace;
    private int _unseenProblems;
    private DiagnosticsLog? _log;
    private Guid _explorerWorld;

    private readonly ExplorerMemory? _memory;

    /// <param name="stateFolder">The library's state folder: the explorer's tab, scroll and collapsed rows are kept in each world's state (Spec 32 §5). Without one, they stay in settings.</param>
    public PaneLayoutViewModel(ShellViewModel shell, UserSettingsStore settings, string? stateFolder = null)
    {
        _shell = shell;
        _settings = settings;
        _memory = stateFolder is null ? null : new ExplorerMemory(stateFolder);
        _layout = Clamp(settings.Layout);
        _shell.WorldReplaced += OnWorldReplaced;
        _shell.Explorer.CollapsedChanged += OnExplorerCollapsedChanged;
        _shell.Explorer.Comfortable = _layout.ExplorerComfortable;
        _shell.Explorer.TabChanged += OnExplorerTabChanged;
        RestoreExplorer();
        AttachLog();
    }

    public ShellLayout Layout => _layout;

    public bool LeftCollapsed => _layout.LeftCollapsed;
    public bool InspectorCollapsed => _layout.InspectorCollapsed;
    public bool DeveloperCollapsed => _layout.DeveloperCollapsed;
    public bool HelpCollapsed => _layout.HelpCollapsed;
    public double HelpWidth => _layout.HelpWidth;
    public double LeftWidth => _layout.LeftWidth;
    public double InspectorWidth => _layout.InspectorWidth;
    public double DeveloperHeight => _layout.DeveloperHeight;

    public DeveloperTab DeveloperTab
    {
        get => _developerTab;
        set
        {
            if (SetField(ref _developerTab, value) && value == DeveloperTab.Diagnostics && !DeveloperCollapsed)
                UnseenProblems = 0;
        }
    }

    /// <summary>Warnings and errors logged since the user last looked at Diagnostics.</summary>
    public int UnseenProblems
    {
        get => _unseenProblems;
        private set => SetField(ref _unseenProblems, value);
    }

    /// <summary>Whether the left dock shows the Tools panel rather than the Explorer.</summary>
    public bool LeftTools => _layout.LeftTools;

    public void SetLeftTools(bool tools) => Update(_layout with { LeftTools = tools });

    /// <summary>
    /// Ctrl+D1 / Ctrl+D2 (Spec 28 §2): shows the Explorer or the Tools panel, opening the dock if it was
    /// collapsed; asking for the one already shown collapses the dock.
    /// </summary>
    public void ToggleLeftTab(bool tools) =>
        Update(_layout.LeftCollapsed || _layout.LeftTools != tools
            ? _layout with { LeftCollapsed = false, LeftTools = tools }
            : _layout with { LeftCollapsed = true });

    public void ToggleLeft() => Update(_layout with { LeftCollapsed = !_layout.LeftCollapsed });
    public void ToggleInspector() => Update(_layout with { InspectorCollapsed = !_layout.InspectorCollapsed });

    public void ToggleDeveloper()
    {
        Update(_layout with { DeveloperCollapsed = !_layout.DeveloperCollapsed });
        if (!DeveloperCollapsed && DeveloperTab == DeveloperTab.Diagnostics)
            UnseenProblems = 0;
    }

    public void SetLeftCollapsed(bool collapsed) => Update(_layout with { LeftCollapsed = collapsed });
    public void SetInspectorCollapsed(bool collapsed) => Update(_layout with { InspectorCollapsed = collapsed });
    public void SetDeveloperCollapsed(bool collapsed) => Update(_layout with { DeveloperCollapsed = collapsed });
    public void ToggleHelp() => Update(_layout with { HelpCollapsed = !_layout.HelpCollapsed });
    public void SetHelpCollapsed(bool collapsed) => Update(_layout with { HelpCollapsed = collapsed });

    /// <summary>Opens the developer pane on a tab, e.g. from the status bar badge or a workspace run.</summary>
    public void ShowDeveloper(DeveloperTab tab)
    {
        DeveloperTab = tab;
        Update(_layout with { DeveloperCollapsed = false });
        if (tab == DeveloperTab.Diagnostics)
            UnseenProblems = 0;
    }

    /// <summary>A splitter drag finished at <paramref name="width"/>. Too narrow collapses the pane and keeps its last good width.</summary>
    public void ResizeLeft(double width) =>
        Update(width < MinSideWidth ? _layout with { LeftCollapsed = true } : _layout with { LeftWidth = width, LeftCollapsed = false });

    public void ResizeInspector(double width) =>
        Update(width < MinSideWidth ? _layout with { InspectorCollapsed = true } : _layout with { InspectorWidth = width, InspectorCollapsed = false });

    public void ResizeDeveloper(double height) =>
        Update(height < MinDeveloperHeight ? _layout with { DeveloperCollapsed = true } : _layout with { DeveloperHeight = height, DeveloperCollapsed = false });

    public void ResizeHelp(double width) =>
        Update(width < MinSideWidth ? _layout with { HelpCollapsed = true } : _layout with { HelpWidth = width, HelpCollapsed = false });

    public void SetSnapToGrid(bool on) => Update(_layout with { SnapToGrid = on });

    public bool ExplorerComfortable => _layout.ExplorerComfortable;

    /// <summary>The explorer's row density (Spec 27 §2).</summary>
    public void SetExplorerComfortable(bool on)
    {
        _shell.Explorer.Comfortable = on;
        Update(_layout with { ExplorerComfortable = on });
    }

    /// <summary>The editor's own full screen state (Spec 8 §4).</summary>
    public void SetEditorFullScreen(bool on) => Update(_layout with { FullScreen = on });

    /// <summary>Records the window's placement; called when it closes.</summary>
    /// <summary>Most worlds whose run-mode window size is remembered.</summary>
    public const int MaxRunWindowSizes = 200;

    /// <summary>The window size run mode last used for a world, or null.</summary>
    public WindowSize? RunWindowSize(Guid world) =>
        _layout.RunWindowSizes?.GetValueOrDefault(world.ToString("D"));

    public void SaveRunWindowSize(Guid world, double width, double height, bool fullScreen = false)
    {
        if (!(width > 0 && height > 0 && double.IsFinite(width) && double.IsFinite(height)))
            return;
        var sizes = new Dictionary<string, WindowSize>(_layout.RunWindowSizes ?? new Dictionary<string, WindowSize>());
        if (sizes.Count >= MaxRunWindowSizes && !sizes.ContainsKey(world.ToString("D")))
            sizes.Remove(sizes.Keys.First());
        sizes[world.ToString("D")] = new WindowSize(width, height, fullScreen);
        Update(_layout with { RunWindowSizes = sizes });
    }

    /// <summary>Most worlds whose explorer state is remembered.</summary>
    public const int MaxExplorerStates = 200;

    /// <summary>The explorer rows collapsed in a world, as last left (Spec 6 §4).</summary>
    public IReadOnlyList<string> ExplorerCollapsed(Guid world)
    {
        if (_memory is null)
            return _layout.ExplorerCollapsed?.GetValueOrDefault(world.ToString("D")) ?? [];
        if (_memory.LoadCollapsed(world) is { } stored)
            return stored;
        // Old settings are read once and moved into the state.
        var old = _layout.ExplorerCollapsed?.GetValueOrDefault(world.ToString("D"));
        if (old is not null && _memory.SaveCollapsed(world, old))
            Update(_layout with { ExplorerCollapsed = Without(_layout.ExplorerCollapsed, world) });
        return old ?? [];
    }

    private static Dictionary<string, T>? Without<T>(IReadOnlyDictionary<string, T>? map, Guid world)
    {
        if (map is null)
            return null;
        var copy = new Dictionary<string, T>(map);
        copy.Remove(world.ToString("D"));
        return copy.Count == 0 ? null : copy;
    }

    /// <summary>Remembers a world's collapsed rows; that world becomes the newest, and the oldest is dropped past the cap.</summary>
    public void SaveExplorerCollapsed(Guid world, IReadOnlyList<string> keys)
    {
        if (_memory is not null)
        {
            _memory.SaveCollapsed(world, keys); // when the state can't be opened it is forgotten
            return;
        }
        var key = world.ToString("D");
        var current = _layout.ExplorerCollapsed ?? new Dictionary<string, IReadOnlyList<string>>();
        if (current.TryGetValue(key, out var old) ? old.SequenceEqual(keys) : keys.Count == 0)
            return;
        // Rebuilt by appending only, so the dictionary (and the JSON) keeps oldest-first order.
        var others = current.Where(p => p.Key != key).ToList();
        var keep = keys.Count == 0 ? others : others.Skip(Math.Max(0, others.Count - (MaxExplorerStates - 1))).ToList();
        var next = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (id, state) in keep)
            next[id] = state;
        if (keys.Count > 0)
            next[key] = [.. keys];
        Update(_layout with { ExplorerCollapsed = next });
    }

    /// <summary>The tab and scroll the explorer was left at in a world, or null.</summary>
    public ExplorerViewState? ExplorerView(Guid world)
    {
        if (_memory is null)
            return _layout.ExplorerViews?.GetValueOrDefault(world.ToString("D"));
        if (_memory.LoadView(world) is { } stored)
            return stored;
        var old = _layout.ExplorerViews?.GetValueOrDefault(world.ToString("D"));
        if (old is not null && _memory.SaveView(world, old))
            Update(_layout with { ExplorerViews = Without(_layout.ExplorerViews, world) });
        return old;
    }

    public void SaveExplorerView(Guid world, ExplorerTab tab, double scroll)
    {
        var key = world.ToString("D");
        scroll = double.IsFinite(scroll) && scroll > 0 ? Math.Round(scroll) : 0;
        var state = new ExplorerViewState(tab.ToString(), scroll);
        if (_memory is not null)
        {
            _memory.SaveView(world, state);
            return;
        }
        var current = _layout.ExplorerViews ?? new Dictionary<string, ExplorerViewState>();
        if (current.TryGetValue(key, out var old) ? old == state : state is { Tab: nameof(ExplorerTab.Objects), Scroll: 0 })
            return;
        var others = current.Where(p => p.Key != key).ToList();
        var keep = others.Skip(Math.Max(0, others.Count - (MaxExplorerStates - 1))).ToList();
        var next = new Dictionary<string, ExplorerViewState>();
        foreach (var (id, saved) in keep)
            next[id] = saved;
        next[key] = state;
        Update(_layout with { ExplorerViews = next });
    }

    /// <summary>Remembers the explorer's tab and scroll for the open world; called when the window closes.</summary>
    public void SaveExplorerView() => SaveExplorerView(_explorerWorld, _shell.Explorer.SelectedTab, _shell.Explorer.ScrollOffset);

    public void SaveWindow(double width, double height, int x, int y, bool maximized) =>
        Update(_layout with { WindowWidth = width, WindowHeight = height, WindowX = x, WindowY = y, Maximized = maximized });

    /// <summary>
    /// Side panes may not leave the canvas less than <paramref name="minCanvas"/> wide in a window of
    /// <paramref name="windowWidth"/>, so a layout saved on a big monitor still fits a small one.
    /// </summary>
    public (double Left, double Inspector) FitSidePanes(double windowWidth, double minCanvas = 240)
    {
        var left = LeftCollapsed ? 0 : LeftWidth;
        var inspector = InspectorCollapsed ? 0 : InspectorWidth;
        var excess = left + inspector + minCanvas + (HelpCollapsed ? 0 : HelpWidth) - windowWidth;
        if (excess <= 0 || left + inspector == 0)
            return (left, inspector);
        var scale = Math.Max(0, (left + inspector - excess) / (left + inspector));
        return (Math.Max(LeftCollapsed ? 0 : MinSideWidth, left * scale), Math.Max(InspectorCollapsed ? 0 : MinSideWidth, inspector * scale));
    }

    private void Update(ShellLayout next)
    {
        next = Clamp(next);
        if (next == _layout)
            return;
        var previous = _layout;
        _layout = next;
        _settings.SetLayout(next);
        if (previous.LeftCollapsed != next.LeftCollapsed) OnPropertyChanged(nameof(LeftCollapsed));
        if (previous.LeftTools != next.LeftTools) OnPropertyChanged(nameof(LeftTools));
        if (previous.InspectorCollapsed != next.InspectorCollapsed) OnPropertyChanged(nameof(InspectorCollapsed));
        if (previous.DeveloperCollapsed != next.DeveloperCollapsed) OnPropertyChanged(nameof(DeveloperCollapsed));
        if (previous.LeftWidth != next.LeftWidth) OnPropertyChanged(nameof(LeftWidth));
        if (previous.InspectorWidth != next.InspectorWidth) OnPropertyChanged(nameof(InspectorWidth));
        if (previous.DeveloperHeight != next.DeveloperHeight) OnPropertyChanged(nameof(DeveloperHeight));
        if (previous.HelpCollapsed != next.HelpCollapsed) OnPropertyChanged(nameof(HelpCollapsed));
        if (previous.HelpWidth != next.HelpWidth) OnPropertyChanged(nameof(HelpWidth));
        OnPropertyChanged(nameof(Layout));
    }

    private static ShellLayout Clamp(ShellLayout layout) => layout with
    {
        LeftWidth = Math.Clamp(layout.LeftWidth, MinSideWidth, MaxSideWidth),
        InspectorWidth = Math.Clamp(layout.InspectorWidth, MinSideWidth, MaxSideWidth),
        HelpWidth = Math.Clamp(layout.HelpWidth, MinSideWidth, MaxSideWidth),
        DeveloperHeight = Math.Clamp(layout.DeveloperHeight, MinDeveloperHeight, MaxDeveloperHeight),
    };

    private void OnWorldReplaced(object? sender, EventArgs e)
    {
        SaveExplorerView(); // the world being left, not the new one
        UnseenProblems = 0;
        RestoreExplorer();
        AttachLog();
    }

    private void RestoreExplorer()
    {
        _explorerWorld = _shell.World.WorldId;
        _shell.Explorer.RestoreCollapsed(ExplorerCollapsed(_explorerWorld));
        var saved = ExplorerView(_explorerWorld);
        _shell.Explorer.RestoreView(saved is not null && Enum.TryParse<ExplorerTab>(saved.Tab, out var tab) ? tab : ExplorerTab.Objects, saved?.Scroll ?? 0);
    }

    private void OnExplorerTabChanged(object? sender, EventArgs e) => SaveExplorerView();

    private void OnExplorerCollapsedChanged(object? sender, EventArgs e) =>
        SaveExplorerCollapsed(_shell.World.WorldId, _shell.Explorer.CollapsedKeysToSave());

    private void AttachLog()
    {
        if (_log is not null)
            _log.EntryAdded -= OnEntryAdded;
        _log = _shell.World.Diagnostics;
        _log.EntryAdded += OnEntryAdded;
    }

    // Entries may be logged from background threads.
    private void OnEntryAdded(DiagnosticEntry entry)
    {
        if (entry.Severity < DiagnosticSeverity.Warning)
            return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (DeveloperCollapsed || DeveloperTab != DeveloperTab.Diagnostics)
                UnseenProblems++;
        });
    }

    public void Dispose()
    {
        _shell.WorldReplaced -= OnWorldReplaced;
        _shell.Explorer.CollapsedChanged -= OnExplorerCollapsedChanged;
        _shell.Explorer.TabChanged -= OnExplorerTabChanged;
        if (_log is not null)
            _log.EntryAdded -= OnEntryAdded;
    }
}
