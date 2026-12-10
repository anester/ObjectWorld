using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensions.Browser;
using Keys = ObjectWorld.Extensions.Browser.BrowserExtension.Keys;

namespace ObjectWorld.Extensions.Browser.Tests;

public class BrowserTypeTests
{
    private static PropertyDefinition Property(string key) => BrowserExtension.Definition.Properties[key];

    [Fact]
    public void Definition_is_a_creatable_visual_in_the_web_category()
    {
        var type = BrowserExtension.Definition;
        Assert.Equal("browser.browser", type.Key);
        Assert.True(type.IsVisual);
        Assert.True(type.IsUserCreatable);
        Assert.Equal("Web", type.Category);
        Assert.True(BuiltInTypes.HasGeometry(type));
        Assert.Equal(640.0, Property("width").DefaultValue.AsDouble());
        Assert.Equal(480.0, Property("height").DefaultValue.AsDouble());
        Assert.Contains(BrowserExtension.NavigatedSlot, type.BehaviorSlots);
        Assert.Contains(BrowserExtension.TitleChangedSlot, type.BehaviorSlots);
    }

    [Fact]
    public void Defaults_match_the_spec()
    {
        Assert.Equal("about:blank", Property(Keys.Url).DefaultValue.AsString());
        Assert.True(Property(Keys.ShowAddressBar).DefaultValue.AsBool());
        Assert.True(Property(Keys.ShowNavigation).DefaultValue.AsBool());
        Assert.Equal("any", Property(Keys.AllowNavigation).DefaultValue.AsString());
        Assert.Equal(100.0, Property(Keys.Zoom).DefaultValue.AsDouble());
        Assert.False(Property(Keys.PrivateSession).DefaultValue.AsBool());
    }

    [Theory]
    [InlineData(Keys.CurrentUrl)]
    [InlineData(Keys.PageTitle)]
    [InlineData(Keys.IsLoading)]
    [InlineData(Keys.CanGoBack)]
    [InlineData(Keys.CanGoForward)]
    public void Status_is_runtime_only(string key) => Assert.False(Property(key).Persisted);

    [Theory]
    [InlineData(Keys.Url)]
    [InlineData(Keys.AllowNavigation)]
    [InlineData(Keys.Zoom)]
    public void Settings_are_saved(string key) => Assert.True(Property(key).Persisted);

    [Theory]
    [InlineData(25.0, true)]
    [InlineData(500.0, true)]
    [InlineData(24.9, false)]
    [InlineData(501.0, false)]
    public void Zoom_range(double zoom, bool valid) =>
        Assert.Equal(valid, Property(Keys.Zoom).Validate(WorldValue.Of(zoom), out _) is null);

    [Theory]
    [InlineData("any", true)]
    [InlineData("same-site", true)]
    [InlineData("none", true)]
    [InlineData("anywhere", false)]
    public void AllowNavigation_values(string mode, bool valid) =>
        Assert.Equal(valid, Property(Keys.AllowNavigation).Validate(WorldValue.Of(mode), out _) is null);

    [Fact]
    public void Start_url_rejects_file_urls() =>
        Assert.NotNull(Property(Keys.Url).Validate(WorldValue.Of("file:///C:/x.html"), out _));
}
