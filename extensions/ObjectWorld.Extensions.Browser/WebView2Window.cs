using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using static ObjectWorld.Extensions.Browser.NativeMethods;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// A child HWND holding a WebView2 controller (Spec 11 §1.1), independent of Avalonia so it can be
/// tested in a plain Win32 window. It outlives re-parenting: <see cref="Park"/> moves it under a
/// hidden window (when its Tabs page is switched away) and <see cref="AttachTo"/> brings it back,
/// so the page and its history are kept. Use on the UI thread only.
/// </summary>
public sealed class WebView2Window : IWebViewHost, IDisposable
{
    private const string ClassName = "ObjectWorldBrowserHost";
    private static readonly WndProc Proc = WindowProc;
    private static readonly ConcurrentDictionary<IntPtr, WebView2Window> Windows = new();
    private static readonly ConcurrentDictionary<string, Task<CoreWebView2Environment>> Environments = new(StringComparer.OrdinalIgnoreCase);
    private static bool _registered;
    private static IntPtr _parking;

    private CoreWebView2Controller? _controller;
    private double _zoom = 1.0;
    private (int Left, int Top, int Right, int Bottom)? _region;

    /// <summary>Creates the window under <paramref name="parent"/> and starts WebView2 in it.</summary>
    /// <param name="userDataFolder">The profile folder; never the user's own when testing.</param>
    /// <param name="inPrivate">An InPrivate profile that's dropped when the browser closes.</param>
    public WebView2Window(IntPtr parent, string userDataFolder, bool inPrivate)
    {
        Register();
        Handle = CreateWindowEx(0, ClassName, null, WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0, 1, 1, parent, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException($"Could not create the browser window (error {Marshal.GetLastWin32Error()}).");
        Windows[Handle] = this;
        Ready = StartAsync(userDataFolder, inPrivate);
    }

    public IntPtr Handle { get; }

    /// <summary>Completes when the page can be navigated; faults when WebView2 can't start.</summary>
    public Task Ready { get; }

    public bool IsDisposed { get; private set; }

    /// <summary>The installed WebView2 Runtime's version, or null when it isn't installed.</summary>
    public static string? RuntimeVersion()
    {
        try
        {
            return CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return null;
        }
    }

    private CoreWebView2? Core => _controller?.CoreWebView2;

    private async Task StartAsync(string userDataFolder, bool inPrivate)
    {
        var environment = await Environments.GetOrAdd(Path.GetFullPath(userDataFolder), folder => CoreWebView2Environment.CreateAsync(null, folder));
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = inPrivate;
        var controller = await environment.CreateCoreWebView2ControllerAsync(Handle, options);
        if (IsDisposed)
        {
            controller.Close();
            return;
        }
        _controller = controller;
        controller.ZoomFactor = _zoom;
        Resize();
        controller.GotFocus += (_, _) => GotFocus?.Invoke(this, EventArgs.Empty);
        var core = controller.CoreWebView2;
        core.NavigationStarting += (_, e) =>
        {
            var args = new WebNavigationStarting(e.Uri);
            NavigationStarting?.Invoke(this, args);
            e.Cancel = args.Cancel;
        };
        core.NavigationCompleted += (_, e) =>
            NavigationCompleted?.Invoke(this, new WebNavigationCompleted(e.IsSuccess, e.HttpStatusCode));
        core.DocumentTitleChanged += (_, _) => DocumentTitleChanged?.Invoke(this, EventArgs.Empty);
        core.HistoryChanged += (_, _) => HistoryChanged?.Invoke(this, EventArgs.Empty);
        core.NewWindowRequested += (_, e) =>
        {
            var args = new WebNewWindow(e.Uri);
            NewWindowRequested?.Invoke(this, args);
            e.Handled = args.Handled;
        };
        core.DownloadStarting += (_, e) =>
        {
            var args = new WebDownload(e.DownloadOperation.Uri);
            DownloadStarting?.Invoke(this, args);
            e.Cancel = args.Cancel;
            e.Handled = true; // no download dialog
        };
        // mailto:, ms-settings: and the like never launch another program; the controller says why.
        core.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true;
            NavigationStarting?.Invoke(this, new WebNavigationStarting(e.Uri));
        };
        // Spec 11 §4: camera, microphone, location, notifications, clipboard read: denied without asking.
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        // No bridge between pages and the world.
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        // The browser offers to save sign-ins, encrypted for this Windows account (never in a private session).
        core.Settings.IsPasswordAutosaveEnabled = true;
    }

