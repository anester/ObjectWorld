using ObjectWorld.Core.Values;
using ObjectWorld.Extensions.Browser;

namespace ObjectWorld.Extensions.Browser.Tests;

public class BrowserUrlsTests
{
    [Theory]
    [InlineData("https://example.com/docs", "https://example.com/docs")]
    [InlineData("  http://example.com  ", "http://example.com/")]
    [InlineData("HTTPS://Example.com/a?b=c#d", "https://example.com/a?b=c#d")]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("docs.example.com/guide/start", "https://docs.example.com/guide/start")]
    [InlineData("localhost:8080/x", "https://localhost:8080/x")]
    [InlineData("localhost", "https://localhost/")]
    [InlineData("127.0.0.1:5000", "https://127.0.0.1:5000/")]
    [InlineData("about:blank", "about:blank")]
    [InlineData("ABOUT:BLANK", "about:blank")]
    public void Address_text_becomes_a_url(string text, string expected)
    {
        Assert.True(BrowserUrls.TryNormalize(text, out var url, out var error), error);
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("how to bake bread")]
    [InlineData("bread")]
    [InlineData("http://")]
    [InlineData("example.")]
    public void Text_that_is_not_an_address_is_not_searched_for(string text)
    {
        Assert.False(BrowserUrls.TryNormalize(text, out _, out var error));
        Assert.Equal(BrowserUrls.EnterAddress, error);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini", "file")]
    [InlineData("javascript:alert(1)", "javascript")]
    [InlineData("mailto:someone@example.com", "mailto")]
    [InlineData("ms-settings:display", "ms-settings")]
    [InlineData("about:settings", "about")]
    public void Other_schemes_are_refused_with_a_reason(string text, string scheme)
    {
        Assert.False(BrowserUrls.TryNormalize(text, out _, out var error));
        Assert.Equal(BrowserUrls.RefusedScheme(scheme), error);
    }

    [Theory]
    [InlineData("about:blank", true)]
    [InlineData("https://example.com", true)]
    [InlineData("http://127.0.0.1:8080/page", true)]
    [InlineData("example.com", false)]
    [InlineData("file:///C:/x.html", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("", false)]
    public void Start_url_validation(string url, bool valid) =>
        Assert.Equal(valid, BrowserUrls.ValidateStartUrl(WorldValue.Of(url)) is null);

    [Theory]
    [InlineData("any", "https://example.com/", "https://other.org/", true)]
    [InlineData("same-site", "https://docs.example.com/", "https://www.example.com/x", true)]
    [InlineData("same-site", "https://example.com/", "http://example.com/y", true)]
    [InlineData("same-site", "https://example.com/", "https://example.org/", false)]
    [InlineData("same-site", "https://example.com/", "https://notexample.com/", false)]
    [InlineData("same-site", "http://127.0.0.1:5000/", "http://127.0.0.1:6000/", true)]
    [InlineData("same-site", "http://127.0.0.1:5000/", "http://127.0.0.2/", false)]
    [InlineData("none", "https://example.com/a", "https://example.com/a", true)]
    [InlineData("none", "https://example.com/a", "https://example.com/a#part", true)]
    [InlineData("none", "https://example.com/a", "https://example.com/b", false)]
    [InlineData("none", "https://example.com/a", "about:blank", true)]
    [InlineData("same-site", "about:blank", "https://example.com/", false)]
    public void AllowNavigation_rules(string mode, string start, string target, bool allowed) =>
        Assert.Equal(allowed, BrowserUrls.AllowsNavigation(mode, start, target));
}
