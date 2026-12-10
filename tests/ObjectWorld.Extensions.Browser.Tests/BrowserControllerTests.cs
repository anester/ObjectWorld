using ObjectWorld.Core.Values;
using ObjectWorld.Extensions.Browser;
using Keys = ObjectWorld.Extensions.Browser.BrowserExtension.Keys;

namespace ObjectWorld.Extensions.Browser.Tests;

/// <summary>A web view that "loads" every page it is sent to at once, with a history like a browser's.</summary>
internal sealed class FakeWebView : IWebViewHost
{
    private readonly List<(string Url, string Title)> _history = [];
    private int _index = -1;

    public List<string> Requested { get; } = [];
    public int Status { get; set; } = 200;

    public string Source => _index < 0 ? "" : _history[_index].Url;
    public string DocumentTitle => _index < 0 ? "" : _history[_index].Title;
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index < _history.Count - 1;
    public double ZoomFactor { get; set; } = 1.0;
    public int Reloads { get; private set; }
    public int Stops { get; private set; }

    public void Navigate(string url)
    {
        Requested.Add(url);
        if (!Start(url))
            return;
        _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add((url, ""));
        _index++;
        Complete();
    }

    /// <summary>What happens when the page itself (a link, a redirect) goes to <paramref name="url"/>.</summary>
    public void PageNavigates(string url) => Navigate(url);

    public void SetTitle(string title)
    {
        _history[_index] = (_history[_index].Url, title);
        DocumentTitleChanged?.Invoke(this, EventArgs.Empty);
    }

    public void GoBack() => Move(-1);
    public void GoForward() => Move(1);
    public void Reload() { Reloads++; Complete(); }
    public void Stop() => Stops++;

    private void Move(int by)
    {
        if (!Start(_history[_index + by].Url))
            return;
        _index += by;
        Complete();
    }

    private bool Start(string url)
    {
        var args = new WebNavigationStarting(url);
        NavigationStarting?.Invoke(this, args);
        return !args.Cancel;
    }

    private void Complete()
    {
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        NavigationCompleted?.Invoke(this, new WebNavigationCompleted(Status is >= 200 and < 400, Status));
    }

    public event EventHandler<WebNavigationStarting>? NavigationStarting;
    public event EventHandler<WebNavigationCompleted>? NavigationCompleted;
    public event EventHandler? DocumentTitleChanged;
    public event EventHandler? HistoryChanged;
    public event EventHandler<WebNewWindow>? NewWindowRequested;
    public event EventHandler<WebDownload>? DownloadStarting;

    /// <summary>The page calls window.open; returns whether a new window would have opened.</summary>
    public bool PageOpensWindow(string url)
    {
        var args = new WebNewWindow(url);
        NewWindowRequested?.Invoke(this, args);
        return !args.Handled;
    }

    /// <summary>The page starts a download; returns whether it would have gone ahead.</summary>
    public bool PageDownloads(string url)
    {
        var args = new WebDownload(url);
        DownloadStarting?.Invoke(this, args);
        return !args.Cancel;
    }
}

public class BrowserControllerTests
{
    private readonly FakeWebView _view = new();
    private readonly List<IReadOnlyDictionary<string, WorldValue>> _status = [];
    private readonly List<(string Slot, WorldValue Data)> _events = [];
    private readonly List<string> _info = [];
    private BrowserSettings _settings = new("http://127.0.0.1:5000/home", "any", 100);

    private BrowserController Create() => new(_view, () => _settings, _status.Add, (slot, data) => _events.Add((slot, data)), _info.Add);

    private static Dictionary<string, WorldValue> Data(WorldValue value) => ((MapValue)value).Entries.ToDictionary(e => e.Key, e => e.Value);

    [Fact]
    public void Start_loads_the_start_page_at_the_set_zoom()
    {
        _settings = _settings with { Zoom = 150 };
        Create().Start();
        Assert.Equal(["http://127.0.0.1:5000/home"], _view.Requested);
        Assert.Equal(1.5, _view.ZoomFactor);
    }

    [Fact]
    public void Run_mode_scale_multiplies_the_zoom()
    {
        _settings = _settings with { Zoom = 200 };
        Create().ApplyZoom(0.5);
        Assert.Equal(1.0, _view.ZoomFactor);
    }

    [Fact]
    public void Address_text_is_normalized_and_loaded()
    {
        Assert.Null(Create().Go("127.0.0.1:5000/docs"));
        Assert.Equal("https://127.0.0.1:5000/docs", _view.Requested.Single());
    }

    [Theory]
    [InlineData("how to bake bread", BrowserUrls.EnterAddress)]
    [InlineData("file:///C:/Windows/win.ini", "file: addresses are not opened in ObjectWorld's browser.")]
    public void Address_text_that_cannot_load_is_refused_with_a_reason(string text, string reason)
    {
        Assert.Equal(reason, Create().Go(text));
        Assert.Empty(_view.Requested);
    }

