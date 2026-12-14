namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Spec 23.5: what pops up, what is listed, and what goes away again.</summary>
public sealed class HealthTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly DockerWorld _docker = new();

    public ValueTask DisposeAsync() => _docker.DisposeAsync();

    private static ContainerHealth Container(string name, string state = "running", long exit = 0, bool oom = false, long restarts = 0, int minutes = 60, string health = "") =>
        new(name, state, exit, oom, restarts, Now.AddMinutes(-minutes), health);

    [Fact]
    public void TheRules()
    {
        var found = HealthRules.Evaluate(
        [
            Container("fine"),
            Container("done", "exited"),
            Container("stopped", "exited", exit: 137),
            Container("terminated", "exited", exit: 143),
            Container("broken", "exited", exit: 1),
            Container("greedy", "exited", exit: 137, oom: true),
            Container("looping", "restarting", exit: 1, restarts: 5),
            Container("flapping", restarts: 3, minutes: 1),
            Container("settled", restarts: 8, minutes: 60),
            Container("sick", health: "unhealthy"),
        ], Now);

        Assert.Equal(["exited:broken", "exited:greedy", "restarting:looping", "restarting:flapping", "unhealthy:sick"], found.Select(f => f.Key));
        Assert.Equal([true, true, true, true, false], found.Select(f => f.PopUp));
    }

    [Fact]
    public void Alerts_AreRaised_AndTheColourFollows()
    {
        _docker.Fake.Responses["/containers/json?all=true"] = """[ { "Id": "a1", "Names": ["/web"] }, { "Id": "b2", "Names": ["/noisy"] }, { "Id": "c3", "Names": ["/gone"] } ]""";
        _docker.Fake.Responses["/containers/a1/json"] = """{ "Name": "/web", "State": { "Status": "exited", "ExitCode": 2 } }""";
        _docker.Docker();
        var id = _docker.Add(DockerExtension.HealthType, "Health", ("ignored", "noisy"));
        var health = new DockerHealthObject(_docker.World, id);

        Assert.True(_docker.RunUntil(() => health.Color == "red"));
        Assert.Equal("web exited with an error", health.Reasons);
        Assert.Equal("docker:exited:web", Assert.Single(_docker.World.Alerts.All).Key);
    }
}
