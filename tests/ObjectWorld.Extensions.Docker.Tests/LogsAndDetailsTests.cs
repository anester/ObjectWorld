using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Spec 23.3: a container's log and details, against a fake engine.</summary>
public sealed class LogsAndDetailsTests : IAsyncDisposable
{
    private readonly DockerWorld _docker = new();

    public ValueTask DisposeAsync() => _docker.DisposeAsync();

    private const string Inspect = """
        { "Name": "/web", "RestartCount": 2,
          "State": { "Status": "running", "Running": true, "Health": { "Status": "healthy" } },
          "Config": { "Image": "example/web:1", "Tty": false, "Cmd": ["serve", "--port", "80"], "Env": ["API_KEY=hunter2", "A=1"], "Labels": { "app": "shop" } },
          "HostConfig": { "RestartPolicy": { "Name": "always" } },
          "NetworkSettings": { "Ports": { "80/tcp": [ { "HostIp": "127.0.0.1", "HostPort": "8080" } ], "443/tcp": null }, "Networks": { "shop_default": {} } },
          "Mounts": [ { "Type": "volume", "Name": "shop_data", "Destination": "/data", "RW": false } ] }
        """;

    private static byte[] Frame(byte output, string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var header = new byte[8];
        header[0] = output;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), body.Length);
        return [.. header, .. body];
    }

    private static async Task<List<string>> Read(byte[] bytes, bool terminal)
    {
        var lines = new List<string>();
        await DockerLogStream.ReadAsync(new MemoryStream(bytes), terminal, lines.Add, CancellationToken.None);
        return lines;
    }

    [Fact]
    public async Task FramedOutput_IsSplitIntoLines_EachOutputOnItsOwn()
    {
        byte[] bytes = [.. Frame(1, "start"), .. Frame(2, "oh no\n"), .. Frame(1, "ed\nready\r\n"), .. Frame(1, "half")];

        Assert.Equal(["oh no", "started", "ready", "half"], await Read(bytes, terminal: false));
    }

    [Fact]
    public async Task ATerminalsOutput_IsTakenAsItIs() =>
        Assert.Equal(["one", "two"], await Read(Encoding.UTF8.GetBytes("one\ntwo\n"), terminal: true));

    [Fact]
    public void ContainerLogs_FollowTheContainer()
    {
        _docker.Fake.Responses["/containers/web/json"] = Inspect;
        _docker.Fake.Streams["/containers/web/logs?follow=true&stdout=true&stderr=true&tail=200"] = [.. Frame(1, "hello\n")];
        _docker.Docker();
        var id = _docker.Add(DockerExtension.LogsType, "Logs", ("container", "web"));
        var logs = new ContainerLogsObject(_docker.World, id);

        Assert.True(_docker.RunUntil(() => logs.Lines.Count > 0));
        Assert.Equal("hello", logs.Lines[0]);
    }

    [Fact]
    public void Details_HideEnvironmentValues()
    {
        using var json = JsonDocument.Parse(Inspect);

        var text = ContainerDetailsRuntime.Describe(json.RootElement);

        Assert.DoesNotContain("hunter2", text);
        Assert.Contains("Environment (values hidden):\n  A\n  API_KEY\n", text);
        Assert.Contains("127.0.0.1:8080 -> 80/tcp", text);
        Assert.Contains("shop_data -> /data (volume, read-only)", text);
        Assert.Contains("Command: serve --port 80\n", text);
        Assert.Contains("Restarts: 2\n", text);
    }

    [Fact]
    public void Details_ShowCpuAndMemory()
    {
        _docker.Fake.Responses["/containers/web/json"] = Inspect;
        _docker.Fake.Responses["/containers/web/stats?stream=false"] = """
            { "cpu_stats": { "cpu_usage": { "total_usage": 300 }, "system_cpu_usage": 2000, "online_cpus": 4 },
              "precpu_stats": { "cpu_usage": { "total_usage": 100 }, "system_cpu_usage": 1000 },
              "memory_stats": { "usage": 3145728, "stats": { "inactive_file": 1048576 } } }
            """;
        _docker.Docker();
        var id = _docker.Add(DockerExtension.DetailsType, "Details", ("container", "web"));
        var details = new ContainerDetailsObject(_docker.World, id);

        Assert.True(_docker.RunUntil(() => details.Details.Length > 0));
        Assert.Equal(80, details.Cpu);
        Assert.Equal(2, details.Memory);
    }
}
