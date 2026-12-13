using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// Places a <see cref="WebView2Window"/> in the Avalonia tree (Spec 11 §1.1). Avalonia moves and
/// sizes the HWND and hides it with the control; this adds what it doesn't do: clipping to the
/// ancestors that clip (a scrolled panel), keeping the page across detach (Tabs), and matching run
/// mode's scaling with the page zoom.
/// </summary>
internal sealed class BrowserHost(Func<IntPtr, WebView2Window> create, Func<BrowserController?> controller) : NativeControlHost
{
    private double _scale = 1.0;
    private IntPtr _holder;
    private (int Left, int Top, int Right, int Bottom)? _holderRegion;

    public WebView2Window? Window { get; private set; }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (Window is null || Window.IsDisposed)
            Window = create(parent.Handle);
        else
            Window.AttachTo(parent.Handle);
        // Avalonia's window around ours, new each time and not yet clipped.
        _holder = parent.Handle;
        _holderRegion = null;
        return new PlatformHandle(Window.Handle, "HWND");
    }

    /// <summary>Parks rather than destroys: the page lives until the object is deleted or the world closes.</summary>
    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (Window is { IsDisposed: false } window)
            window.Park();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        base.OnDetachedFromVisualTree(e);
    }

    public void ApplyZoom() => controller()?.ApplyZoom(_scale);

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (Window is not { IsDisposed: false } window || TopLevel.GetTopLevel(this) is not { } top || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        if (this.TransformToVisual(top) is not { } transform)
            return;
        var shown = new Rect(Bounds.Size).TransformToAABB(transform);
        var scale = shown.Width / Bounds.Width;
        if (Math.Abs(scale - _scale) > 0.001)
        {
            _scale = scale;
            ApplyZoom();
        }
        var visible = shown;
        for (var ancestor = this.GetVisualParent(); ancestor is not null && ancestor != top; ancestor = ancestor.GetVisualParent())
        {
            if (ancestor.ClipToBounds && ancestor.TransformToVisual(top) is { } at)
                visible = visible.Intersect(new Rect(ancestor.Bounds.Size).TransformToAABB(at));
        }
        var pixels = top.RenderScaling;
        (int Left, int Top, int Right, int Bottom)? region = visible == shown ? null
            : visible.Width <= 0 || visible.Height <= 0 ? (0, 0, 0, 0)
            : ((int)Math.Floor((visible.X - shown.X) * pixels), (int)Math.Floor((visible.Y - shown.Y) * pixels),
               (int)Math.Ceiling((visible.Right - shown.X) * pixels), (int)Math.Ceiling((visible.Bottom - shown.Y) * pixels));
        window.Clip(region);
        // The holder too: clipping only the page leaves the holder painting black where it was cut away.
        if (region != _holderRegion && _holder != IntPtr.Zero)
        {
            _holderRegion = region;
            WebView2Window.SetRegion(_holder, region);
        }
    }
}
