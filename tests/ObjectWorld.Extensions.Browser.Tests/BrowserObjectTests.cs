using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Browser.Tests;

/// <summary>Spec 11 §5: the script handle reaches the live browser's controller on the world's thread.</summary>
public class BrowserObjectTests
{
    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ObjectId _id;
    private readonly BrowserObject _browser;
    private readonly FakeWebView _view = new();

    public BrowserObjectTests()
    {
        var registry = BuiltInTypes.CreateRegistry();
        registry.Register(BrowserExtension.Definition);
        _world = WorldRuntime.CreateNew(_dispatcher, registry);
        _id = _world.Execute(new CreateObjectCommand(BrowserExtension.TypeKey, "Docs", InitialProperties: new Dictionary<string, WorldValue>
        {
            [BrowserExtension.Keys.Url] = WorldValue.Of("http://127.0.0.1:5000/"),
        })).ObjectId!.Value;
        _browser = new BrowserObject(_world, _id);
    }

    private BrowserController GoLive()
    {
        var controller = new BrowserController(_view, () => new BrowserSettings(_browser.Url, _browser.AllowNavigation, _browser.Zoom), _ => { }, (_, _) => { }, _ => { });
        LiveBrowsers.Register(_world, _id, controller);
        return controller;
    }

    [Fact]
    public void Navigate_goes_through_the_world_thread()
    {
        GoLive();
        _browser.Navigate("127.0.0.1:5000/docs");
        Assert.Empty(_view.Requested);
        _dispatcher.RunPending();
        Assert.Equal(["https://127.0.0.1:5000/docs"], _view.Requested);
    }

    [Fact]
    public void Navigate_throws_for_refused_schemes_and_sites()
    {
        GoLive();
        var scheme = Assert.Throws<ArgumentException>(() => _browser.Navigate("file:///C:/Windows/win.ini"));
        Assert.StartsWith(BrowserUrls.RefusedScheme("file"), scheme.Message);
        Assert.Throws<ArgumentException>(() => _browser.Navigate("bread"));

        _browser.AllowNavigation = "same-site";
        var site = Assert.Throws<InvalidOperationException>(() => _browser.Navigate("http://127.0.0.2/"));
        Assert.Equal("This browser stays on 127.0.0.1.", site.Message);
    }

    [Fact]
    public void Home_back_and_forward_reach_the_page()
    {
        GoLive();
        _browser.Home();
        _browser.Navigate("http://127.0.0.1:5000/two");
        _browser.Back();
        _dispatcher.RunPending();
        Assert.Equal("http://127.0.0.1:5000/", _view.Source);
        _browser.Forward();
        _browser.Reload();
        _browser.Stop();
        _dispatcher.RunPending();
        Assert.Equal("http://127.0.0.1:5000/two", _view.Source);
        Assert.Equal(1, _view.Reloads);
        Assert.Equal(1, _view.Stops);
    }

    [Fact]
    public void Without_a_live_page_methods_explain_why()
    {
        var error = Assert.Throws<InvalidOperationException>(() => _browser.Home());
        Assert.Equal(BrowserObject.NotLive, error.Message);
    }

    [Fact]
    public void A_closed_browser_is_no_longer_reached()
    {
        var controller = GoLive();
        LiveBrowsers.Unregister(_world, _id, controller);
        Assert.Throws<InvalidOperationException>(() => _browser.Reload());
    }

    [Fact]
    public void UseCurrentPage_copies_the_shown_address()
    {
        Assert.Equal("No page is shown yet.", _browser.UseCurrentPageAsStart());
        _world.Execute(new SetPropertyCommand(_id, BrowserExtension.Keys.CurrentUrl, WorldValue.Of("http://127.0.0.1:5000/deep")));
        Assert.Equal("Start page set to http://127.0.0.1:5000/deep.", _browser.UseCurrentPageAsStart());
        Assert.Equal("http://127.0.0.1:5000/deep", _browser.Url);
    }
}
