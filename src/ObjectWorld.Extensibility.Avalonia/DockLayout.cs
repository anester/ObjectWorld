using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>A rectangle in a container's coordinates, in pixels.</summary>
public readonly record struct DockRect(double X, double Y, double Width, double Height)
{
    public static DockRect Empty => new(0, 0, 0, 0);
}

/// <summary>One child as the layout sees it: its <c>dock</c>, stored geometry and <c>margin</c>.</summary>
public readonly record struct DockChild(string Dock, double X, double Y, double Width, double Height, double Margin = 0)
{
    public static DockChild From(ObjectSnapshot obj) => new(
        obj.Properties.TryGetValue(PropertyKeys.Dock, out var dock) ? dock.AsString() : DockModes.None,
        obj.GetProperty(PropertyKeys.X).AsDouble(), obj.GetProperty(PropertyKeys.Y).AsDouble(),
        obj.GetProperty(PropertyKeys.Width).AsDouble(), obj.GetProperty(PropertyKeys.Height).AsDouble(),
        obj.Properties.TryGetValue(PropertyKeys.Margin, out var margin) ? margin.AsDouble() : 0);
}

/// <summary>Where a child goes. <see cref="NoRoom"/>: an earlier child fills the container, so this one gets no space.</summary>
public readonly record struct DockPlacement(DockRect Bounds, bool NoRoom = false)
{
    /// <summary>True when the child got no space and should not be shown.</summary>
    public bool IsHidden => Bounds.Width <= 0 || Bounds.Height <= 0;
}

/// <summary>
/// The docking rules (Spec 9 §3), as a pure function: the familiar "dock panel" applied in child order.
/// Containers' views (built-in and extension) call it to place their children; it never changes the
/// world. Undocked children keep their stored x/y/width/height.
/// </summary>
public static class DockLayout
{
    /// <summary>Message for a child that gets no space because an earlier child fills the container.</summary>
    public const string NoRoomMessage = "No room left: an earlier object fills the container";

    public static bool IsDocked(string dock) => !string.Equals(dock, DockModes.None, StringComparison.OrdinalIgnoreCase) && DockModes.All.Contains(dock.ToLowerInvariant());

    /// <param name="width">The container's client width: its visible area when it scrolls.</param>
    /// <param name="padding">Space kept inside the container's edges for docked children.</param>
    /// <param name="children">The container's children in child (z) order.</param>
    /// <returns>One placement per child, in the same order.</returns>
    public static IReadOnlyList<DockPlacement> Arrange(double width, double height, double padding, IReadOnlyList<DockChild> children)
    {
        var placements = new DockPlacement[children.Count];
        padding = Math.Max(0, padding);
        double left = padding, top = padding;
        double right = Math.Max(left, width - padding), bottom = Math.Max(top, height - padding);
        DockRect? filled = null; // the area a fill child took, where later centered children still go

        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var m = Math.Max(0, child.Margin);
            var w = Math.Max(0, child.Width);
            var h = Math.Max(0, child.Height);
            var remainingW = right - left;
            var remainingH = bottom - top;
            switch (child.Dock.ToLowerInvariant())
            {
                case DockModes.Left or DockModes.Right or DockModes.Top or DockModes.Bottom or DockModes.Fill when filled is not null:
                    placements[i] = new DockPlacement(new DockRect(left, top, 0, 0), NoRoom: true);
                    break;
                case DockModes.Left:
                {
                    var take = Math.Min(w + 2 * m, remainingW);
                    placements[i] = new(Deflate(new DockRect(left, top, take, remainingH), m));
                    left += take;
                    break;
                }
                case DockModes.Right:
                {
                    var take = Math.Min(w + 2 * m, remainingW);
                    placements[i] = new(Deflate(new DockRect(right - take, top, take, remainingH), m));
                    right -= take;
                    break;
                }
                case DockModes.Top:
                {
                    var take = Math.Min(h + 2 * m, remainingH);
                    placements[i] = new(Deflate(new DockRect(left, top, remainingW, take), m));
                    top += take;
                    break;
                }
                case DockModes.Bottom:
                {
                    var take = Math.Min(h + 2 * m, remainingH);
                    placements[i] = new(Deflate(new DockRect(left, bottom - take, remainingW, take), m));
                    bottom -= take;
                    break;
                }
                case DockModes.Fill:
                {
                    var area = new DockRect(left, top, remainingW, remainingH);
                    placements[i] = new(Deflate(area, m));
                    filled = area;
                    left = right;
                    top = bottom;
                    break;
                }
                case DockModes.Center:
                {
                    var area = filled ?? new DockRect(left, top, remainingW, remainingH);
                    placements[i] = new(new DockRect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
                    break;
                }
                default:
                    placements[i] = new(new DockRect(child.X, child.Y, w, h));
                    break;
            }
        }
        return placements;
    }

    /// <summary>
    /// Lays out a container's children from the world: Tabs dock each page separately (by each child's
    /// <c>tab</c>). <paramref name="width"/> and <paramref name="height"/> are the client area, the
    /// visible one when the container scrolls.
    /// </summary>
    public static IReadOnlyDictionary<ObjectId, DockPlacement> Arrange(ObjectSnapshot container, IReadOnlyList<ObjectSnapshot> children, double width, double height)
    {
        var padding = container.Properties.TryGetValue(PropertyKeys.Padding, out var p) ? p.AsDouble() : 0;
        var result = new Dictionary<ObjectId, DockPlacement>();
        IEnumerable<IEnumerable<ObjectSnapshot>> pages = container.TypeKey == TypeKeys.Tabs
            ? children.GroupBy(c => c.Properties.TryGetValue(PropertyKeys.Tab, out var tab) ? tab.AsInt() : 0)
            : [children];
        foreach (var page in pages)
        {
            var list = page.ToList();
            var placements = Arrange(width, height, padding, [.. list.Select(DockChild.From)]);
            for (var i = 0; i < list.Count; i++)
                result[list[i].Id] = placements[i];
        }
        return result;
    }

    private static DockRect Deflate(DockRect r, double m) =>
        new(r.X + Math.Min(m, r.Width / 2), r.Y + Math.Min(m, r.Height / 2), Math.Max(0, r.Width - 2 * m), Math.Max(0, r.Height - 2 * m));
}
