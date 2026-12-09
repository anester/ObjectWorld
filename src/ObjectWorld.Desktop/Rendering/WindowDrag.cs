using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>Which edges a window drag moves (Spec 10 §3); none of them means moving the whole window.</summary>
[Flags]
public enum WindowEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
}

/// <summary>The geometry of moving and resizing a Window in interact mode, as a pure function.</summary>
public static class WindowDrag
{
    /// <summary>How wide the resize grips along the edges are.</summary>
    public const double Grip = 8;

    /// <summary>How much of the title bar must stay inside the container.</summary>
    public const double Reachable = 40;

    /// <summary>The edges under a point in a window of <paramref name="width"/> × <paramref name="height"/>.</summary>
    public static WindowEdges EdgesAt(double x, double y, double width, double height)
    {
        var edges = WindowEdges.None;
        if (x < Grip) edges |= WindowEdges.Left;
        else if (x > width - Grip) edges |= WindowEdges.Right;
        if (y < Grip / 2) edges |= WindowEdges.Top; // the top grip is thin, so the title bar stays easy to grab
        else if (y > height - Grip) edges |= WindowEdges.Bottom;
        return edges;
    }

    /// <summary>
    /// The new bounds after dragging by (<paramref name="dx"/>, <paramref name="dy"/>) from
    /// <paramref name="start"/>: a move when <paramref name="edges"/> is none, else a resize of those
    /// edges down to the minimum size. A move keeps <see cref="Reachable"/> pixels of the title bar
    /// inside a container of <paramref name="containerWidth"/> × <paramref name="containerHeight"/>.
    /// </summary>
    public static DockRect Apply(WindowEdges edges, DockRect start, double dx, double dy,
        double minWidth, double minHeight, double containerWidth, double containerHeight)
    {
        if (edges == WindowEdges.None)
        {
            var x = Math.Clamp(start.X + dx, Reachable - start.Width, Math.Max(Reachable - start.Width, containerWidth - Reachable));
            var y = Math.Clamp(start.Y + dy, 0, Math.Max(0, containerHeight - WindowView.TitleBarHeight));
            return start with { X = Math.Round(x), Y = Math.Round(y) };
        }
        double left = start.X, top = start.Y, right = start.X + start.Width, bottom = start.Y + start.Height;
        if (edges.HasFlag(WindowEdges.Left)) left = Math.Min(left + dx, right - minWidth);
        if (edges.HasFlag(WindowEdges.Right)) right = Math.Max(right + dx, left + minWidth);
        if (edges.HasFlag(WindowEdges.Top)) top = Math.Max(0, Math.Min(top + dy, bottom - minHeight));
        if (edges.HasFlag(WindowEdges.Bottom)) bottom = Math.Max(bottom + dy, top + minHeight);
        return new DockRect(Math.Round(left), Math.Round(top), Math.Round(right - left), Math.Round(bottom - top));
    }
}
