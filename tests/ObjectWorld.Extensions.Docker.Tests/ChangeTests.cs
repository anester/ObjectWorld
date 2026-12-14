namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Spec 23.4: changes are refused while read-only, confirmed and recorded.</summary>
public sealed class ChangeTests : IAsyncDisposable
{
    private readonly DockerWorld _docker = new();
    private readonly List<string> _questions = [];
    private bool _answer = true;

    public ChangeTests() => _docker.World.Alerts.Confirmer = (_, message, _) =>
    {
        _questions.Add(message);
        return Task.FromResult(_answer);
    };

    public ValueTask DisposeAsync() => _docker.DisposeAsync();

    private DockerObject Writable()
    {
        var docker = _docker.Docker();
        docker.ReadOnly = false;
        return docker;
    }

    [Fact]
    public async Task ReadOnly_RefusesWithoutAsking()
    {
        var docker = _docker.Docker();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => docker.StopAsync("web"));

        Assert.Contains("read-only", error.Message);
        Assert.Empty(_questions);
        Assert.Empty(_docker.Fake.Changes);
    }

    [Fact]
    public async Task EachChange_IsConfirmed_AndRecorded()
    {
        var docker = Writable();

        Assert.True(await docker.StartAsync("web"));
        Assert.True(await docker.StopAsync("web"));
        Assert.True(await docker.RestartAsync("web"));
        Assert.True(await docker.RemoveAsync("web"));

        Assert.Equal(["POST /containers/web/start", "POST /containers/web/stop", "POST /containers/web/restart", "DELETE /containers/web"], _docker.Fake.Changes);
        Assert.Equal("Remove container web?", _questions[^1]);
        Assert.Equal(4, _docker.World.Activity.Entries.Count);
    }

    [Fact]
    public async Task ANo_ChangesNothing()
    {
        var docker = Writable();
        _answer = false;

        Assert.False(await docker.RemoveAsync("web"));

        Assert.Empty(_docker.Fake.Changes);
        Assert.Empty(_docker.World.Activity.Entries);
    }

    [Fact]
    public async Task AFailure_IsRecorded_AndThrown()
    {
        var docker = Writable();
        _docker.Fake.Refuse = "409 Conflict: the container is running";

        await Assert.ThrowsAsync<HttpRequestException>(() => docker.RemoveAsync("web"));

        Assert.Single(_docker.World.Activity.Entries);
    }

    [Fact]
    public async Task ReadOnly_TurnedOnWhileAsking_ChangesNothing()
    {
        var docker = Writable();
        _docker.World.Alerts.Confirmer = (_, _, _) =>
        {
            docker.ReadOnly = true;
            return Task.FromResult(true);
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => docker.StopAsync("web"));

        Assert.Empty(_docker.Fake.Changes);
    }
}
