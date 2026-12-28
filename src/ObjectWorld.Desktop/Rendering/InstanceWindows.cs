using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The windows of the running app instances (Spec 12 §4), shown on the host's canvas without being
/// host world objects: not in its explorer, not saved, invisible to its scripts. Each is a real
/// Window in a private "chrome" world, drawn by <see cref="WindowView"/>, so it moves, resizes,
/// minimizes, maximizes and closes like any other; its client area shows the instance's desktop
/// through a shell of its own.
/// </summary>
public sealed class InstanceWindows : IDisposable
{
    /// <summary>How far each new window is shifted from the previous one.</summary>
    public const double Cascade = 24;

    // Clear of the left edge, where launchers and minimized windows' icons sit.
    private const double CascadeLeft = 200;
    private const double CascadeTop = 40;
    private const int CascadeSlots = 10;

    private readonly ShellViewModel _host;
    private readonly ScriptingViewModel _scripting;
    private readonly RendererRegistry _renderers;
    private readonly WorldViewHost _hostViews;
    private readonly TimeProvider? _time;
    private readonly WorldRuntime _chrome;
    private readonly ShellViewModel _chromeShell;
    private readonly List<InstanceWindow> _windows = [];
    private int _cascadeIndex;

    public InstanceWindows(ShellViewModel host, ScriptingViewModel scripting, RendererRegistry renderers, WorldViewHost hostViews, TimeProvider? time = null)
    {
        _host = host;
        _scripting = scripting;
        _renderers = renderers;
        _hostViews = hostViews;
        _time = time;
        _chrome = WorldRuntime.CreateNew(host.Dispatcher);
        _chromeShell = new ShellViewModel(() => _chrome) { Mode = CanvasMode.Interact };
        _chromeShell.CancellableEventRaiser = RaiseClosingAsync;
        _chromeShell.TaskbarSource = () => host.TaskbarOn;
        host.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.TaskbarOn))
                _chromeShell.NotifyTaskbarChanged();
        };
        _chrome.Changed += OnChromeChanged;
        scripting.AppLaunched += OnLaunched;
        scripting.AppClosed += OnClosed;
        scripting.AppActivated += OnActivated;
        // After the host's views, which rebuild first and drop whatever else was on their canvases.
        host.WorldReplaced += OnWorldReplaced;
        host.WorldChanged += OnHostChanged;
    }

    /// <summary>The open instance windows, oldest first.</summary>
    public IReadOnlyList<InstanceWindow> All => _windows;

    public InstanceWindow? For(AppInstance instance) => _windows.FirstOrDefault(w => w.Instance == instance);

    private void OnLaunched(AppInstance instance)
    {
        if (_host.DocumentWorld.TryGetSnapshot(instance.AppId) is not { } app)
            return;
        var offset = Cascade * (_cascadeIndex++ % CascadeSlots);
        double Number(string key) => app.GetProperty(key).AsDouble();
        var created = _chrome.Execute(new CreateObjectCommand(TypeKeys.Window, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(instance.Title),
            [PropertyKeys.Icon] = app.GetProperty(PropertyKeys.Icon),
            [PropertyKeys.X] = WorldValue.Of(CascadeLeft + offset),
            [PropertyKeys.Y] = WorldValue.Of(CascadeTop + offset),
            [PropertyKeys.Width] = WorldValue.Of(Math.Max(Number(PropertyKeys.WindowWidth), Number(PropertyKeys.MinWindowWidth))),
            [PropertyKeys.Height] = WorldValue.Of(Math.Max(Number(PropertyKeys.WindowHeight), Number(PropertyKeys.MinWindowHeight))),
            [PropertyKeys.MinWidth] = app.GetProperty(PropertyKeys.MinWindowWidth),
            [PropertyKeys.MinHeight] = app.GetProperty(PropertyKeys.MinWindowHeight),
            [PropertyKeys.CloseAction] = WorldValue.Of(CloseActions.Delete),
        }));
        if (created.ObjectId is not { } id)
        {
            _host.ReportError($"Could not open a window for {instance.Title}: {created.Error}", instance.AppId);
            _scripting.Apps?.Close(instance);
            return;
        }
        var view = (WindowView)_renderers.Create(_chromeShell, _chrome.GetSnapshot(id));
        var window = new InstanceWindow(this, instance, id, view, CreateShell(instance));
        _windows.Add(window);
        Attach(window);
        ApplyAll();
    }

    /// <summary>The shell that shows an instance's world: always in interact mode, with the instance's own scripting.</summary>
    private ShellViewModel CreateShell(AppInstance instance)
    {
        var shell = new ShellViewModel(() => instance.World) { Mode = CanvasMode.Interact, HostWorld = _host.DocumentWorld, HostApp = instance.AppId, MountChoices = _host.MountChoices, OwnFolders = () => _host.OwnFolders(), TestMounts = _host.TestMounts };
        shell.SetTrustSource(() => instance.Session.Trusted, () => instance.Session.SafeMode);
        shell.ObjectEventRaised += (_, e) =>
        {
            if (instance.IsClosed)
                return;
            if (e.Data is null)
                instance.Session.Behaviors.Raise(e.Target, e.Slot);
            else
                instance.Session.Behaviors.Events.Raise(e.Target, e.Slot, e.Data);
        };
        shell.CancellableEventRaiser = (target, slot) => instance.Session.Behaviors.RaiseCancellableAsync(target, slot);
        instance.Session.Clocks.Ticked += shell.PublishClockTick;
        shell.BrowserDataFolder = _host.BrowserDataFolder;
        shell.UrlLauncher = _host.UrlLauncher;
        shell.FileServices = _host.FileServices;
        shell.WorldFolderProvider = () => _host.WorldFolder;
        return shell;
    }

    internal RendererRegistry Renderers => _renderers;
    internal TimeProvider? Time => _time;

    /// <summary>Puts a window on its app's launch target, or the host desktop. Not while an app is being edited.</summary>
    private void Attach(InstanceWindow window)
    {
        if (_host.IsEditingApp || _host.World.IsClosed)
            return;
        var canvas = _hostViews.DesktopCanvas;
        if (_host.World.TryGetSnapshot(window.Instance.AppId) is { } app &&
            app.References.TryGetValue(BuiltInTypes.LaunchTargetSlot.Name, out var target) &&
            _hostViews.Views.TryGetValue(target, out var targetView) && targetView.ChildHost is { } host)
            canvas = host;
        if (window.View.Parent == canvas)
            return;
        (window.View.Parent as Panel)?.Children.Remove(window.View);
        canvas.Children.Add(window.View);
    }

    private void OnWorldReplaced(object? sender, EventArgs e)
    {
        foreach (var window in _windows)
        {
            (window.View.Parent as Panel)?.Children.Remove(window.View);
            Attach(window);
        }
        ApplyAll();
    }

    // The host's views were reconciled (this handler runs after theirs): a launch target may have moved or gone.
    private void OnHostChanged(object? sender, WorldChange change)
    {
        if (change.Kind is not (WorldChangeKind.Deleted or WorldChangeKind.Reparented or WorldChangeKind.ReferencesChanged))
            return;
        foreach (var window in _windows)
            Attach(window);
    }

    private void OnChromeChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.Deleted && _windows.FirstOrDefault(w => w.Id == change.ObjectId) is { } closed)
        {
            // The user closed the window (its app agreed): the instance goes with it.
            Remove(closed);
            _scripting.Apps?.Close(closed.Instance);
            return;
        }
        ApplyAll();
    }

    private void ApplyAll()
    {
        foreach (var window in _windows)
        {
            if (_chrome.TryGetSnapshot(window.Id) is { } snapshot)
                window.View.Apply(snapshot);
        }
    }

    private Task<bool> RaiseClosingAsync(ObjectId windowId, string slot) =>
        _windows.FirstOrDefault(w => w.Id == windowId) is { Instance: { IsClosed: false } instance }
            ? instance.Session.Behaviors.RaiseCancellableAsync(instance.World.RootId, slot)
            : Task.FromResult(false);

    private void OnClosed(AppInstance instance)
    {
        if (For(instance) is not { } window)
            return;
        Remove(window);
        if (_chrome.Contains(window.Id))
            _chrome.Execute(new DeleteCommand(window.Id, Subtree: true));
    }

    private void OnActivated(AppInstance instance)
    {
        if (For(instance) is not { } window)
            return;
        window.View.RestoreFromIcon();
        window.View.BringToFront();
    }

    private void Remove(InstanceWindow window)
    {
        _windows.Remove(window);
        (window.View.Parent as Panel)?.Children.Remove(window.View);
        window.Dispose();
        if (_windows.Count == 0)
            _cascadeIndex = 0;
    }

    internal void SetTitle(ObjectId window, string title)
    {
        if (_chrome.Contains(window))
            _chrome.Execute(new SetPropertyCommand(window, PropertyKeys.Title, WorldValue.Of(title)));
    }

    public void Dispose()
    {
        _scripting.AppLaunched -= OnLaunched;
        _scripting.AppClosed -= OnClosed;
        _scripting.AppActivated -= OnActivated;
        _host.WorldReplaced -= OnWorldReplaced;
        _host.WorldChanged -= OnHostChanged;
        _chrome.Changed -= OnChromeChanged;
        foreach (var window in _windows.ToList())
            Remove(window);
        _chrome.Close();
    }
}

