using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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

    public WorldViewHost(ShellViewModel shell, RendererRegistry renderers)
    {
        _shell = shell;
        _renderers = renderers;
        DesktopCanvas = new Canvas { Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE9, 0xEF)) };
        DesktopCanvas.PointerPressed += OnDesktopPressed;
        _shell.WorldChanged += OnWorldChanged;
        _shell.WorldReplaced += OnWorldReplaced;
        Rebuild();
    }

    public Canvas DesktopCanvas { get; }

    public IReadOnlyDictionary<ObjectId, ObjectView> Views => _views;

    private void OnDesktopPressed(object? sender, PointerPressedEventArgs e)
    {
        // Only reached when no object view handled the press: clicking empty desktop clears selection.
        if (_shell.Mode == CanvasMode.Design)
            _shell.SelectedId = null;
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        switch (change.Kind)
        {
            case WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Reparented or WorldChangeKind.ChildrenChanged:
                Reconcile();
                break;
            case WorldChangeKind.PropertiesChanged when change.ObjectId == _shell.World.DesktopId:
                ApplyDesktop(_shell.World.GetSnapshot(change.ObjectId));
                break;
            case WorldChangeKind.PropertiesChanged or WorldChangeKind.ReferencesChanged when _views.TryGetValue(change.ObjectId, out var view):
                view.Apply(_shell.World.GetSnapshot(change.ObjectId));
                break;
        }
    }

    private void OnWorldReplaced(object? sender, EventArgs e) => Rebuild();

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
    }

    private void ApplyDesktop(ObjectSnapshot desktop)
    {
        DesktopCanvas.Width = desktop.GetProperty(PropertyKeys.Width).AsDouble();
        DesktopCanvas.Height = desktop.GetProperty(PropertyKeys.Height).AsDouble();
    }

    public void Dispose()
    {
        _shell.WorldChanged -= OnWorldChanged;
        _shell.WorldReplaced -= OnWorldReplaced;
        foreach (var view in _views.Values)
            view.Dispose();
        _views.Clear();
    }
}
