using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// Docks the object views in one container's child canvas (Spec 9 §4) with <see cref="DockLayout"/>,
/// whenever the canvas or the space it shows changes size or a child changes. It only moves views
/// and records their actual bounds on the runtime; it never issues a command, so resizing a window
/// doesn't make the world dirty. A canvas inside a <see cref="ScrollViewer"/> docks against the
/// visible area.
/// </summary>
public sealed class DockHost
{
    private static readonly ConditionalWeakTable<Canvas, DockHost> Hosts = [];

    private readonly Canvas _canvas;
    private readonly Func<WorldRuntime> _world;
    private ObjectId _containerId;
    private ScrollViewer? _viewer;
    private bool _arranging;

    private DockHost(Canvas canvas, Func<WorldRuntime> world, ObjectId containerId)
    {
        _canvas = canvas;
        _world = world;
        _containerId = containerId;
        canvas.SizeChanged += (_, _) => Arrange();
    }

    /// <summary>The host for <paramref name="canvas"/>, created on first use. <paramref name="containerId"/> is the object it shows the children of.</summary>
    public static DockHost Attach(Canvas canvas, Func<WorldRuntime> world, ObjectId containerId)
    {
        if (Hosts.TryGetValue(canvas, out var existing))
        {
            existing._containerId = containerId; // e.g. the desktop canvas after the world was replaced
            return existing;
        }
        var host = new DockHost(canvas, world, containerId);
        Hosts.Add(canvas, host);
        return host;
    }

    /// <summary>The host attached to <paramref name="canvas"/>, if any.</summary>
    public static DockHost? For(Canvas? canvas) => canvas is not null && Hosts.TryGetValue(canvas, out var host) ? host : null;

    /// <summary>The space docked children share: the visible area when scrolling, else the canvas size.</summary>
    public Size Area
    {
        get
        {
            if (_canvas.Parent is ScrollViewer viewer)
            {
                if (_viewer != viewer)
                {
                    _viewer = viewer;
                    viewer.PropertyChanged += (_, e) =>
                    {
                        if (e.Property == ScrollViewer.ViewportProperty)
                            Arrange();
                    };
                }
                return viewer.Viewport;
            }
            return new Size(
                double.IsFinite(_canvas.Width) ? _canvas.Width : _canvas.Bounds.Width,
                double.IsFinite(_canvas.Height) ? _canvas.Height : _canvas.Bounds.Height);
        }
    }

    /// <summary>Places the docked children again, e.g. after a child or the container changed.</summary>
    public void Arrange()
    {
        var world = _world();
        if (_arranging || world.IsClosed || world.TryGetSnapshot(_containerId) is not { } container)
            return;
        _arranging = true;
        try
        {
            var views = _canvas.Children.OfType<ObjectView>().OrderBy(v => v.ZIndex).ToList();
            if (!views.Any(v => v.IsDocked))
            {
                foreach (var view in views)
                    Forget(world, view);
                return;
            }
            var area = Area;
            var padding = container.Properties.TryGetValue(PropertyKeys.Padding, out var p) ? p.AsDouble() : 0;
            IEnumerable<IEnumerable<ObjectView>> pages = container.TypeKey == TypeKeys.Tabs ? views.GroupBy(v => v.Page) : [views];
            foreach (var page in pages)
            {
                var list = page.ToList();
                var placements = DockLayout.Arrange(area.Width, area.Height, padding, [.. list.Select(v => v.DockInfo)]);
                for (var i = 0; i < list.Count; i++)
                {
                    var view = list[i];
                    if (!view.IsDocked)
                    {
                        Forget(world, view);
                        continue;
                    }
                    var bounds = placements[i].Bounds;
                    view.Place(bounds);
                    view.NoRoom = placements[i].NoRoom;
                    world.SetActualBounds(view.Id, new ActualBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height));
                }
            }
        }
        finally { _arranging = false; }
    }

    private static void Forget(WorldRuntime world, ObjectView view)
    {
        view.NoRoom = false;
        world.SetActualBounds(view.Id, null);
    }
}
