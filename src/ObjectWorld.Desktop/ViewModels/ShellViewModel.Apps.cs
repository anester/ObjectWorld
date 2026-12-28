using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Why <see cref="ShellViewModel.WorldReplaced"/> was raised.</summary>
public enum WorldSwitch
{
    /// <summary>Another world was opened; the old one is closed.</summary>
    Replaced,

    /// <summary>The app editor opened: <see cref="ShellViewModel.World"/> is now an app's own world.</summary>
    EnteredApp,

    /// <summary>The app editor closed: <see cref="ShellViewModel.World"/> is the host world again.</summary>
    LeftApp,
}

/// <summary>
/// The app editor (Spec 12 §3): a two-level document stack. While an app is being edited,
/// <see cref="World"/> is a runtime restored from its app document, so the canvas, explorer,
/// inspector and ribbon work on it as on any world. Its changes are written back to the App object
/// in the host world, which is what gets saved.
/// </summary>
public sealed partial class ShellViewModel
{
    private sealed class AppEdit(WorldRuntime host, ObjectId app, string workspace)
    {
        public WorldRuntime Host { get; } = host;
        public ObjectId App { get; } = app;
        public string Workspace { get; set; } = workspace;
        public long WrittenRevision { get; set; }
        public bool WorkspaceDirty { get; set; }
        public bool FlushQueued { get; set; }

        /// <summary>Running the app (F5): nothing it changes is written back.</summary>
        public bool Running { get; set; }
    }

    private AppEdit? _app;

    /// <summary>Saving apps to the app library, inserting and updating them (Spec 16); set by the main window.</summary>
    public AppSharingViewModel? AppSharing { get; set; }

    /// <summary>Launches an app of the open world; set by scripting, which runs the instances.</summary>
    public Func<ObjectId, bool>? AppLauncher { get; set; }

    /// <summary>Types that mean nothing inside an app: apps don't nest, so there is nothing to launch.</summary>
    private static bool IsHostOnly(string typeKey) => typeKey is TypeKeys.App or TypeKeys.AppLauncher;

    /// <summary>Insert → App: the app and a launcher for it, as one undo step (Spec 12 §5).</summary>
    private CommandResult CreateAppWithLauncher()
    {
        using var group = History.BeginGroup("Create app");
        var app = Run(new CreateObjectCommand(TypeKeys.App));
        if (app.ObjectId is not { } appId)
            return app;
        if (CreateFromPalette(TypeKeys.AppLauncher).ObjectId is { } launcher)
            Run(new SetReferenceCommand(launcher, BuiltInTypes.LaunchedAppSlot.Name, appId));
        SelectedId = appId;
        return app;
    }

    /// <summary>Each app's undo history, kept while the host world is open.</summary>
    private readonly Dictionary<ObjectId, UndoHistory> _appHistories = [];

    private UndoHistory? _hostHistory;

    /// <summary>The world that is saved: the host world, whether or not an app is being edited.</summary>
    public WorldRuntime DocumentWorld => _app?.Host ?? _world;

    /// <summary>The App object (in <see cref="DocumentWorld"/>) being edited, or null.</summary>
    public ObjectId? EditingAppId => _app?.App;

    public bool IsEditingApp => _app is not null;

    /// <summary>The edited app's workspace text, or null when no app is being edited.</summary>
    public string? AppWorkspaceText => _app?.Workspace;

    /// <summary>Why <see cref="WorldReplaced"/> was last raised.</summary>
    public WorldSwitch LastSwitch { get; private set; }

    /// <summary>Changes to <see cref="DocumentWorld"/>, including while an app is being edited.</summary>
    public event EventHandler<WorldChange>? DocumentChanged;

    /// <summary>"World title › App title" while an app is being edited.</summary>
    public (string World, string App)? AppBreadcrumb =>
        _app is { } edit && edit.Host.TryGetSnapshot(edit.App) is { } app
            ? (edit.Host.GetSnapshot(edit.Host.RootId).GetProperty(PropertyKeys.Title).AsString(),
                app.GetProperty(PropertyKeys.Title).AsString())
            : null;

    /// <summary>The instance window's size for the edited app, or null.</summary>
    public (double Width, double Height)? AppWindowSize =>
        _app is { } edit && edit.Host.TryGetSnapshot(edit.App) is { } app
            ? (app.GetProperty(PropertyKeys.WindowWidth).AsDouble(), app.GetProperty(PropertyKeys.WindowHeight).AsDouble())
            : null;

