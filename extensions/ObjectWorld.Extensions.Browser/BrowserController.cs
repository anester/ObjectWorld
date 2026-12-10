using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Browser;

/// <summary>The saved settings the controller follows; read again before each decision.</summary>
public sealed record BrowserSettings(string StartUrl, string AllowNavigation, double Zoom);

/// <summary>
/// The browser's behavior between its view and a web view (Spec 11 §3 to §5), without any UI so it's
/// tested against a fake <see cref="IWebViewHost"/>: it applies the address-bar and navigation rules,
/// writes the runtime-only status and raises <c>Navigated</c> and <c>TitleChanged</c>.
/// </summary>
public sealed class BrowserController : IDisposable
{
    private readonly IWebViewHost _host;
    private readonly Func<BrowserSettings> _settings;
    private readonly Action<IReadOnlyDictionary<string, WorldValue>> _writeStatus;
    private readonly Action<string, WorldValue> _raise;
    private readonly Action<string> _info;
    private IReadOnlyDictionary<string, WorldValue>? _lastStatus;

    /// <param name="writeStatus">Writes changed runtime-only status properties.</param>
    /// <param name="raise">Raises a behavior slot with its <c>Event.Data</c>.</param>
    /// <param name="info">Shows why a navigation was refused, in the status bar.</param>
    public BrowserController(IWebViewHost host, Func<BrowserSettings> settings, Action<IReadOnlyDictionary<string, WorldValue>> writeStatus,
        Action<string, WorldValue> raise, Action<string> info)
    {
        _host = host;
        _settings = settings;
        _writeStatus = writeStatus;
        _raise = raise;
        _info = info;
        _host.NavigationStarting += OnNavigationStarting;
        _host.NavigationCompleted += OnNavigationCompleted;
        _host.DocumentTitleChanged += OnTitleChanged;
        _host.HistoryChanged += OnHistoryChanged;
        _host.NewWindowRequested += OnNewWindow;
        _host.DownloadStarting += OnDownload;
    }

    public const string DownloadsOff = "Downloads are off in ObjectWorld's browser: use Open in default browser";

    public bool IsLoading { get; private set; }

    /// <summary>Loads the start page and applies the zoom; called once the web view is ready.</summary>
    public void Start()
    {
        ApplyZoom();
        Home();
    }

    /// <summary>Applies the <c>zoom</c> setting, times <paramref name="scale"/> (run mode's scaling).</summary>
    public void ApplyZoom(double scale = 1.0) => _host.ZoomFactor = _settings().Zoom / 100.0 * scale;

    /// <summary>
    /// Goes to address-bar or script text. Returns null when the navigation started, or why it didn't
    /// (e.g. "Enter a web address").
    /// </summary>
    public string? Go(string? text)
    {
        if (!BrowserUrls.TryNormalize(text, out var url, out var error))
            return error;
        if (Refusal(url) is { } refused)
            return refused;
        _host.Navigate(url);
        return null;
    }

    public void Home()
    {
        var start = _settings().StartUrl;
        _host.Navigate(BrowserUrls.IsLoadable(start) ? start : BrowserUrls.Blank);
    }

    public void Back()
    {
        if (_host.CanGoBack)
            _host.GoBack();
    }

    public void Forward()
    {
        if (_host.CanGoForward)
            _host.GoForward();
    }

    public void Reload() => _host.Reload();

    public void Stop() => _host.Stop();

    /// <summary>Why <paramref name="url"/> may not be loaded, or null when it may.</summary>
    public string? Refusal(string url) => Refusal(_settings(), url);

    /// <summary>Why <paramref name="url"/> may not be loaded under <paramref name="settings"/>, or null when it may.</summary>
    public static string? Refusal(BrowserSettings settings, string url)
    {
        if (!BrowserUrls.IsLoadable(url))
            return BrowserUrls.RefusedScheme(Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Scheme : url);
        if (!BrowserUrls.AllowsNavigation(settings.AllowNavigation, settings.StartUrl, url))
            return settings.AllowNavigation == "none"
                ? "This browser stays on its start page."
                : $"This browser stays on {(Uri.TryCreate(settings.StartUrl, UriKind.Absolute, out var start) ? BrowserUrls.Site(start.Host) : "its start page's site")}.";
        return null;
    }

    private void OnNavigationStarting(object? sender, WebNavigationStarting e)
    {
        if (Refusal(e.Uri) is { } refused)
        {
            e.Cancel = true;
            _info(refused);
            return;
        }
        IsLoading = true;
        WriteStatus();
    }

    private void OnNavigationCompleted(object? sender, WebNavigationCompleted e)
    {
        IsLoading = false;
        WriteStatus();
        _raise(BrowserExtension.NavigatedSlot, WorldValue.Map(new Dictionary<string, WorldValue>
        {
            ["url"] = WorldValue.Of(_host.Source),
            ["title"] = WorldValue.Of(_host.DocumentTitle),
            ["ok"] = WorldValue.Of(e.Ok),
            ["status"] = WorldValue.Of((long)e.Status),
        }));
    }

    private void OnTitleChanged(object? sender, EventArgs e)
    {
        WriteStatus();
        _raise(BrowserExtension.TitleChangedSlot, WorldValue.Map(new Dictionary<string, WorldValue> { ["title"] = WorldValue.Of(_host.DocumentTitle) }));
    }

    private void OnHistoryChanged(object? sender, EventArgs e) => WriteStatus();

    /// <summary>Pop-ups open in this browser, under the same rules as any navigation (Spec 11 §4).</summary>
    private void OnNewWindow(object? sender, WebNewWindow e)
    {
        e.Handled = true;
        if (Refusal(e.Uri) is { } refused)
            _info(refused);
        else
            _host.Navigate(e.Uri);
    }

    private void OnDownload(object? sender, WebDownload e)
    {
        e.Cancel = true;
        _info(DownloadsOff);
    }

    /// <summary>Writes the status when it differs from what was last written.</summary>
    private void WriteStatus()
    {
        var status = new Dictionary<string, WorldValue>
        {
            [BrowserExtension.Keys.CurrentUrl] = WorldValue.Of(_host.Source),
            [BrowserExtension.Keys.PageTitle] = WorldValue.Of(_host.DocumentTitle),
            [BrowserExtension.Keys.IsLoading] = WorldValue.Of(IsLoading),
            [BrowserExtension.Keys.CanGoBack] = WorldValue.Of(_host.CanGoBack),
            [BrowserExtension.Keys.CanGoForward] = WorldValue.Of(_host.CanGoForward),
        };
        if (_lastStatus is not null && status.All(kv => _lastStatus[kv.Key].Equals(kv.Value)))
            return;
        _lastStatus = status;
        _writeStatus(status);
    }

    public void Dispose()
    {
        _host.NavigationStarting -= OnNavigationStarting;
        _host.NavigationCompleted -= OnNavigationCompleted;
        _host.DocumentTitleChanged -= OnTitleChanged;
        _host.HistoryChanged -= OnHistoryChanged;
        _host.NewWindowRequested -= OnNewWindow;
        _host.DownloadStarting -= OnDownload;
    }
}