    /// <summary>Clears cookies, cache and history of every browser using this profile.</summary>
    public Task ClearBrowsingDataAsync() => Core?.Profile.ClearBrowsingDataAsync() ?? Task.CompletedTask;

    public string Source => Core?.Source ?? "";
    public string DocumentTitle => Core?.DocumentTitle ?? "";
    public bool CanGoBack => Core?.CanGoBack ?? false;
    public bool CanGoForward => Core?.CanGoForward ?? false;

    public double ZoomFactor
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 0.25, 5.0);
            if (_controller is not null)
                _controller.ZoomFactor = _zoom;
        }
    }

    public void Navigate(string url) => Core?.Navigate(url);
    public void GoBack() => Core?.GoBack();
    public void GoForward() => Core?.GoForward();
    public void Reload() => Core?.Reload();
    public void Stop() => Core?.Stop();

    /// <summary>A PNG of the page as shown now, or null before the first page.</summary>
    public async Task<byte[]?> CapturePngAsync()
    {
        if (Core is not { } core || string.IsNullOrEmpty(core.Source))
            return null;
        using var stream = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        return stream.ToArray();
    }

    public void AttachTo(IntPtr parent)
    {
        SetParent(Handle, parent);
        ShowWindow(Handle, SW_SHOWNA);
    }

    /// <summary>Moves the window under a hidden window, keeping the page, until <see cref="AttachTo"/>.</summary>
    public void Park()
    {
        ShowWindow(Handle, SW_HIDE);
        if (_parking == IntPtr.Zero)
            _parking = CreateWindowEx(0, ClassName, "ObjectWorld browser parking", WS_POPUP, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        SetParent(Handle, _parking);
    }

    public void SetVisible(bool visible)
    {
        ShowWindow(Handle, visible ? SW_SHOWNA : SW_HIDE);
        if (_controller is not null)
            _controller.IsVisible = visible;
    }

    /// <summary>Shows only this part of the window, in its client pixels; null shows all of it.</summary>
    public void Clip((int Left, int Top, int Right, int Bottom)? region)
    {
        if (region == _region)
            return;
        _region = region;
        SetRegion(Handle, region);
    }

    /// <summary>Limits any window to part of its client area, in pixels; null removes the limit.</summary>
    public static void SetRegion(IntPtr window, (int Left, int Top, int Right, int Bottom)? region)
    {
        var handle = region is { } r ? CreateRectRgn(r.Left, r.Top, r.Right, r.Bottom) : IntPtr.Zero;
        SetWindowRgn(window, handle, true); // the system owns the region from here on
    }

    private void Resize()
    {
        if (_controller is not null && GetClientRect(Handle, out var rect))
            _controller.Bounds = new System.Drawing.Rectangle(0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static void Register()
    {
        if (_registered)
            return;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(Proc),
            hInstance = GetModuleHandle(null),
            lpszClassName = ClassName,
        };
        if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410) // ERROR_CLASS_ALREADY_EXISTS
            throw new InvalidOperationException($"Could not register the browser window class (error {Marshal.GetLastWin32Error()}).");
        _registered = true;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_SIZE && Windows.TryGetValue(hwnd, out var window))
            window.Resize();
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>The user clicked or tabbed into the page.</summary>
    public event EventHandler? GotFocus;

    public event EventHandler<WebNavigationStarting>? NavigationStarting;
    public event EventHandler<WebNavigationCompleted>? NavigationCompleted;
    public event EventHandler? DocumentTitleChanged;
    public event EventHandler? HistoryChanged;
    public event EventHandler<WebNewWindow>? NewWindowRequested;
    public event EventHandler<WebDownload>? DownloadStarting;

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        _controller?.Close();
        _controller = null;
        Windows.TryRemove(Handle, out _);
        DestroyWindow(Handle);
    }
}
