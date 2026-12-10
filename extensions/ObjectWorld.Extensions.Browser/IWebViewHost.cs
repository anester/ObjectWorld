namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// What <see cref="BrowserController"/> needs from a web view: WebView2 in the app, a fake in tests
/// (Spec 11 §6). Members are called and events raised on the UI thread.
/// </summary>
public interface IWebViewHost
{
    /// <summary>The address shown now, or "" before the first page.</summary>
    string Source { get; }

    string DocumentTitle { get; }
    bool CanGoBack { get; }
    bool CanGoForward { get; }

    /// <summary>Page zoom, 1.0 = 100 %.</summary>
    double ZoomFactor { get; set; }

    void Navigate(string url);
    void GoBack();
    void GoForward();
    void Reload();
    void Stop();

    /// <summary>Before any navigation, including links the user clicks; set <see cref="WebNavigationStarting.Cancel"/> to refuse it.</summary>
    event EventHandler<WebNavigationStarting>? NavigationStarting;

    event EventHandler<WebNavigationCompleted>? NavigationCompleted;

    event EventHandler? DocumentTitleChanged;

    /// <summary>Back/Forward availability may have changed.</summary>
    event EventHandler? HistoryChanged;

    /// <summary>The page asks for a new window (<c>window.open</c>, <c>target=_blank</c>); set Handled to keep it here.</summary>
    event EventHandler<WebNewWindow>? NewWindowRequested;

    /// <summary>A download is about to start; set Cancel to block it.</summary>
    event EventHandler<WebDownload>? DownloadStarting;
}

public sealed class WebNewWindow(string uri) : EventArgs
{
    public string Uri { get; } = uri;
    public bool Handled { get; set; }
}

public sealed class WebDownload(string uri) : EventArgs
{
    public string Uri { get; } = uri;
    public bool Cancel { get; set; }
}

public sealed class WebNavigationStarting(string uri) : EventArgs
{
    public string Uri { get; } = uri;
    public bool Cancel { get; set; }
}

/// <param name="ok">Whether the page loaded.</param>
/// <param name="status">The HTTP status code, or 0 when there was none (e.g. a connection error).</param>
public sealed class WebNavigationCompleted(bool ok, int status) : EventArgs
{
    public bool Ok { get; } = ok;
    public int Status { get; } = status;
}
