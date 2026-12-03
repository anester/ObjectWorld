using System.Text.Json;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Http.Tests;

public class HttpJsonTests
{
    private static readonly Dictionary<string, WorldValue> None = [];

    [Theory]
    [InlineData("GET", true, false)]
    [InlineData("head", true, false)]
    [InlineData("POST", true, true)]
    [InlineData("DELETE", true, true)]
    [InlineData("POST", false, false)]
    [InlineData("", false, true)]
    [InlineData("GE T", false, true)]
    public void Refusal_FollowsReadOnly(string method, bool readOnly, bool refused) =>
        Assert.Equal(refused, HttpJson.Refusal(method, readOnly) is not null);

    [Theory]
    [InlineData("https://api.test/v1", "orders", "https://api.test/v1/orders")]
    [InlineData("https://api.test/v1/", "/orders", "https://api.test/v1/orders")]
    [InlineData("https://api.test/v1", "", "https://api.test/v1/")]
    public void Resolve_StaysUnderBase(string baseUrl, string path, string expected) =>
        Assert.Equal(expected, HttpJson.Resolve(baseUrl, path, None, None).AbsoluteUri);

    [Theory]
    [InlineData("https://other.test/steal")]
    [InlineData("file:///c:/secrets.txt")]
    public void Resolve_RefusesOtherHosts(string path) =>
        Assert.Throws<InvalidOperationException>(() => HttpJson.Resolve("https://api.test/v1", path, None, None));

    [Fact]
    public void ProtocolRelativePaths_StayOnTheEndpointHost() =>
        Assert.Equal("https://api.test/v1/other.test/steal", HttpJson.Resolve("https://api.test/v1", "//other.test/steal", None, None).AbsoluteUri);

    [Theory]
    [InlineData("ftp://x")]
    [InlineData("not a url")]
    public void Resolve_RequiresHttpBase(string baseUrl) =>
        Assert.Throws<InvalidOperationException>(() => HttpJson.Resolve(baseUrl, "x", None, None));

    [Fact]
    public void Templates_EncodeForWhereTheyGo()
    {
        var p = new Dictionary<string, WorldValue> { ["id"] = WorldValue.Of("a/b c"), ["name"] = WorldValue.Of("Ada \"the\" first") };

        Assert.Equal("https://api.test/v1/orders/a%2Fb%20c", HttpJson.Resolve("https://api.test/v1", "orders/{{id}}", None, p).AbsoluteUri);
        Assert.Equal("{\"name\":\"Ada \\u0022the\\u0022 first\"}", HttpJson.Fill("{\"name\":\"{{name}}\"}", p, HttpJson.JsonEscape));
        Assert.Throws<InvalidOperationException>(() => HttpJson.Fill("{{missing}}", p, s => s));
    }

    [Fact]
    public void Query_IsEncoded_AndMerged()
    {
        var query = new Dictionary<string, WorldValue> { ["q"] = WorldValue.Of("a&b"), ["limit"] = WorldValue.Of(5L) };
        var uri = HttpJson.Resolve("https://api.test/v1", "search?x=1", query, None).AbsoluteUri;

        Assert.Equal("https://api.test/v1/search?x=1&q=a%26b&limit=5", uri);
    }

    [Fact]
    public void Json_MapsToWorldValues()
    {
        using var doc = JsonDocument.Parse("""{"n":1,"d":1.5,"s":"x","b":true,"z":null,"a":[1,"two"],"o":{"k":"v"}}""");
        var map = (MapValue)HttpJson.ToWorldValue(doc.RootElement);

        Assert.Equal(WorldValue.Of(1L), map.Entries["n"]);
        Assert.Equal(WorldValue.Of(1.5), map.Entries["d"]);
        Assert.Equal(WorldValue.Of(true), map.Entries["b"]);
        Assert.True(map.Entries["z"].IsNull);
        Assert.Equal(WorldValue.List(WorldValue.Of(1L), WorldValue.Of("two")), map.Entries["a"]);
        Assert.Equal(WorldValue.Of("v"), ((MapValue)map.Entries["o"]).Entries["k"]);
    }

    [Fact]
    public void ArrayOfObjects_BecomesTable_WithNestedAsJsonText()
    {
        using var doc = JsonDocument.Parse("""[{"id":1,"tags":["a"]},{"id":2,"extra":"x"}]""");
        var table = HttpJson.ToTable(doc.RootElement, DateTimeOffset.UnixEpoch, 100);

        Assert.Equal(["id", "tags", "extra"], table.Columns.Select(c => c.Name));
        Assert.Equal(WorldValue.Of("[\"a\"]"), table.GetValue(0, "tags"));
        Assert.True(table.GetValue(0, "extra").IsNull);
    }

    [Fact]
    public void Tables_AreCapped_AndScalarsAndObjectsHaveShapes()
    {
        using var many = JsonDocument.Parse("[{\"i\":1},{\"i\":2},{\"i\":3}]");
        var capped = HttpJson.ToTable(many.RootElement, DateTimeOffset.UnixEpoch, 2);
        Assert.Equal(2, capped.RowCount);
        Assert.True(capped.Truncated);

        using var numbers = JsonDocument.Parse("[1,2,3]");
        Assert.Equal(["value"], HttpJson.ToTable(numbers.RootElement, DateTimeOffset.UnixEpoch, 100).Columns.Select(c => c.Name));

        using var obj = JsonDocument.Parse("""{"a":1,"b":2}""");
        var row = HttpJson.ToTable(obj.RootElement, DateTimeOffset.UnixEpoch, 100);
        Assert.Equal(1, row.RowCount);
        Assert.Equal(["a", "b"], row.Columns.Select(c => c.Name));
    }

    [Fact]
    public void ItemsPath_SelectsNestedArrays()
    {
        using var doc = JsonDocument.Parse("""{"data":{"items":[{"x":1}],"pages":[{"n":1},{"n":2}]}}""");

        Assert.Equal(JsonValueKind.Array, HttpJson.Select(doc.RootElement, "data.items").ValueKind);
        Assert.Equal(2, HttpJson.Select(doc.RootElement, "data.pages.1.n").GetInt32());
        Assert.Contains("'nope'", Assert.Throws<InvalidOperationException>(() => HttpJson.Select(doc.RootElement, "data.nope")).Message);
    }
}
