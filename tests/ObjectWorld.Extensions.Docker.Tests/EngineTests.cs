using System.IO.Pipes;
using System.Text;
using ObjectWorld.Core.Commands;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Spec 23.1: the Docker object and how it reaches the engine.</summary>
public sealed class EngineTests : IAsyncDisposable
{
    private readonly DockerWorld _docker = new();

    public ValueTask DisposeAsync() => _docker.DisposeAsync();

    [Fact]
    public async Task VersionAsync_AsksTheEngine_AndItIsReadOnlyByDefault()
    {
        _docker.Fake.Responses["/version"] = """{ "Version": "99.1.0" }""";
        var docker = _docker.Docker();

        Assert.True(docker.ReadOnly);
        Assert.Equal("99.1.0", await docker.VersionAsync());
    }

    [Fact]
    public void AWorld_HasAtMostOne()
    {
        _docker.Docker();
        var second = _docker.World.Execute(new CreateObjectCommand(DockerExtension.EngineType, "Another"));
        Assert.Contains("only one Docker", second.Error);
    }

    [Fact]
    public async Task AnUntrustedWorld_DoesNotConnect()
    {
        _docker.Trusted = false;
        var docker = _docker.Docker();

        await Assert.ThrowsAsync<InvalidOperationException>(() => docker.VersionAsync());
        Assert.Equal(0, _docker.Opened);
    }

    [Fact]
    public async Task ConnectionsDoNotCrossBetweenTheWorldAndAnApp()
    {
        await using var app = new DockerWorld();
        _docker.Docker();

        Assert.NotNull(EngineRuntime.Of(_docker.World));
        Assert.Contains("Add a Docker object", Assert.Throws<InvalidOperationException>(() => EngineRuntime.Of(app.World)).Message);
    }

    [Theory]
    [InlineData("ssh://someone@example.invalid")]
    [InlineData("npipe:////./elsewhere")]
    public void OtherAddresses_AreRefused(string address) =>
        Assert.Throws<InvalidOperationException>(() => DockerApi.Open(address));

    [Fact]
    public async Task TheApi_SpeaksHttpOverANamedPipe()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Named pipes are a Windows address.");
        var name = $"ow-test-{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var served = Task.Run(async () =>
        {
            await pipe.WaitForConnectionAsync();
            var request = new StringBuilder();
            var buffer = new byte[1024];
            while (!request.ToString().Contains("\r\n\r\n"))
                request.Append(Encoding.ASCII.GetString(buffer, 0, await pipe.ReadAsync(buffer)));
            const string body = """{ "message": "No such container: web" }""";
            await pipe.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 404 Not Found\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
            await pipe.FlushAsync();
            return request.ToString();
        });

        using var api = DockerApi.Open($"npipe:////./pipe/{name}");
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => api.GetAsync("/containers/web/json", CancellationToken.None));

        Assert.Contains("No such container: web", error.Message);
        Assert.StartsWith("GET /containers/web/json HTTP/1.1", await served);
    }
}