/// <summary>One instance's window and the views showing its desktop.</summary>
public sealed class InstanceWindow : IDisposable
{
    private readonly InstanceWindows _owner;
    private readonly ScrollViewer? _viewer;

    internal InstanceWindow(InstanceWindows owner, AppInstance instance, ObjectId id, WindowView view, ShellViewModel shell)
    {
        _owner = owner;
        Instance = instance;
        Id = id;
        View = view;
        Shell = shell;
        Content = new WorldViewHost(shell, owner.Renderers, owner.Time);
        view.ChildHost.Children.Add(Content.DesktopCanvas);
        // Until the window is laid out, the size the app was designed at.
        var width = Instance.Document.World.Desktop.GetProperty(PropertyKeys.Width).AsDouble();
        var height = Instance.Document.World.Desktop.GetProperty(PropertyKeys.Height).AsDouble();
        Content.Viewport = new Size(width, Math.Max(0, height - WindowView.TitleBarHeight));
        // The instance's desktop follows the window's client area.
        _viewer = view.ChildHost.Parent as ScrollViewer;
        if (_viewer is not null)
            _viewer.SizeChanged += OnClientSizeChanged;
        // Presses inside stay inside: the host's canvas and containers don't select or drag under them.
        view.AddHandler(InputElement.PointerPressedEvent, Swallow, RoutingStrategies.Bubble);
        instance.TitleChanged += OnTitleChanged;
        instance.WindowStateRequested += OnStateRequested;
        _banner = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE8, 0xA3)),
            Padding = new Thickness(8, 4),
            ZIndex = 1,
            Child = new TextBlock { Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap, FontSize = 12 },
            Width = Content.Viewport.Width,
        };
        view.ChildHost.Children.Add(_banner);
        instance.PolicyChanged += OnPolicyChanged;
        ShowPolicy();
        MenuButton = view.AddTitleButton("⋯", "App menu");
        MenuButton.Flyout = new MenuFlyout { Items = { DiagnosticsMenu() } };
    }

    /// <summary>The ⋯ button in the title bar.</summary>
    public Button MenuButton { get; }

    /// <summary>The instance's warnings and errors, which the host's panes don't show (Spec 12 §6).</summary>
    public IReadOnlyList<string> Problems() =>
    [
        .. Instance.World.Diagnostics.Entries
            .Where(e => e.Severity >= Core.Diagnostics.DiagnosticSeverity.Warning)
            .Reverse()
            .Take(MaxProblems)
            .Select(e => $"{e.Timestamp.ToLocalTime():t}  {e.Message}{(e.ExceptionSummary is { } x ? $" ({x})" : "")}"),
    ];

    private const int MaxProblems = 20;

    private MenuItem DiagnosticsMenu()
    {
        var menu = new MenuItem { Header = "_Diagnostics" };
        void Fill() => menu.ItemsSource = Problems() is { Count: > 0 } problems
            ? problems.Select(p => new MenuItem { Header = p }).ToArray()
            : [new MenuItem { Header = "No problems", IsEnabled = false }];
        Fill();
        menu.SubmenuOpened += (_, _) => Fill();
        return menu;
    }

    private void OnStateRequested(object? sender, string state) => View.SetState(state);

    private readonly Border _banner;

    /// <summary>The strip over the app's desktop while its behaviors are off; null while they run.</summary>
    public string? Banner => _banner.IsVisible ? ((TextBlock)_banner.Child!).Text : null;

    private void ShowPolicy()
    {
        var session = Instance.Session;
        _banner.IsVisible = !session.Trusted || session.SafeMode;
        ((TextBlock)_banner.Child!).Text = session.SafeMode
            ? "Safe mode: this app's behaviors are off."
            : "Untrusted: this app's behaviors are off until you trust the world.";
    }

    private void OnPolicyChanged(object? sender, EventArgs e)
    {
        ShowPolicy();
        Shell.RaiseTrustChanged();
    }

    public AppInstance Instance { get; }

    /// <summary>The window's object in the chrome world.</summary>
    internal ObjectId Id { get; }

    public WindowView View { get; }

    /// <summary>The shell over the instance's world.</summary>
    public ShellViewModel Shell { get; }

    /// <summary>The views of the instance's desktop.</summary>
    public WorldViewHost Content { get; }

    private static void Swallow(object? sender, PointerPressedEventArgs e) => e.Handled = true;

    private void OnClientSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (Instance.IsClosed || e.NewSize is not { Width: > 0, Height: > 0 })
            return;
        Content.Viewport = e.NewSize;
        _banner.Width = e.NewSize.Width;
    }

    private void OnTitleChanged(object? sender, EventArgs e) => _owner.SetTitle(Id, Instance.Title);

    public void Dispose()
    {
        Instance.TitleChanged -= OnTitleChanged;
        Instance.WindowStateRequested -= OnStateRequested;
        Instance.PolicyChanged -= OnPolicyChanged;
        if (_viewer is not null)
            _viewer.SizeChanged -= OnClientSizeChanged;
        Content.Dispose();
        View.Dispose();
    }
}
