using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using Keys = ObjectWorld.Extensions.Browser.BrowserExtension.Keys;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The Browser's view (Spec 11 §3): an address bar with Back, Forward, Reload and Home, and the page.
/// In design mode the live page is replaced by a stand-in (the last page's snapshot, or a globe and
/// the start page), so the browser selects, drags, resizes and docks like any control; the native
/// page would swallow the pointer and draw over the selection handles.
/// </summary>
public sealed class BrowserView : ObjectView
{
    public const string RuntimeDownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";
    public const string NoRuntimeText = "Microsoft Edge WebView2 Runtime is not installed";
    public const string NoProfileText = "The browser is not available in this app";

    private const string GlobePath = "M10 2A8 8 0 1 0 10 18A8 8 0 1 0 10 2ZM10 3C10.9 3 12.2 5 12.6 8.5H7.4C7.8 5 9.1 3 10 3ZM8.1 3.3C7.2 4.6 6.6 6.4 6.4 8.5H3.1C3.5 6 5.5 3.9 8.1 3.3ZM11.9 3.3C14.5 3.9 16.5 6 16.9 8.5H13.6C13.4 6.4 12.8 4.6 11.9 3.3ZM3.1 9.5H6.4C6.5 11.6 7.1 13.4 8.1 14.7C5.5 14.1 3.5 12 3.1 9.5ZM7.4 9.5H12.6C12.4 13 11 17 10 17C9 17 7.6 13 7.4 9.5ZM13.6 9.5H16.9C16.5 12 14.5 14.1 11.9 14.7C12.9 13.4 13.5 11.6 13.6 9.5Z";
    private static readonly IBrush Surface = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFA));
    private static readonly IBrush Frame = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x7A));
    private static readonly double[] ZoomSteps = [50, 75, 100, 125, 150, 200];

    private readonly DockPanel _root = new() { LastChildFill = true };
    private readonly Grid _bar = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Height = 32, Background = Surface };
    private readonly StackPanel _navigation = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _forward, _reload, _home, _more;
    private readonly AddressBox _address = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0),
        MinHeight = 24,
        Padding = new Thickness(6, 2),
        PlaceholderText = "Enter a web address",
    };
    private readonly Panel _page = new();
    private readonly Border _standIn;
    private readonly Image _snapshot = new() { Stretch = Stretch.UniformToFill, IsVisible = false };
    private readonly StackPanel _globe = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _standInUrl = new()
    {
        Foreground = Muted,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(12, 6, 12, 0),
    };
    private readonly TextBlock _notice = new() { Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6, 12, 0) };
    private readonly Button _noticeAction = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };

    private BrowserSettings _settings = new(BrowserUrls.Blank, "any", 100);
    private bool _private;
    private string _currentUrl = "";
    private bool _isLoading;
    private BrowserHost? _host;
    private BrowserController? _controller;
    private string? _unavailable;
    private bool _hiddenForCover;
    private bool _loadOnce;

    public BrowserView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _back = BarButton("←", "Back", () => _controller?.Back());
        _forward = BarButton("→", "Forward", () => _controller?.Forward());
        _reload = BarButton("⟳", "Reload", () => { if (_isLoading) _controller?.Stop(); else _controller?.Reload(); });
        _home = BarButton("⌂", "Home", () => _controller?.Home());
        _more = BarButton("⋯", "More", () => { });
        _more.Flyout = BuildMenu();
        _navigation.Children.AddRange([_back, _forward, _reload, _home]);
        Grid.SetColumn(_address, 1);
        Grid.SetColumn(_more, 2);
        _bar.Children.AddRange([_navigation, _address, _more]);
        _address.KeyDown += OnAddressKeyDown;
        _address.Submit = Submit;
        _noticeAction.Click += (_, _) => OnNoticeAction();
        AutomationProperties.SetName(_noticeAction, "Load this page");
        AutomationProperties.SetName(_address, "Address");

        _globe.Children.AddRange([
            new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(GlobePath),
                Fill = Muted,
                Width = 48,
                Height = 48,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
            _standInUrl, _notice, _noticeAction,
        ]);
        _standIn = new Border { Background = Surface, Child = new Panel { Children = { _snapshot, _globe } } };
        _page.Children.Add(_standIn);

        AutomationProperties.SetName(_page, "Web page");
        DockPanel.SetDock(_bar, Dock.Top);
        _root.Children.AddRange([_bar, _page]);
        SetContent(new Border { BorderBrush = Frame, BorderThickness = new Thickness(1), Child = _root });
        Context.PropertyChanged += OnContextChanged;
    }

    protected override Control? InteractiveContent => _root;

    public override bool IsNativeSurface => true;

    /// <summary>True while a Window above this browser's own window overlaps it, so the page is swapped for its snapshot.</summary>
    public bool IsCovered { get; private set; }

    /// <summary>The address the stand-in shows.</summary>
    public string StandInText => _standInUrl.Text ?? "";

    /// <summary>Why no live page is shown (e.g. <see cref="NoRuntimeText"/>), or null.</summary>
    public string? Notice => _notice.IsVisible ? _notice.Text : null;

    /// <summary>True while the live page (not the stand-in) is shown.</summary>
    public bool ShowsLivePage => _host is { IsVisible: true };

    public TextBox AddressBox => _address;

    /// <summary>The page area: the live page, or the stand-in and notices. Named "Web page" for UI Automation.</summary>
    public Control PageArea => _page;
    public Control AddressBar => _bar;
    public Control NavigationButtons => _navigation;

    /// <summary>Normally <see cref="WebView2Window.RuntimeVersion"/>; tests may pretend it's missing.</summary>
    public static Func<string?> RuntimeVersion { get; set; } = WebView2Window.RuntimeVersion;

    private Button BarButton(string glyph, string name, Action click)
    {
        var button = new Button
        {
            Content = glyph,
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, name);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private MenuFlyout BuildMenu()
    {
        var zoom = new MenuItem { Header = "Zoom" };
        foreach (var step in ZoomSteps)
        {
            var percent = step;
            var item = new MenuItem { Header = $"{percent:0} %" };
            item.Click += (_, _) => Context.RunUserEdit(new SetPropertyCommand(Id, Keys.Zoom, WorldValue.Of(percent)));
            zoom.Items.Add(item);
        }
        var open = new MenuItem { Header = "Open in default browser" };
        open.Click += (_, _) => Context.OpenUrl(PageAddress);
        var copy = new MenuItem { Header = "Copy address" };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(PageAddress);
        };
        var clear = new MenuItem { Header = "Clear browsing data…" };
        clear.Click += (_, _) => ConfirmClear();
        return new MenuFlyout { Items = { open, copy, zoom, new Separator(), clear } };
    }

    public const string ClearQuestion = "Clear cookies, sign-ins, saved passwords, cache and history for every browser in ObjectWorld? Private sessions are not affected.";

    /// <summary>Asks first (Spec 11 §4): the profile is shared by all worlds.</summary>
    private void ConfirmClear()
    {
        var yes = new Button { Content = "Clear browsing data" };
        var no = new Button { Content = "Cancel", Margin = new Thickness(8, 0, 0, 0) };
        var flyout = new Flyout
        {
            Content = new StackPanel
            {
                MaxWidth = 320,
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = ClearQuestion, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { yes, no } },
                },
            },
        };
        yes.Click += async (_, _) =>
        {
            flyout.Hide();
            await ClearBrowsingDataAsync();
        };
        no.Click += (_, _) => flyout.Hide();
        flyout.ShowAt(_more);
    }

    /// <summary>Clears the shared profile; says so in the status bar.</summary>
    public async Task ClearBrowsingDataAsync()
    {
        if (_host?.Window is not { IsDisposed: false } window || _private)
        {
            Context.ShowInfo(_private ? "A private session keeps no browsing data." : "Open a page first: the browser hasn't started.");
            return;
        }
        await window.ClearBrowsingDataAsync();
        Context.ShowInfo("Browsing data cleared.");
    }

    /// <summary>The page shown now, or the start page before one is shown.</summary>
    private string PageAddress => BrowserUrls.IsLoadable(_currentUrl) && !BrowserUrls.IsBlank(_currentUrl) ? _currentUrl : _settings.StartUrl;

    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Submit(_address.Text);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _address.Text = _currentUrl;
        }
    }

    /// <summary>What Enter in the address bar does; returns why nothing was loaded, or null.</summary>
    public string? Submit(string? text)
    {
        if (_controller is null)
            return null;
        var error = _controller.Go(text);
        if (error is not null)
            Context.ShowInfo(error);
        return error;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var props = snapshot.Properties;
        var zoomChanged = _settings.Zoom != props[Keys.Zoom].AsDouble();
        _settings = new BrowserSettings(props[Keys.Url].AsString(), props[Keys.AllowNavigation].AsString(), props[Keys.Zoom].AsDouble());
        _private = props[Keys.PrivateSession].AsBool();
        _currentUrl = props[Keys.CurrentUrl].AsString();
        _isLoading = props[Keys.IsLoading].AsBool();
        _standInUrl.Text = _settings.StartUrl;
        _bar.IsVisible = props[Keys.ShowAddressBar].AsBool();
        _navigation.IsVisible = props[Keys.ShowNavigation].AsBool();
        _back.IsEnabled = props[Keys.CanGoBack].AsBool();
        _forward.IsEnabled = props[Keys.CanGoForward].AsBool();
        _reload.Content = _isLoading ? "✕" : "⟳";
        ToolTip.SetTip(_reload, _isLoading ? "Stop" : "Reload");
        if (!_address.IsFocused)
            _address.Text = _currentUrl.Length > 0 ? _currentUrl : _settings.StartUrl;
        if (zoomChanged)
            _host?.ApplyZoom();
        UpdateLive();
    }

    private void OnContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IRenderContext.Mode) or nameof(IRenderContext.IsTrusted) or nameof(IRenderContext.IsSafeMode))
            UpdateLive();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutUpdated += OnLayoutUpdated;
        UpdateLive();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= OnLayoutUpdated;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        var covered = IsCoveredByWindow();
        if (covered == IsCovered)
            return;
        IsCovered = covered;
        if (covered && _host is { IsVisible: true })
            _ = HideForCoverAsync();
        else
        {
            // Covered before the page was shown: it stays hidden until uncovered.
            _hiddenForCover = covered;
            UpdateLive();
        }
    }

    /// <summary>Snapshots the page, then hides it, unless the overlap ended meanwhile.</summary>
    private async Task HideForCoverAsync()
    {
        await CaptureSnapshotAsync();
        if (!IsCovered || IsDisposed)
            return;
        _hiddenForCover = true;
        UpdateLive();
    }

    /// <summary>
    /// Airspace (Spec 11 §3): a native page draws over everything, so when a Window that's above the
    /// browser's own window (or above the browser) overlaps it, the page must make way.
    /// </summary>
    public bool IsCoveredByWindow()
    {
        if (TopLevel.GetTopLevel(this) is not { } top || this.TransformToVisual(top) is not { } transform)
            return false;
        var mine = new Rect(Bounds.Size).TransformToAABB(transform);
        Visual child = this;
        for (var parent = this.GetVisualParent(); parent is not null && parent != top; child = parent, parent = parent.GetVisualParent())
        {
            if (child is not ObjectView || parent is not Panel panel)
                continue;
            var index = panel.Children.IndexOf((Control)child);
            foreach (var other in panel.Children)
            {
                if (other == child || other is not ObjectView { IsVisible: true } view)
                    continue;
                var above = view.ZIndex > child.ZIndex || (view.ZIndex == child.ZIndex && panel.Children.IndexOf(other) > index);
                // Asked of the view: an app's window belongs to another world than this browser.
                if (!above || !view.CoversNativeSurfaces)
                    continue;
                if (view.TransformToVisual(top) is { } at && new Rect(view.Bounds.Size).TransformToAABB(at).Intersect(mine) is { Width: > 0, Height: > 0 })
                    return true;
            }
        }
        return false;
    }

    /// <summary>Shows the live page in interact and run mode, the stand-in in design mode.</summary>
    private void UpdateLive()
    {
        if (IsDisposed)
            return;
        var interact = Context.Mode == CanvasMode.Interact;
        var gate = Gate();
        if (interact && gate is null && _host is null && TopLevel.GetTopLevel(this) is not null)
        {
            StartLive();
            gate = Gate();
        }
        var live = interact && gate is null && !_hiddenForCover;
        if (!interact && _host is { IsVisible: true })
            _ = CaptureSnapshotAsync();
        if (_host is not null)
            _host.IsVisible = live;
        _standIn.IsVisible = !live || _host is null;
        _notice.IsVisible = interact && gate is not null;
        _notice.Text = gate;
        _noticeAction.Content = gate == NoRuntimeText ? "Get it from Microsoft" : "Load this page";
        _noticeAction.IsVisible = interact && (gate == NoRuntimeText || gate == UntrustedText);
        ToolTip.SetTip(_noticeAction, gate == UntrustedText ? _settings.StartUrl : null);
    }

    public const string UntrustedText = "Web pages are off until you trust this world";
    public const string SafeModeText = "Web pages are off in safe mode";

    /// <summary>Why the live page can't be shown (Spec 11 §4), or null when it can.</summary>
    private string? Gate() =>
        _unavailable
        ?? (Context.IsSafeMode ? SafeModeText
        : !Context.IsTrusted && !_loadOnce && _host is null ? UntrustedText : null);

    /// <summary>The user clicked Load this page in an untrusted world: load it for this session.</summary>
    public void LoadOnce()
    {
        _loadOnce = true;
        UpdateLive();
    }

    private void OnNoticeAction()
    {
        if (_unavailable == NoRuntimeText)
            Context.OpenUrl(RuntimeDownloadUrl);
        else
            LoadOnce();
    }

    private void StartLive()
    {
        if (Context.BrowserDataFolder is not { } folder)
        {
            _unavailable = NoProfileText;
            return;
        }
        if (RuntimeVersion() is null)
        {
            _unavailable = NoRuntimeText;
            return;
        }
        _host = new BrowserHost(parent =>
        {
            var window = new WebView2Window(parent, folder, _private);
            _controller = new BrowserController(window, () => _settings, WriteStatus, (slot, data) => Context.RaiseObjectEvent(Id, slot, data), Context.ShowInfo);
            LiveBrowsers.Register(Context.World, Id, _controller);
            // Clicks in the page go to the native window, so the windows around it don't see them.
            window.GotFocus += (_, _) => ActivateContainers();
            window.Ready.ContinueWith(t =>
            {
                if (t.IsFaulted)
                    Context.ReportError($"The browser could not start: {t.Exception?.GetBaseException().Message}", Id);
                else if (!IsDisposed)
                {
                    _host?.ApplyZoom();
                    _controller.Home();
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return window;
        }, () => _controller);
        _page.Children.Add(_host);
    }

    private void ActivateContainers()
    {
        if (IsDisposed)
            return;
        foreach (var container in this.GetVisualAncestors().OfType<ObjectView>().ToList())
            container.Activate();
    }

    private void WriteStatus(IReadOnlyDictionary<string, WorldValue> status)
    {
        if (!IsDisposed && !Context.World.IsClosed)
            Context.Run(new SetPropertiesCommand(Id, status));
    }

    private async Task CaptureSnapshotAsync()
    {
        if (_host?.Window is not { } window)
            return;
        try
        {
            if (await window.CapturePngAsync() is { } png)
            {
                using var stream = new MemoryStream(png);
                _snapshot.Source = new Bitmap(stream);
                _snapshot.IsVisible = true;
                _globe.IsVisible = false;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // The page went away while capturing: keep the globe.
        }
    }

    public override void Dispose()
    {
        if (IsDisposed)
            return;
        Context.PropertyChanged -= OnContextChanged;
        if (_controller is not null)
        {
            LiveBrowsers.Unregister(Context.World, Id, _controller);
            _controller.Dispose();
        }
        _host?.Window?.Dispose();
        base.Dispose();
    }
}
