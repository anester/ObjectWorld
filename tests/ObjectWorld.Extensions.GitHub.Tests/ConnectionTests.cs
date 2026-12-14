using ObjectWorld.Core.Commands;

namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>Spec 25.1: the connection, the token and the rate limit.</summary>
public sealed class ConnectionTests : IAsyncDisposable
{
    private readonly GitHubWorld _github = new();

    public ValueTask DisposeAsync() => _github.DisposeAsync();

    private static Dictionary<string, string> Limit(int remaining, string? tag = null)
    {
        var headers = new Dictionary<string, string>
        {
            ["x-ratelimit-remaining"] = remaining.ToString(),
            ["x-ratelimit-limit"] = "5000",
            ["x-ratelimit-reset"] = "1900000000",
        };
        if (tag is not null)
            headers["ETag"] = tag;
        return headers;
    }

    [Fact]
    public async Task TheTokenComesFromTheSecret_AndTheLimitIsReported()
    {
        _github.Fake.Add("/rate_limit", "{}", headers: Limit(4999));
        var github = _github.GitHub();

        Assert.True(github.ReadOnly);
        Assert.Equal("4999 of 5000 requests left", await github.TestAsync());
        Assert.Equal($"Bearer {GitHubWorld.Token}", Assert.Single(_github.Fake.Requests).Authorization);
    }

    [Fact]
    public async Task WithoutASecret_NoTokenIsSent()
    {
        _github.Fake.Add("/rate_limit", "{}");
        await _github.GitHub(token: false).TestAsync();

        Assert.Null(Assert.Single(_github.Fake.Requests).Authorization);
    }

    [Fact]
    public async Task AnUnchangedAnswer_IsAskedForWithItsTag()
    {
        _github.Fake.Add("/rate_limit", "{}", headers: Limit(10, "\"v1\""));
        var github = _github.GitHub();

        await github.TestAsync();
        await github.TestAsync();

        Assert.Equal([null, "\"v1\""], _github.Fake.Requests.Select(r => r.IfNoneMatch));
    }

    [Fact]
    public async Task AUsedUpLimit_SaysUntilWhen()
    {
        _github.Fake.Add("/rate_limit", "{}", 403, Limit(0));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _github.GitHub().TestAsync());

        Assert.Contains("rate limit is used up until", error.Message);
    }

    [Fact]
    public async Task AnUntrustedWorld_SendsNothing()
    {
        _github.Trusted = false;
        var github = _github.GitHub();

        await Assert.ThrowsAsync<InvalidOperationException>(() => github.TestAsync());
        Assert.Empty(_github.Fake.Requests);
    }

    [Fact]
    public async Task ConnectionsDoNotCrossBetweenTheWorldAndAnApp()
    {
        await using var app = new GitHubWorld();
        _github.GitHub();

        Assert.NotNull(ConnectionRuntime.Of(_github.World));
        Assert.Contains("Add a GitHub object", Assert.Throws<InvalidOperationException>(() => ConnectionRuntime.Of(app.World)).Message);
        var second = _github.World.Execute(new CreateObjectCommand(GitHubExtension.ConnectionType, "Another"));
        Assert.Contains("only one GitHub", second.Error);
    }

    [Theory]
    [InlineData("https://example.invalid")]
    [InlineData("http://127.0.0.1.example.invalid")]
    [InlineData("file:///c:/x")]
    public void TheTestAddress_MustBeThisComputer(string address) =>
        Assert.Throws<InvalidOperationException>(() => GitHubApi.Address(address));

    [Fact]
    public void WithoutATestAddress_ItIsGitHubs()
    {
        Assert.Equal("https://api.github.com/", GitHubApi.Address(null).ToString());
        Assert.Equal("http://127.0.0.1:5000/", GitHubApi.Address("http://127.0.0.1:5000").ToString());
    }
}