    [Fact]
    public void Same_site_refuses_other_sites_from_the_address_bar()
    {
        _settings = _settings with { AllowNavigation = "same-site" };
        var browser = Create();
        Assert.Equal("This browser stays on 127.0.0.1.", browser.Go("http://127.0.0.2/"));
        Assert.Null(browser.Go("http://127.0.0.1:6000/x"));
    }

    [Fact]
    public void Links_the_page_follows_are_checked_too()
    {
        _settings = _settings with { AllowNavigation = "none" };
        var browser = Create();
        browser.Start();
        _view.PageNavigates("http://127.0.0.1:5000/elsewhere");
        Assert.Equal("http://127.0.0.1:5000/home", _view.Source);
        Assert.Equal(["This browser stays on its start page."], _info);
    }

    [Fact]
    public void A_file_link_in_the_page_is_cancelled()
    {
        Create().Start();
        _view.PageNavigates("file:///C:/Windows/win.ini");
        Assert.Equal("http://127.0.0.1:5000/home", _view.Source);
        Assert.Equal([BrowserUrls.RefusedScheme("file")], _info);
    }

    [Fact]
    public void Status_follows_the_page_and_history()
    {
        var browser = Create();
        browser.Start();
        browser.Go("http://127.0.0.1:5000/two");
        var status = _status[^1];
        Assert.Equal("http://127.0.0.1:5000/two", status[Keys.CurrentUrl].AsString());
        Assert.True(status[Keys.CanGoBack].AsBool());
        Assert.False(status[Keys.CanGoForward].AsBool());
        Assert.False(status[Keys.IsLoading].AsBool());

        browser.Back();
        status = _status[^1];
        Assert.Equal("http://127.0.0.1:5000/home", status[Keys.CurrentUrl].AsString());
        Assert.False(status[Keys.CanGoBack].AsBool());
        Assert.True(status[Keys.CanGoForward].AsBool());

        browser.Forward();
        Assert.Equal("http://127.0.0.1:5000/two", _status[^1][Keys.CurrentUrl].AsString());
    }

    [Fact]
    public void Status_is_written_only_when_it_changes()
    {
        Create().Start();
        var count = _status.Count;
        _view.SetTitle("");
        Assert.Equal(count, _status.Count);
    }

    [Fact]
    public void Navigated_carries_url_title_ok_and_status()
    {
        _view.Status = 404;
        Create().Start();
        var (slot, data) = Assert.Single(_events);
        Assert.Equal(BrowserExtension.NavigatedSlot, slot);
        var map = Data(data);
        Assert.Equal("http://127.0.0.1:5000/home", map["url"].AsString());
        Assert.False(map["ok"].AsBool());
        Assert.Equal(404L, map["status"].AsInt());
    }

    [Fact]
    public void TitleChanged_updates_the_status_and_raises_the_slot()
    {
        Create().Start();
        _view.SetTitle("Home page");
        Assert.Equal("Home page", _status[^1][Keys.PageTitle].AsString());
        var (slot, data) = _events[^1];
        Assert.Equal(BrowserExtension.TitleChangedSlot, slot);
        Assert.Equal("Home page", Data(data)["title"].AsString());
    }

    [Fact]
    public void Home_falls_back_to_blank_for_an_invalid_start_page()
    {
        _settings = _settings with { StartUrl = "file:///C:/x.html" };
        Create().Home();
        Assert.Equal(["about:blank"], _view.Requested);
    }

    [Fact]
    public void Back_and_forward_do_nothing_without_history()
    {
        var browser = Create();
        browser.Back();
        browser.Forward();
        Assert.Empty(_view.Requested);
    }

    [Fact]
    public void Dispose_stops_listening()
    {
        var browser = Create();
        browser.Dispose();
        _view.Navigate("http://127.0.0.1:5000/x");
        Assert.Empty(_status);
        Assert.Empty(_events);
    }

    [Fact]
    public void Popups_open_in_the_same_browser()
    {
        Create().Start();
        Assert.False(_view.PageOpensWindow("http://127.0.0.1:5000/popup"));
        Assert.Equal("http://127.0.0.1:5000/popup", _view.Source);
    }

    [Fact]
    public void Popups_follow_allowNavigation()
    {
        _settings = _settings with { AllowNavigation = "same-site" };
        Create().Start();
        Assert.False(_view.PageOpensWindow("http://127.0.0.2/ad"));
        Assert.Equal("http://127.0.0.1:5000/home", _view.Source);
        Assert.Equal(["This browser stays on 127.0.0.1."], _info);
    }

    [Fact]
    public void Downloads_are_blocked_with_a_message()
    {
        Create().Start();
        Assert.False(_view.PageDownloads("http://127.0.0.1:5000/file.zip"));
        Assert.Equal([BrowserController.DownloadsOff], _info);
    }
}
