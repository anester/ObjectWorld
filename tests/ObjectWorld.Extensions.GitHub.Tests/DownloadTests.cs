namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>Spec 25.3: job logs and artifacts.</summary>
public sealed class DownloadTests : IAsyncDisposable
{
    private readonly GitHubWorld _github = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "github", Guid.NewGuid().ToString("N"));

    public async ValueTask DisposeAsync()
    {
        await _github.DisposeAsync();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    // The download is somewhere else, as GitHub does it: "localhost" is another host than 127.0.0.1.
    private void Redirect(string from, string to, string body)
    {
        var other = _github.Fake.Address.Replace("127.0.0.1", "localhost");
        _github.Fake.Add(from, "", 302, new() { ["Location"] = $"{other}{to}" });
        _github.Fake.Add(to, body);
    }

    [Fact]
    public void AJobsLog_IsFetched_WithoutItsColours_AndTheTokenStaysAtTheApi()
    {
        _github.Fake.Add("/repos/example/shop/actions/jobs/70/logs", "", 302, new() { ["Location"] = "/blob/70" });
        _github.Fake.Add("/blob/70", "\u001b[31mFailed\u001b[0m: 1 test\ndone\n");
        _github.GitHub();
        var id = _github.Add(GitHubExtension.JobLogType, "Log", ("repository", "example/shop"), ("job", "70"));
        var log = new JobLogObject(_github.World, id);

        Assert.True(_github.RunUntil(() => log.Lines.Contains("done")));
        Assert.Equal("Failed: 1 test", log.Lines[^2]);
        var requests = _github.Fake.Requests;
        Assert.NotNull(requests.Last(r => r.Path.EndsWith("/logs", StringComparison.Ordinal)).Authorization);
        Assert.Null(requests.Last(r => r.Path == "/blob/70").Authorization);
    }

    [Fact]
    public void WithoutAToken_TheLogSaysWhy_AndNothingIsAsked()
    {
        _github.GitHub(token: false);
        var id = _github.Add(GitHubExtension.JobLogType, "Log", ("repository", "example/shop"), ("job", "70"));
        var log = new JobLogObject(_github.World, id);

        Assert.True(_github.RunUntil(() => log.Lines.Any(l => l.Contains("needs a token", StringComparison.Ordinal))));
        Assert.Empty(_github.Fake.Requests);
    }

    [Fact]
    public async Task Artifacts_AreSaved_UnderSafeNames_WithoutWritingOver()
    {
        _github.Fake.Add("/repos/example/shop/actions/runs/7/artifacts?per_page=100",
            """{ "artifacts": [ { "id": 1, "name": "../../escape" }, { "id": 2, "name": "old", "expired": true } ] }""");
        Redirect("/repos/example/shop/actions/artifacts/1/zip", "/blob/1", "zip");
        var github = _github.GitHub();

        var first = Assert.Single(await github.DownloadArtifactsAsync("example/shop", 7, _folder));
        var second = Assert.Single(await github.DownloadArtifactsAsync("example/shop", 7, _folder));

        Assert.Equal(_folder, Path.GetDirectoryName(first));
        Assert.NotEqual(first, second);
        Assert.Equal("zip", File.ReadAllText(second));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
        Assert.Null(_github.Fake.Requests.Last(r => r.Path == "/blob/1").Authorization);
    }
}
