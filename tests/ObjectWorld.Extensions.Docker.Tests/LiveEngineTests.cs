using System.Diagnostics;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>
/// Against the local engine, only when <c>OBJECTWORLD_DOCKER_LIVE=1</c>. It makes one container of
/// <c>alpine:3</c> with the label <c>objectworld-test=1</c>, sees only containers with that label, and
/// removes it again. <c>DOCKER_HOST</c> and Docker contexts are not used.
/// </summary>
public sealed class LiveEngineTests : IAsyncDisposable
{
    private const string Label = "objectworld-test=1";
    private readonly string _name = $"ow-test-{Guid.NewGuid():N}";
    private bool _created;

    private static bool Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["-H", DockerApi.DefaultAddress, .. arguments])
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? true : throw new InvalidOperationException(error.Result);
    }

    public ValueTask DisposeAsync()
    {
        if (_created)
            Run("rm", "--force", _name);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task AContainer_IsListed_Read_AndRemoved()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("OBJECTWORLD_DOCKER_LIVE") == "1", "Set OBJECTWORLD_DOCKER_LIVE=1 to use the local Docker.");
        _created = Run("run", "--detach", "--name", _name, "--label", Label, "--network", "none", "alpine:3", "sh", "-c", "echo hello; sleep 600");
        using var api = DockerApi.Open(DockerApi.DefaultAddress);
        var token = TestContext.Current.CancellationToken;

        using (var list = await api.GetAsync(DockerTables.ListPath(DockerTables.Containers, Label), token))
            Assert.Contains(list.RootElement.EnumerateArray().Select(DockerTables.Container), c => c.Name == _name && c.State == "running");

        using (var stats = await api.GetAsync($"/containers/{_name}/stats?stream=false", token))
            Assert.True(ContainerDetailsRuntime.Memory(stats.RootElement) > 0);

        var line = new TaskCompletionSource<string>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using (var log = await api.OpenAsync($"/containers/{_name}/logs?follow=true&stdout=true&stderr=true&tail=10", stop.Token))
        {
            var reading = DockerLogStream.ReadAsync(log, false, text => line.TrySetResult(text), stop.Token);
            Assert.Equal("hello", await line.Task.WaitAsync(TimeSpan.FromSeconds(30), token));
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        }

        await api.SendAsync(HttpMethod.Post, $"/containers/{_name}/stop?t=1", token);
        await api.SendAsync(HttpMethod.Delete, $"/containers/{_name}", token);
        _created = false;
    }
}
