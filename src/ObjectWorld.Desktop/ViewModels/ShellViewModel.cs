using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

public sealed record ObjectEvent(ObjectId Target, string Slot, WorldValue? Data = null);

/// <summary>
/// Host-owned shell state: the open world, selection and canvas mode. World state itself is never
/// held here; everything is read from and written to the runtime. Renderers see it as their
/// <see cref="IRenderContext"/>.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IRenderContext
{
    private const string Category = "shell";
    private const double CascadeStart = 40;
    private const double CascadeStep = 24;
    private const int CascadeSlots = 10;

    private readonly Func<WorldRuntime> _worldFactory;
    private WorldRuntime _world;
    private ObjectId? _selectedId;
    private CanvasMode _mode = CanvasMode.Design;
    private string? _statusMessage;
    private bool _statusIsError = true;
    private int _cascadeIndex;

    /// <summary>Set by the scripting side: the object-menu commands extensions declared for a type (Spec 40.16).</summary>
    public Func<string, IReadOnlyList<Extensibility.ObjectCommandDefinition>>? CommandsProvider { get; set; }

    public ShellViewModel(Func<WorldRuntime> worldFactory)
    {
        _worldFactory = worldFactory;
        _world = worldFactory();
        _world.Changed += OnWorldChanged;
        History = new UndoManager(() => _world);
        Explorer = new ExplorerViewModel(this);
        Inspector = new InspectorViewModel(this);
        SharedCode = new SharedCodeViewModel(this);
    }

    /// <summary>Undo and redo of the user's own edits; cleared when another world opens.</summary>
    public UndoManager History { get; }

    public WorldRuntime World => _world;
    public ExplorerViewModel Explorer { get; }
    public InspectorViewModel Inspector { get; }
    public SharedCodeViewModel SharedCode { get; }

    /// <summary>Changes from the current world, forwarded so views survive world replacement.</summary>
    public event EventHandler<WorldChange>? WorldChanged;

    /// <summary>Raised after a different world instance has been opened; views must rebuild.</summary>
    public event EventHandler? WorldReplaced;

    /// <summary>
    /// Raised when user input fires a behavior slot in interact mode (a button click). The scripting
    /// layer runs the behavior; with no subscriber the event is only logged.
    /// </summary>
    public event EventHandler<ObjectEvent>? ObjectEventRaised;

    public IReadOnlyList<ObjectTypeDefinition> PaletteTypes =>
        [.. _world.Types.All.Where(t => t.IsUserCreatable && !(IsEditingApp && IsHostOnly(t.Key))).OrderBy(t => t.IsVisual ? 0 : 1).ThenBy(t => t.DisplayName)];

    public ObjectId? SelectedId
    {
        get => _selectedId;
        set
        {
            if (value is { } id && !_world.Contains(id))
                value = null;
            if (SetField(ref _selectedId, value))
                OnPropertyChanged(nameof(SelectedSnapshot));
        }
    }

    public ObjectSnapshot? SelectedSnapshot => _selectedId is { } id ? _world.TryGetSnapshot(id) : null;

    public CanvasMode Mode
    {
        get => _mode;
        set => SetField(ref _mode, value);
    }

    public string? StatusMessage
    {
        get => _statusMessage;
        private set
        {
            // Every message is an error unless ShowStatus says otherwise.
            _statusIsError = true;
            SetField(ref _statusMessage, value);
        }
    }

    /// <summary>False when <see cref="StatusMessage"/> is information rather than an error.</summary>
    public bool StatusIsError => _statusIsError && _statusMessage is not null;

    void IRenderContext.ShowInfo(string message) => ShowStatus(message);

    CommandResult IRenderContext.RunUserEdit(WorldCommand command) => Run(command);

    /// <summary>Raises a cancellable slot (e.g. Closing); set by scripting. Null answers "not cancelled".</summary>
    public Func<ObjectId, string, Task<bool>>? CancellableEventRaiser { get; set; }

    Task<bool> IRenderContext.RaiseCancellableAsync(ObjectId target, string slot) =>
        CancellableEventRaiser?.Invoke(target, slot) ?? Task.FromResult(false);

    /// <summary>Shows a message in the status bar and logs it, as information or as an error.</summary>
    public void ShowStatus(string message, bool isError = false, string category = Category)
    {
        if (isError)
        {
            ReportError(message);
            return;
        }
        _world.Diagnostics.Log(DiagnosticSeverity.Info, category, message, _world.WorldId);
        _statusIsError = false;
        _statusMessage = message;
        OnPropertyChanged(nameof(StatusIsError));
        OnPropertyChanged(nameof(StatusMessage));
    }

    /// <summary>
    /// Executes a command as a user edit: recorded for undo. Failures are surfaced in the status bar
    /// and the diagnostics log rather than thrown.
    /// </summary>
    public CommandResult Run(WorldCommand command) => History.Execute(command, RunUnrecorded);

    /// <summary>
    /// Renderers call this both for design-mode edits (drag, resize: undoable) and for interact-mode
    /// input (typing into a text box, sorting a grid: using the world, not editing it).
    /// </summary>
    CommandResult IRenderContext.Run(WorldCommand command) => _mode == CanvasMode.Design ? Run(Snap(command)) : RunUnrecorded(command);

    /// <summary>Grid spacing for <see cref="SnapToGrid"/>, in pixels.</summary>
    public const double GridSize = 8;

    private bool _snapToGrid;

    /// <summary>When on, design-mode drags and resizes on the canvas land on an 8px grid.</summary>
    public bool SnapToGrid
    {
        get => _snapToGrid;
        set => SetField(ref _snapToGrid, value);
    }

    /// <summary>Rounds a canvas move or resize to the grid; any other command is left alone.</summary>
    private WorldCommand Snap(WorldCommand command)
    {
        if (!_snapToGrid || command is not SetPropertiesCommand set
            || !set.Values.Keys.All(k => k is PropertyKeys.X or PropertyKeys.Y or PropertyKeys.Width or PropertyKeys.Height))
            return command;
        return set with
        {
            Values = set.Values.ToDictionary(v => v.Key, v =>
            {
                var rounded = Math.Round(v.Value.AsDouble() / GridSize) * GridSize;
                return WorldValue.Of(v.Key is PropertyKeys.Width or PropertyKeys.Height ? Math.Max(GridSize, rounded) : rounded);
            }),
        };
    }

    /// <summary>Executes a command without recording it for undo, e.g. for extension panels.</summary>
    public CommandResult RunUnrecorded(WorldCommand command)
    {
        // Clear the previous message first: errors reported while this command's changes are being
        // published (e.g. a failing renderer) must survive the command's own success.
        StatusMessage = null;
        var result = _world.Execute(command);
        if (!result.Succeeded)
            ReportError(result.Error!);
        return result;
    }

    public void ReportError(string message, ObjectId? objectId = null)
    {
        StatusMessage = message;
        _world.Diagnostics.Log(DiagnosticSeverity.Warning, Category, message, _world.WorldId, objectId ?? _selectedId);
    }

    /// <summary>
    /// Creates an object from the palette. Visual objects go into the selected panel if there is one,
    /// otherwise onto the desktop, at a cascading position. Nonvisual objects go under the world root.
    /// </summary>
    /// <summary>
    /// Whether new and pasted visual objects go inside <paramref name="snapshot"/> when it is selected:
    /// true for the containers a user creates (panel, group box), not for the desktop.
    /// </summary>
    public bool IsDropContainer(ObjectSnapshot snapshot) =>
        _world.Types.TryGet(snapshot.TypeKey, out var type) && type.IsUserCreatable && type.Containment == ContainmentKind.Visual;

    /// <param name="at">Where a visual object is put (on the desktop), e.g. where a tool was dropped; null for the usual cascade.</param>
    /// <param name="inside">With <paramref name="at"/>: the container the point is in (a panel, say); null for the desktop.</param>
    public CommandResult CreateFromPalette(string typeKey, (double X, double Y)? at = null, ObjectId? inside = null)
    {
        if (!_world.Types.TryGet(typeKey, out var type))
            return CommandResult.Failure($"Unknown type '{typeKey}'.");
        if (IsEditingApp && IsHostOnly(typeKey))
            return CommandResult.Failure("An app can't contain another app.");
        if (typeKey == TypeKeys.App)
            return CreateAppWithLauncher();

        ObjectId? parent = null;
        Dictionary<string, WorldValue>? initial = null;
        if (type.IsVisual)
        {
            if (SelectedSnapshot is { } selected && IsDropContainer(selected))
                parent = selected.Id;
            if (at is { } point)
            {
                parent = inside; // dropped on the canvas: the desktop (or the container it was made in), at that spot
                initial = new() { [PropertyKeys.X] = WorldValue.Of(Math.Max(0, Math.Round(point.X))), [PropertyKeys.Y] = WorldValue.Of(Math.Max(0, Math.Round(point.Y))) };
            }
            else
            {
                var offset = CascadeStart + CascadeStep * (_cascadeIndex++ % CascadeSlots);
                initial = new() { [PropertyKeys.X] = WorldValue.Of(offset), [PropertyKeys.Y] = WorldValue.Of(offset) };
            }
            // Inside Tabs, new objects go on the page being shown.
            if (at is null && SelectedSnapshot is { TypeKey: TypeKeys.Tabs } tabs && parent == tabs.Id && type.Properties.ContainsKey(PropertyKeys.Tab))
                initial[PropertyKeys.Tab] = tabs.GetProperty(PropertyKeys.SelectedIndex);
        }

        var result = Run(new CreateObjectCommand(typeKey, ParentId: parent, InitialProperties: initial));
        if (result.Succeeded)
            SelectedId = result.ObjectId;
        return result;
    }

    public CommandResult? DeleteSelected()
    {
        if (_selectedId is not { } id)
            return null;
        var before = _world.CaptureSnapshot();
        var result = Run(new DeleteCommand(id, Subtree: true));
        if (result.Succeeded && FilesLeftBehind(before, id) is { } left)
            ShowStatus(left);
        return result;
    }

    /// <summary>What to say after deleting objects that are links to files: the files stay (Spec 41 §10).</summary>
    private static string? FilesLeftBehind(WorldSnapshot before, ObjectId id)
    {
        var files = new List<string>();
        void Walk(ObjectId at)
        {
            var obj = before.Objects[at];
            if (obj.LoadedFile is not null && Core.Files.LinkedFiles.Entry(before.Files, obj) is { } entry)
                files.Add(before.Files.PathOf(entry.Id));
            foreach (var child in obj.Children)
                Walk(child);
        }
        Walk(id);
        return files.Count switch
        {
            0 => null,
            1 => $"Deleted {before.Objects[id].Name ?? "the object"}. Its file {files[0]} is still there (Files pane).",
            var n => $"Deleted {before.Objects[id].Name ?? "the object"}. {n} files it used are still there (Files pane).",
        };
    }

    /// <summary>Where the file contents of a world in the library are, for pasting from it; null when there is no such world.</summary>
    public Func<Guid, Core.Files.IContentStore?>? ContentsOf { get; set; }

    public CommandResult? BringToFront() => Reorder(toFront: true);

    public CommandResult? SendToBack() => Reorder(toFront: false);

    private CommandResult? Reorder(bool toFront)
    {
        if (SelectedSnapshot is not { ParentId: { } parentId } selected)
            return null;
        var siblings = _world.GetSnapshot(parentId).Children.Length;
        return Run(new ReparentCommand(selected.Id, parentId, toFront ? siblings - 1 : 0));
    }

    /// <summary>Called by renderers when an object fires a slot in interact mode.</summary>
    public void RaiseObjectEvent(ObjectId target, string slot, WorldValue? data = null)
    {
        if (ObjectEventRaised is { } handlers)
        {
            handlers(this, new ObjectEvent(target, slot, data));
            return;
        }
        _world.Diagnostics.Log(DiagnosticSeverity.Info, Category,
            $"{slot} fired, but scripting is not attached.", _world.WorldId, target, slot);
    }

    /// <summary>The browser profile folder (Spec 11 §4); set at startup. Null (as in tests) starts no browser.</summary>
    public string? BrowserDataFolder { get; set; }

    /// <summary>Which folder of this computer each declared mount is (Spec 42 §4); in memory only unless the app gives another.</summary>
    public Hosting.MountChoices MountChoices { get; set; } = new(null);

    /// <summary>ObjectWorld's own folders in this run, which can't be mounted (Spec 42 §2).</summary>
    public Func<IReadOnlyList<string>> OwnFolders { get; set; } = () => [];

    private Func<bool> _trusted = () => true;
    private Func<bool> _safeMode = () => false;

    public bool IsTrusted => _trusted();

    public bool IsSafeMode => _safeMode();

    /// <summary>Where <see cref="IsTrusted"/> and <see cref="IsSafeMode"/> come from: the scripting session.</summary>
    public void SetTrustSource(Func<bool> trusted, Func<bool> safeMode)
    {
        _trusted = trusted;
        _safeMode = safeMode;
        RaiseTrustChanged();
    }

    /// <summary>Tells views that trust or safe mode may have changed.</summary>
    public void RaiseTrustChanged()
    {
        OnPropertyChanged(nameof(IsTrusted));
        OnPropertyChanged(nameof(IsSafeMode));
    }

    /// <summary>Supplies <see cref="WorldFolder"/>; set by the document, which knows where the world is stored.</summary>
    public Func<string?>? WorldFolderProvider { get; set; }

    public string? WorldFolder => WorldFolderProvider?.Invoke();

    /// <summary>
    /// Hands a checked http(s) link to the browser. Set at startup; null (as in tests) only logs the
    /// request, so nothing outside the app is started.
    /// </summary>
    public Action<Uri>? UrlLauncher { get; set; }

    /// <summary>True for absolute http and https URLs, the only links the app opens.</summary>
    public static bool IsWebUrl(string url, out Uri? uri) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>What File browser objects show files with; set by the window.</summary>
    public Rendering.FileServices? FileServices { get; set; }

    public bool OpenUrl(string url)
    {
        if (!IsWebUrl(url, out var uri))
        {
            ReportError($"Only http and https links can be opened, not '{url}'.");
            return false;
        }
        if (UrlLauncher is { } launch)
        {
            try
            {
                launch(uri!);
            }
            catch (Exception ex)
            {
                ReportError($"Could not open {uri}: {ex.Message}");
                return false;
            }
        }
        else
        {
            _world.Diagnostics.Log(DiagnosticSeverity.Info, Category, $"Would open {uri}, but no browser launcher is attached.", _world.WorldId);
        }
        return true;
    }

    /// <summary>Host-originated object events (clock ticks), raised on the dispatcher for renderers.</summary>
    public event EventHandler<HostObjectEvent>? HostEventRaised;

    public Extensibility.Data.IDataSource? GetDataSource(ObjectId id)
    {
        if (_world.IsClosed || !_world.Contains(id) || _world.RuntimeProvider is not { } provider)
            return null;
        try
        {
            return provider.GetRuntime(id) as Extensibility.Data.IDataSource;
        }
        catch (Exception ex) when (ex is WorldException or ObjectNotFoundException)
        {
            ReportError($"Could not connect to the data source: {ex.Message}", id);
            return null;
        }
    }

    public void PublishClockTick(ObjectId clock, DateTimeOffset utcNow) =>
        HostEventRaised?.Invoke(this, new HostObjectEvent(clock, SlotNames.Tick, utcNow));

    /// <summary>
    /// Whether the current world may run authored behavior as soon as it opens. True for worlds created
    /// in this session; false for worlds opened from a file until the user trusts them.
    /// </summary>
    public bool WorldTrustedOnOpen { get; private set; } = true;

    /// <summary>The dispatcher every world in this shell is owned by.</summary>
    public Core.Threading.IWorldDispatcher Dispatcher => _world.Dispatcher;

    /// <summary>Closes the current world and opens a fresh empty one.</summary>
    public void NewWorld() => ReplaceWorld(_worldFactory(), trusted: true);

    /// <summary>
    /// Closes the current world and shows <paramref name="world"/> instead. The old world is closed
    /// first, so its handles fail and scripts blocked on it are released before anything else runs.
    /// </summary>
    public void ReplaceWorld(WorldRuntime world, bool trusted)
    {
        ForgetMountTest();
        CloseAppEditor();
        _appHistories.Clear();
        _world.Changed -= OnWorldChanged;
        _world.Close();
        _world = world;
        WorldTrustedOnOpen = trusted;
        _world.Changed += OnWorldChanged;
        _cascadeIndex = 0;
        History.Clear();
        SelectedId = null;
        StatusMessage = null;
        LastSwitch = WorldSwitch.Replaced;
        OnPropertyChanged(nameof(World));
        OnPropertyChanged(nameof(PaletteTypes));
        NotifyTaskbarChanged();
        WorldReplaced?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Where the taskbar setting comes from when this shell isn't the document's (the chrome shell of instance windows).</summary>
    public Func<bool>? TaskbarSource { get; set; }

    /// <summary>Whether the world shows its taskbar (Spec 15): the root's <c>taskbar</c> setting, never while an app is edited.</summary>
    public bool TaskbarOn => TaskbarSource?.Invoke() ??
        (!IsEditingApp && DocumentWorld.TryGetSnapshot(DocumentWorld.RootId)?.GetProperty(PropertyKeys.Taskbar).AsBool() == true);

    /// <summary>Tells windows and the bar that <see cref="TaskbarOn"/> may have changed.</summary>
    public void NotifyTaskbarChanged() => OnPropertyChanged(nameof(TaskbarOn));

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.ObjectId == _selectedId)
        {
            if (change.Kind == WorldChangeKind.Deleted)
                SelectedId = null;
            else
                OnPropertyChanged(nameof(SelectedSnapshot));
        }
        if (change.ObjectId == _world.RootId && change.Kind == WorldChangeKind.PropertiesChanged)
            NotifyTaskbarChanged();
        WorldChanged?.Invoke(this, change);
        if (_app is { } edit)
            QueueFlush(edit);
        else
            DocumentChanged?.Invoke(this, change);
    }
}