    /// <summary>The smallest window the app editor's resize grip makes.</summary>
    public const double MinAppWindowWidth = 200, MinAppWindowHeight = 150;

    /// <summary>Sets the size the edited app is designed at and its window opens at.</summary>
    public void ResizeAppWindow(double width, double height)
    {
        if (_app is not { Running: false } edit)
            return;
        var w = WorldValue.Of(Math.Max(MinAppWindowWidth, Math.Round(width)));
        var h = WorldValue.Of(Math.Max(MinAppWindowHeight, Math.Round(height)));
        var result = edit.Host.Execute(new SetPropertiesCommand(edit.App, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.WindowWidth] = w,
            [PropertyKeys.WindowHeight] = h,
        }));
        if (!result.Succeeded)
        {
            ReportError($"The app's window can't be resized: {result.Error}");
            return;
        }
        _world.Execute(new SetPropertiesCommand(_world.DesktopId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Width] = w,
            [PropertyKeys.Height] = h,
        }));
    }

    /// <summary>Set for an app's instance: the world it is in.</summary>
    public WorldRuntime? HostWorld { get; init; }

    /// <summary>Set for an app's instance: its App object in <see cref="HostWorld"/>.</summary>
    public ObjectId? HostApp { get; init; }

    /// <summary>Who declares the mounts that are shown: the app of an instance or of the app editor, or the world. An instance whose app isn't known gets none, never the world's.</summary>
    internal (WorldRuntime? World, ObjectId? App) MountOwner =>
        HostWorld is { } host ? HostApp is { } app ? (host, app) : (null, null) : _app is { } edited ? (edited.Host, edited.App) : (_world, null);

    /// <summary>The world whose files a File browser shows (Spec 41 §9): in an app, the world the app is in. Only the host's own views may use it, and only as far as the app's <c>WorldFiles</c> allows.</summary>
    internal WorldRuntime FilesWorld => HostWorld ?? _app?.Host ?? _world;

    /// <summary>Opens the app editor on an App object of the open world. False when it can't be edited.</summary>
    public bool EditApp(ObjectId appId)
    {
        if (_app is not null || _world.TryGetSnapshot(appId) is not { App: { } document } app)
            return false;
        var host = _world;
        WorldRuntime inner;
        try
        {
            inner = WorldRuntime.Restore(document.World, host.Dispatcher, host.Types, host.Handles);
            inner.Contents = host.Contents;
            inner.WorldFiles = Hosting.AppHost.AccessFor(host, appId);
            inner.FileLimits = host.FileLimits;
        }
        catch (InvalidWorldException ex)
        {
            ReportError($"Could not open the app: {ex.Message}", appId);
            return false;
        }

        WorldTrustedOnOpen = IsTrusted;
        _app = new AppEdit(host, appId, document.WorkspaceText) { WrittenRevision = inner.PersistentRevision };
        host.Changed -= OnWorldChanged;
        host.Changed += OnHostChangedWhileEditing;
        _hostHistory = History.Swap(_appHistories.GetValueOrDefault(appId));
        Switch(inner, WorldSwitch.EnteredApp);

        // The app is designed at its instance window's size, and its desktop always fills that window.
        inner.Execute(new SetPropertyCommand(inner.RootId, PropertyKeys.DesktopSize, WorldValue.Of(DesktopSizes.Stretch)));
        inner.Execute(new SetPropertiesCommand(inner.DesktopId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Width] = app.GetProperty(PropertyKeys.WindowWidth),
            [PropertyKeys.Height] = app.GetProperty(PropertyKeys.WindowHeight),
        }));
        return true;
    }

    /// <summary>Back to world: writes the app back and shows the host world again, with the App selected.</summary>
    public void CloseAppEditor()
    {
        if (_app is not { } edit)
            return;
        _world.FlushFiles(closing: true);
        FlushAppEdits();
        var inner = _world;
        inner.Changed -= OnWorldChanged;
        inner.Close();
        edit.Host.Changed -= OnHostChangedWhileEditing;
        _appHistories[edit.App] = History.Swap(_hostHistory);
        _hostHistory = null;
        _app = null;
        Switch(edit.Host, WorldSwitch.LeftApp);
        SelectedId = edit.App;
    }

    /// <summary>The file contents that undoing could bring back: in the document's history, and in each edited app's.</summary>
    public IEnumerable<Core.Files.ContentRef> UndoableContents() =>
        History.NamedContents()
            .Concat(_hostHistory is { } host ? UndoManager.NamedContents(host) : [])
            .Concat(_appHistories.Values.SelectMany(UndoManager.NamedContents))
            .Concat(_untested is { } was ? [.. UndoManager.NamedContents(was.History), .. was.AppHistories.Values.SelectMany(UndoManager.NamedContents)] : []);

    private void Switch(WorldRuntime world, WorldSwitch why)
    {
        _world = world;
        world.Changed += OnWorldChanged;
        _cascadeIndex = 0;
        _selectedId = null;
        OnPropertyChanged(nameof(SelectedId));
        OnPropertyChanged(nameof(SelectedSnapshot));
        StatusMessage = null;
        LastSwitch = why;
        OnPropertyChanged(nameof(World));
        OnPropertyChanged(nameof(IsEditingApp));
        NotifyTaskbarChanged();
        OnPropertyChanged(nameof(PaletteTypes));
        WorldReplaced?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Run (F5) in the app editor: from here until <see cref="EndAppRun"/>, the app runs as one
    /// instance whose changes are thrown away.
    /// </summary>
    public void BeginAppRun()
    {
        if (_app is not { } edit)
            return;
        _world.FlushFiles();
        FlushAppEdits();
        edit.Running = true;
    }

    /// <summary>Back to editing: the app is shown again as it was before it ran.</summary>
    public void EndAppRun()
    {
        if (_app is not { Running: true } edit)
            return;
        CloseAppEditor();
        EditApp(edit.App);
    }

    /// <summary>Run mode's Reload for an app: starts it again from its document.</summary>
    public void RestartAppRun()
    {
        if (_app is not { Running: true })
            return;
        EndAppRun();
        BeginAppRun();
    }

    /// <summary>Records the edited app's workspace text, to be saved with the app.</summary>
    public void SetAppWorkspace(string text)
    {
        if (_app is not { } edit || edit.Workspace == text)
            return;
        edit.Workspace = text;
        edit.WorkspaceDirty = true;
        QueueFlush(edit);
    }

    /// <summary>Has the open file editors write what was typed (Spec 41 §7), in the app being edited and in the world.</summary>
    public void FlushFileEdits(bool closing = false)
    {
        if (!_world.IsClosed)
            _world.FlushFiles(closing: closing);
        if (DocumentWorld != _world && !DocumentWorld.IsClosed)
            DocumentWorld.FlushFiles(closing: closing);
    }

    /// <summary>
    /// Writes the app editor's changes into the App object now. Edits are otherwise written shortly
    /// after they happen; saving calls this first.
    /// </summary>
    public void FlushAppEdits()
    {
        if (_app is not { } edit || _world.IsClosed || edit.Host.IsClosed)
            return;
        edit.FlushQueued = false;
        if (edit.Running)
            return;
        var snapshot = _world.CaptureSnapshot();
        if (snapshot.PersistentRevision == edit.WrittenRevision && !edit.WorkspaceDirty)
            return;
        edit.WrittenRevision = snapshot.PersistentRevision;
        edit.WorkspaceDirty = false;
        var result = edit.Host.Execute(new SetAppDocumentCommand(edit.App, new AppDocument(snapshot, edit.Workspace)));
        if (!result.Succeeded)
            ReportError($"The app's changes can't be saved: {result.Error}");
    }

    private void QueueFlush(AppEdit edit)
    {
        if (edit.FlushQueued)
            return;
        edit.FlushQueued = true;
        edit.Host.Dispatcher.Post(() =>
        {
            if (_app == edit)
                FlushAppEdits();
        });
    }

    private void OnHostChangedWhileEditing(object? sender, WorldChange change)
    {
        DocumentChanged?.Invoke(this, change);
        // A host script or behavior deleted the app being edited: there is nothing left to edit.
        if (_app is { } edit && change.ObjectId == edit.App && change.Kind == WorldChangeKind.Deleted)
            edit.Host.Dispatcher.Post(() =>
            {
                if (_app == edit)
                    CloseAppEditor();
            });
    }
}
