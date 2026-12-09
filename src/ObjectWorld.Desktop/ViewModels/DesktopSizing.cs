using ObjectWorld.Core.Schema;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>The desktop's actual size (Spec 8 §3): its designed size, or the viewport's while it stretches.</summary>
public static class DesktopSizing
{
    /// <summary>How long the size must stay the same before the desktop's <c>Resized</c> slot is raised.</summary>
    public static readonly TimeSpan ResizedDebounce = TimeSpan.FromMilliseconds(150);

    public static bool Stretches(string desktopSize) =>
        string.Equals(desktopSize, DesktopSizes.Stretch, StringComparison.OrdinalIgnoreCase);

    /// <param name="desktopSize">The world's <c>desktopSize</c>: fixed or stretch.</param>
    /// <param name="viewportWidth">The canvas viewport; 0 or less (not laid out yet) gives the minimum.</param>
    public static (double Width, double Height) ActualSize(string desktopSize, double designedWidth, double designedHeight,
        double minWidth, double minHeight, double viewportWidth, double viewportHeight)
    {
        if (!Stretches(desktopSize))
            return (designedWidth, designedHeight);
        static double Fit(double viewport, double min) => double.IsFinite(viewport) ? Math.Max(Math.Floor(viewport), min) : min;
        return (Fit(viewportWidth, minWidth), Fit(viewportHeight, minHeight));
    }
}
