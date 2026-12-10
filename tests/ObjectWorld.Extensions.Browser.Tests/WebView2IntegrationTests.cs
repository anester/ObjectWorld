using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Browser.Tests;

/// <summary>
/// The real WebView2 in a plain Win32 window, with pages from a loopback listener and a profile under
/// %TEMP% (Spec 11 §6). Skipped when the WebView2 Runtime isn't installed.
/// </summary>
public sealed class WebView2IntegrationTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly string _profile = Path.Combine(Path.GetTempPath(), "objectworld-tests", "browser-profile", Guid.NewGuid().ToString("N"));
    private readonly LoopbackSite _site = new(new()
    {
        ["/"] = ("text/html", LoopbackSite.Html("Home", "<a id='next' href='/two'>two</a>")),
        ["/two"] = ("text/html", LoopbackSite.Html("Page two")),
        ["/opener"] = ("text/html", LoopbackSite.Html("Opener", "<script>window.open('/two', '_blank');</script>")),
        ["/file.bin"] = ("application/octet-stream", "not for saving"),
    });

    private static void SkipWithoutRuntime() =>
        Assert.SkipWhen(WebView2Window.RuntimeVersion() is null, "The Microsoft Edge WebView2 Runtime is not installed.");

    private sealed class Recorder
    {
        public List<(string Slot, WorldValue Data)> Events { get; } = [];
        public List<string> Info { get; } = [];
        public IReadOnlyDictionary<string, WorldValue>? Status { get; set; }
        public TaskCompletionSource Navigated { get; set; } = new();
    }

    private (BrowserController Controller, Recorder Recorder) Attach(WebView2Window window, string start, string allow = "any")
    {
        var recorder = new Recorder();
        var controller = new BrowserController(window, () => new BrowserSettings(start, allow, 100), s => recorder.Status = s,
            (slot, data) =>
            {
                recorder.Events.Add((slot, data));
                if (slot == BrowserExtension.NavigatedSlot)
                    recorder.Navigated.TrySetResult();
            },
            recorder.Info.Add);
        return (controller, recorder);
    }

    private static async Task Next(Recorder recorder)
    {
        await recorder.Navigated.Task.WaitAsync(Timeout);
        recorder.Navigated = new TaskCompletionSource();
    }

    [Fact]
    public void Loads_a_page_goes_back_and_forward_and_reports_status()
    {
        SkipWithoutRuntime();
        var result = Win32Thread.Run(async parent =>
        {
            using var window = new WebView2Window(parent, _profile, inPrivate: false);
            await window.Ready.WaitAsync(Timeout);
            var (controller, recorder) = Attach(window, _site.Root);
            using var _ = controller;

            controller.Start();
            await Next(recorder);
            Assert.Null(controller.Go(_site.Root + "two"));
            await Next(recorder);
            var afterTwo = (recorder.Status!, window.DocumentTitle);
            controller.Back();
            await Next(recorder);
            var afterBack = window.Source;
            return (afterTwo, afterBack, recorder.Events);
        }, Timeout * 2);

        var ((status, title), afterBack, events) = result;
        Assert.Equal(_site.Root + "two", status[BrowserExtension.Keys.CurrentUrl].AsString());
        Assert.True(status[BrowserExtension.Keys.CanGoBack].AsBool());
        Assert.Equal("Page two", title);
        Assert.Equal(_site.Root, afterBack);
        var navigated = events.Where(e => e.Slot == BrowserExtension.NavigatedSlot).Select(e => ((MapValue)e.Data).Entries).ToList();
        Assert.Equal(3, navigated.Count);
        Assert.True(navigated[0]["ok"].AsBool());
        Assert.Equal(200L, navigated[0]["status"].AsInt());
    }

    [Fact]
    public void A_file_url_never_loads()
    {
        SkipWithoutRuntime();
        var (source, info) = Win32Thread.Run(async parent =>
        {
            using var window = new WebView2Window(parent, _profile, inPrivate: true);
            await window.Ready.WaitAsync(Timeout);
            var (controller, recorder) = Attach(window, _site.Root);
            using var _ = controller;
            controller.Start();
            await Next(recorder);
            window.Navigate("file:///C:/Windows/win.ini"); // as if the page itself went there
            await Task.Delay(1000);
            return (window.Source, recorder.Info);
        }, Timeout * 2);

        Assert.Equal(_site.Root, source);
        Assert.Contains(BrowserUrls.RefusedScheme("file"), info);
    }

    [Fact]
    public void A_download_is_blocked()
    {
        SkipWithoutRuntime();
        var (source, info) = Win32Thread.Run(async parent =>
        {
            using var window = new WebView2Window(parent, _profile, inPrivate: true);
            await window.Ready.WaitAsync(Timeout);
            var (controller, recorder) = Attach(window, _site.Root);
            using var _ = controller;
            controller.Start();
            await Next(recorder);
            controller.Go(_site.Root + "file.bin");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!recorder.Info.Contains(BrowserController.DownloadsOff) && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            return (window.Source, recorder.Info);
        }, Timeout * 2);

        Assert.Contains(BrowserController.DownloadsOff, info);
        Assert.Equal(_site.Root, source);
    }

    [Fact]
    public void A_popup_opens_in_the_same_control()
    {
        SkipWithoutRuntime();
        var source = Win32Thread.Run(async parent =>
        {
            using var window = new WebView2Window(parent, _profile, inPrivate: true);
            await window.Ready.WaitAsync(Timeout);
            var (controller, recorder) = Attach(window, _site.Root + "opener");
            using var _ = controller;
            controller.Start();
            await Next(recorder);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (window.Source != _site.Root + "two" && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            return window.Source;
        }, Timeout * 2);

        Assert.Equal(_site.Root + "two", source);
    }

    public void Dispose()
    {
        _site.Dispose();
        // WebView2's processes let go of the profile shortly after the controller closes.
        for (var attempt = 0; attempt < 20 && Directory.Exists(_profile); attempt++)
        {
            try
            {
                Directory.Delete(_profile, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }
}
