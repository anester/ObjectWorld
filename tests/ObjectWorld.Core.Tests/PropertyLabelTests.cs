using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class PropertyLabelTests
{
    [Theory]
    [InlineData("connectionString", "Connection string")]
    [InlineData("refreshSec", "Refresh (s)")]
    [InlineData("elapsedMs", "Elapsed (ms)")]
    [InlineData("baseUrl", "Base URL")]
    [InlineData("sql", "SQL")]
    [InlineData("x", "X")]
    [InlineData("fontSize", "Font size")]
    [InlineData("sortDescending", "Sort descending")]
    [InlineData("itemsPath", "Items path")]
    [InlineData("readOnly", "Read only")]
    public void KeysBecomeReadableLabels(string key, string label) =>
        Assert.Equal(label, PropertyDefinition.Humanize(key));

    [Fact]
    public void DisplayName_WinsOverTheDerivedLabel()
    {
        var property = new PropertyDefinition("maxRows", ValueKind.Int, WorldValue.Of(1L)) { DisplayName = "Row limit" };
        Assert.Equal("Row limit", property.Label);
        Assert.Equal("Max rows", new PropertyDefinition("maxRows", ValueKind.Int, WorldValue.Of(1L)).Label);
    }
}
