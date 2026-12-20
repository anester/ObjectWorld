using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// Keeps the desktop canvas in step with the runtime. Structural changes reconcile the view tree
/// against a fresh snapshot; property changes update only the affected view. Views for deleted
/// objects are removed and disposed.
/// </summary>
public sealed class WorldViewHost : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly RendererRegistry _renderers;
    private readonly Dictionary<ObjectId, ObjectView> _views = [];

    private readonly ITimer _resizedTimer;
    private Avalonia.Size _viewport;
    private (double Width, double Height)? _pendingResized;
    private (double Width, double Height)? _lastResized;

    /// <param name="time">Drives the debounce of the desktop's <c>Resized</c> slot (tests pass a fake).</param>
    public WorldViewHost(ShellViewModel shell, RendererRegistry renderers, TimeProvider? time = null)
    {
        _shell = shell;
        _renderers = renderers;
        _resizedTimer = (time ?? TimeProvider.System).CreateTimer(_ => _shell.Dispatcher.Post(RaiseResized), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        DesktopCanvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xEF)) };
        DesktopCanvas.PointerPressed += OnDesktopPressed;
        // Handled events too: a right-click must select what was hit however the control reacts to it (Spec 33 §1).
        DesktopCanvas.AddHandler(InputElement.PointerPressedEvent, OnPointerPressedTunnel, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        DesktopCanvas.ContextMenu = BuildContextMenu();
        // Named for UI Automation, so checks can read the desktop's size on screen (Spec 8 §5).
        Avalonia.Automation.AutomationProperties.SetName(DesktopCanvas, "Desktop");
        Avalonia.Automation.AutomationProperties.SetAccessibilityView(DesktopCanvas, Avalonia.Automation.AccessibilityView.Control);
        _shell.WorldChanged += OnWorldChanged;
        _shell.WorldReplaced += OnWorldReplaced;
        Rebuild();
    }

    public Canvas DesktopCanvas { get; }

    /// <summary>The shared right-click menu of objects (Spec 30); set by the window once editing is wired.</summary>
    public ObjectMenu? ObjectMenu { get; set; }

    public IReadOnlyDictionary<ObjectId, ObjectView> Views => _views;

    /// <summary>
    /// Whether the object overlaps a shown native surface such as a browser (Spec 11 §3), so it is
    /// hidden behind it in interact mode. Containers holding the surface don't count.
    /// </summary>
    public bool IsBehindNativeSurface(ObjectId id)
    {
        if (!_views.TryGetValue(id, out var view) || view.IsNativeSurface || !view.IsEffectivelyVisible || DesktopBounds(view) is not { } mine)
            return false;
        foreach (var surface in _views.Values)
        {
            if (!surface.IsNativeSurface || !surface.IsEffectivelyVisible || surface.GetVisualAncestors().Contains(view))
                continue;
            if (DesktopBounds(surface) is { } other && mine.Intersect(other) is { Width: > 0, Height: > 0 })
                return true;
        }
        return false;
    }

    /// <summary>Where a view is on the desktop canvas, from its container's position and its own bounds there.</summary>
    private Avalonia.Rect? DesktopBounds(ObjectView view)
    {
        var bounds = view.ActualBounds;
        if (view.GetVisualParent() is not Avalonia.Visual parent || Avalonia.VisualExtensions.TranslatePoint(parent, new Avalonia.Point(bounds.X, bounds.Y), DesktopCanvas) is not { } origin)
            return null;
        return new Avalonia.Rect(origin, new Avalonia.Size(bounds.Width, bounds.Height));
    }

    private ObjectId? _menuTarget;
    private ObjectId? _menuContainer;
    private (double X, double Y)? _menuPoint;

    /// <summary>
    /// A right-click selects the topmost object under the pointer, in either mode, and remembers where it was and in
    /// which container, for the menu that opens next (Spec 33 §1, §2).
    /// </summary>
    private void OnPointerPressedTunnel(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(DesktopCanvas).Properties.IsRightButtonPressed)
            return;
        // A running app is its own world drawn inside this canvas, and a view can outlive its object for a moment:
        // only a view whose object is in this world counts, otherwise the nearest one around it that is.
        var hit = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ObjectView>(includeSelf: true);
        while (hit is not null && !_shell.World.Contains(hit.Id))
            hit = (hit.GetVisualParent() as Avalonia.Visual)?.FindAncestorOfType<ObjectView>(includeSelf: true);
        _menuTarget = hit?.Id;
        _menuContainer = hit?.ChildHost is not null && _shell.IsDropContainer(_shell.World.GetSnapshot(hit.Id)) ? hit.Id : null;
        var at = e.GetPosition(_menuContainer is { } c && _views.TryGetValue(c, out var view) ? view.ChildHost : DesktopCanvas);
        _menuPoint = (at.X, at.Y);
        if (hit is not null)
            _shell.SelectedId = hit.Id;
        else if (_shell.Mode == CanvasMode.Design)
            _shell.SelectedId = null;
    }

    /// <summary>
    /// The right-click menu (Spec 33): the object under the pointer (or the selected one, from the keyboard), with
    /// Dock where it has one; on empty desktop, Paste and Add here.
    /// </summary>
    public IReadOnlyList<MenuEntry> MenuEntries()
    {
        if (ObjectMenu is not { } menu)
            return [];
        var target = _menuTarget ?? _shell.SelectedId;
        if (target is { } id && _shell.World.Contains(id))
            return menu.For(id, _menuContainer == id ? _menuPoint : null);
        return menu.ForCanvas(_menuPoint);
    }

    /// <summary>The context menu on the desktop and the objects: the shared object menu, then Dock where it applies (Spec 9 §5).</summary>
    private ContextMenu BuildContextMenu()
    {
        var items = DockModes.All.Select(mode =>
        {
            var item = new MenuItem { Header = char.ToUpperInvariant(mode[0]) + mode[1..], ToggleType = MenuItemToggleType.Radio, Tag = mode };
            item.Click += (_, _) => SetDock(mode);
            return item;
        }).ToList();
        var dock = new MenuItem { Header = "_Dock", ItemsSource = items };
        var menu = new ContextMenu();
        menu.Opening += (_, e) =>
        {
            var entries = ObjectWorld.Desktop.Views.MenuEntryItems.Create(MenuEntries());
            var onObject = (_menuTarget ?? _shell.SelectedId) is { } id && _shell.World.Contains(id);
            _menuTarget = null; // the next opening without a click (the keyboard) uses the selection
            var current = onObject ? SelectedDock() : null;
            if (current is not null)
            {
                foreach (var item in items)
                    item.IsChecked = (string)item.Tag! == current;
                if (entries.Count > 0)
                    entries.Add(new Separator());
                entries.Add(dock);
            }
            e.Cancel = entries.Count == 0;
            menu.ItemsSource = entries;
        };
        return menu;
    }

    /// <summary>The selected object's <c>dock</c>, or null when it has none: only the Dock item is missing then, not the menu.</summary>
    public string? SelectedDock() =>
        _shell.SelectedSnapshot is { } selected &&
        selected.Properties.TryGetValue(PropertyKeys.Dock, out var dock) ? dock.AsString() : null;

    /// <summary>Context menu → Dock → <paramref name="mode"/> for the selected object.</summary>
    public bool SetDock(string mode) =>
        SelectedDock() is not null && _shell.SelectedId is { } id &&
        _shell.Run(new Core.Commands.SetPropertyCommand(id, PropertyKeys.Dock, Core.Values.WorldValue.Of(mode))).Succeeded;

    /// <summary>Opens the menu for the selected object, e.g. from the Menu key or Shift+F10 (Spec 33 §1).</summary>
    public bool OpenMenuForSelection()
    {
        if (_shell.SelectedId is not { } id || !_views.TryGetValue(id, out var view))
            return false;
        _menuTarget = id;
        _menuContainer = null;
        _menuPoint = null;
        DesktopCanvas.ContextMenu?.Open(view);
        return true;
    }

    private void OnDesktopPressed(object? sender, PointerPressedEventArgs e)
    {
        // Only reached when no object view handled the press: clicking empty desktop clears selection.
        if (_shell.Mode == CanvasMode.Design && e.GetCurrentPoint(DesktopCanvas).Properties.IsLeftButtonPressed)
            _shell.SelectedId = null;
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        switch (change.Kind)
        {
            case WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Reparented or WorldChangeKind.ChildrenChanged:
                Reconcile();
                break;
            case WorldChangeKind.PropertiesChanged when change.ObjectId == _shell.World.DesktopId || change.ObjectId == _shell.World.RootId:
                ApplyDesktop(_shell.World.GetSnapshot(_shell.World.DesktopId));
                DockHost.For(DesktopCanvas)?.Arrange(); // padding
                break;
            case WorldChangeKind.PropertiesChanged or WorldChangeKind.ReferencesChanged when _views.TryGetValue(change.ObjectId, out var view):
                view.Apply(_shell.World.GetSnapshot(change.ObjectId));
                // Docking (Spec 9): the object's own dock or size moves its siblings; padding moves its children.
                DockHost.For(view.Parent as Avalonia.Controls.Canvas)?.Arrange();
                DockHost.For(view.ChildHost)?.Arrange();
                break;
        }
    }

    private void OnWorldReplaced(object? sender, EventArgs e)
    {
        (_pendingResized, _lastResized) = (null, null);
        Rebuild();
    }

    private void Rebuild()
    {
        foreach (var view in _views.Values)
            view.Dispose();
        _views.Clear();
        DesktopCanvas.Children.Clear();
        Reconcile();
    }

    public void Reconcile()
    {
        var snapshot = _shell.World.CaptureSnapshot();
        ApplyDesktop(snapshot.Desktop);

        var live = new HashSet<ObjectId>();
        ReconcileChildren(snapshot, snapshot.DesktopId, DesktopCanvas, live);

        foreach (var (id, view) in _views.Where(v => !live.Contains(v.Key)).ToList())
        {
            (view.Parent as Panel)?.Children.Remove(view);
            view.Dispose();
            _views.Remove(id);
        }
    }

    private void ReconcileChildren(WorldSnapshot snapshot, ObjectId parentId, Canvas host, HashSet<ObjectId> live)
    {
        var children = snapshot.Objects[parentId].Children;
        for (var i = 0; i < children.Length; i++)
        {
            var obj = snapshot.Objects[children[i]];
            if (!_shell.World.Types.Get(obj.TypeKey).IsVisual)
                continue;

            live.Add(obj.Id);
            if (!_views.TryGetValue(obj.Id, out var view))
                _views[obj.Id] = view = _renderers.Create(_shell, obj);
            if (view.Parent != host)
            {
                (view.Parent as Panel)?.Children.Remove(view);
                host.Children.Add(view);
            }
            view.ZIndex = i;
            view.Apply(obj);

            if (view.ChildHost is { } childHost)
                ReconcileChildren(snapshot, obj.Id, childHost, live);
        }
        DockHost.Attach(host, () => _shell.World, parentId).Arrange();
    }

    /// <summary>
    /// The canvas viewport the desktop is shown in. While the world's <c>desktopSize</c> is stretch the
    /// desktop takes this size (never less than its minimum), without changing the world.
    /// </summary>
    public Avalonia.Size Viewport
    {
        get => _viewport;
        set
        {
            if (_viewport == value)
                return;
            _viewport = value;
            if (!_shell.World.IsClosed)
                ApplyDesktop(_shell.World.GetSnapshot(_shell.World.DesktopId));
        }
    }

    /// <summary>True while the world's desktop stretches to <see cref="Viewport"/>.</summary>
    public bool Stretches => !_shell.World.IsClosed &&
        DesktopSizing.Stretches(_shell.World.GetSnapshot(_shell.World.RootId).GetProperty(PropertyKeys.DesktopSize).AsString());

    private void ApplyDesktop(ObjectSnapshot desktop)
    {
        var world = _shell.World;
        var mode = world.GetSnapshot(world.RootId).GetProperty(PropertyKeys.DesktopSize).AsString();
        var (width, height) = DesktopSizing.ActualSize(mode,
            desktop.GetProperty(PropertyKeys.Width).AsDouble(), desktop.GetProperty(PropertyKeys.Height).AsDouble(),
            desktop.GetProperty(PropertyKeys.MinWidth).AsDouble(), desktop.GetProperty(PropertyKeys.MinHeight).AsDouble(),
            _viewport.Width, _viewport.Height);
        DesktopCanvas.Width = width;
        DesktopCanvas.Height = height;
        var stretches = DesktopSizing.Stretches(mode);
        world.DesktopActualSize = stretches ? new Core.Handles.DesktopActualSize(width, height) : null;
        if (!stretches)
            return;
        if (_lastResized == (width, height))
        {
            _pendingResized = null; // back to the size last reported before it settled
            _resizedTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        else if (_pendingResized != (width, height))
        {
            _pendingResized = (width, height);
            _resizedTimer.Change(DesktopSizing.ResizedDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>The desktop's <c>Resized</c> slot, once the size has settled; only in interact mode, where behaviors run.</summary>
    private void RaiseResized()
    {
        if (_pendingResized is not { } size || _shell.World.IsClosed)
            return;
        _pendingResized = null;
        _lastResized = size;
        if (_shell.Mode != CanvasMode.Interact || !Stretches)
            return;
        _shell.RaiseObjectEvent(_shell.World.DesktopId, SlotNames.Resized, Core.Values.WorldValue.Map(
        [
            new("width", Core.Values.WorldValue.Of(size.Width)),
            new("height", Core.Values.WorldValue.Of(size.Height)),
        ]));
    }

    public void Dispose()
    {
        _resizedTimer.Dispose();
        _shell.WorldChanged -= OnWorldChanged;
        _shell.WorldReplaced -= OnWorldReplaced;
        foreach (var view in _views.Values)
            view.Dispose();
        _views.Clear();
    }
}
