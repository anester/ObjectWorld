using System.Text.Json;
using ObjectWorld.Core;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Spec 23.2: containers, images and volumes as live tables, against a fake engine.</summary>
public sealed class ContainersTests : IAsyncDisposable
{
    private readonly DockerWorld _docker = new();

    public ValueTask DisposeAsync() => _docker.DisposeAsync();

    private const string TwoContainers = """
        [ { "Id": "bbbbbbbbbbbbbbbbbbbb", "Names": ["/shop-web-1"], "Image": "example/web:1", "State": "running", "Status": "Up 2 minutes (unhealthy)", "Created": 1700000000,
            "Labels": { "com.docker.compose.project": "shop", "com.docker.compose.service": "web" },
            "Ports": [ { "PrivatePort": 80, "PublicPort": 8080, "Type": "tcp" }, { "PrivatePort": 443, "Type": "tcp" } ] },
          { "Id": "aaaaaaaaaaaaaaaaaaaa", "Names": ["/job"], "Image": "alpine:3", "State": "exited", "Status": "Exited (0) 1 hour ago", "Labels": null } ]
        """;

    private ContainersObject Connect(string kind = "containers", string labels = "")
    {
        _docker.Docker();
        var id = _docker.Add(DockerExtension.ContainersType, "Containers", ("kind", kind), ("labels", labels));
        _docker.World.GetRuntime<ContainersRuntime>(id).Connect();
        return new ContainersObject(_docker.World, id);
    }

    private static string[] Column(ContainersObject table, string name)
    {
        var result = table.Result!;
        var column = result.Columns.ToList().FindIndex(c => c.Name == name);
        return [.. Enumerable.Range(0, result.RowCount).Select(r => result.GetValue(r, column).AsString())];
    }

    [Fact]
    public void Containers_CarryTheirComposeProject_PortsAndHealth()
    {
        _docker.Fake.Responses["/events?filters=%7B%22type%22%3A%5B%22container%22%5D%7D"] = "";
        _docker.Fake.Responses["/containers/json?all=true"] = TwoContainers;

        var table = Connect();

        Assert.True(_docker.RunUntil(() => table.Result is { RowCount: 2 }));
        Assert.Equal(["job", "shop-web-1"], Column(table, "name"));
        Assert.Equal(["", "shop"], Column(table, "project"));
        Assert.Equal(["", "unhealthy"], Column(table, "health"));
        Assert.Equal(["", "443/tcp, 8080->80/tcp"], Column(table, "ports"));
        Assert.Equal(["aaaaaaaaaaaa", "bbbbbbbbbbbb"], Column(table, "id"));
    }

    [Fact]
    public void ALabel_FiltersTheListAndTheEvents()
    {
        const string Events = "/events?filters=%7B%22type%22%3A%5B%22container%22%5D%2C%22label%22%3A%5B%22app%3Dshop%22%5D%7D";
        const string List = "/containers/json?all=true&filters=%7B%22label%22%3A%5B%22app%3Dshop%22%5D%7D";
        _docker.Fake.Responses[Events] = "";
        _docker.Fake.Responses[List] = "[]";

        var table = Connect(labels: "app=shop");

        Assert.True(_docker.RunUntil(() => table.Result is { RowCount: 0 }));
        Assert.All(_docker.Fake.Requests.ToArray(), path => Assert.Contains("app%3Dshop", path));
    }

    [Fact]
    public void AnEvent_ListsAgain_ButAHealthChecksExecDoesNot()
    {
        _docker.Fake.Responses["/events?filters=%7B%22type%22%3A%5B%22container%22%5D%7D"] =
            """{"Action":"exec_start: true"}""" + "\n" + """{"Action":"start"}""" + "\n";
        _docker.Fake.Responses["/containers/json?all=true"] = "[]";

        Connect();

        // The first list, and one for "start".
        Assert.True(_docker.RunUntil(() => _docker.Fake.Requests.ToArray().Count(p => p.StartsWith("/containers", StringComparison.Ordinal)) >= 2));
        var requests = _docker.Fake.Requests.ToArray();
        Assert.Equal(2, requests.TakeWhile((p, i) => i == 0 || !p.StartsWith("/events", StringComparison.Ordinal)).Count(p => p.StartsWith("/containers", StringComparison.Ordinal)));
    }

    [Fact]
    public void ImagesAndVolumes_AreTables()
    {
        using var images = JsonDocument.Parse("""[ { "Id": "sha256:0123456789abcdef", "RepoTags": ["alpine:3"], "Size": 5000, "Created": 1700000000 }, { "Id": "sha256:ff", "RepoTags": null } ]""");
        using var volumes = JsonDocument.Parse("""{ "Volumes": [ { "Name": "shop_data", "Driver": "local", "CreatedAt": "2026-01-02T03:04:05Z", "Labels": { "com.docker.compose.project": "shop" } } ] }""");

        var table = DockerTables.Build(DockerTables.Images, images.RootElement, DateTimeOffset.UnixEpoch);
        Assert.Equal(["<none>", "alpine:3"], [table.GetValue(0, 0).AsString(), table.GetValue(1, 0).AsString()]);
        Assert.Equal("0123456789ab", table.GetValue(1, 1).AsString());
        Assert.Equal(5000, table.GetValue(1, 2).AsInt());

        var listed = DockerTables.Build(DockerTables.Volumes, volumes.RootElement, DateTimeOffset.UnixEpoch);
        Assert.Equal(["shop_data", "local", "shop"], [.. Enumerable.Range(0, 3).Select(c => listed.GetValue(0, c).AsString())]);
        Assert.Equal("/volumes", DockerTables.ListPath(DockerTables.Volumes, " "));
        Assert.Throws<InvalidOperationException>(() => DockerTables.Kind("networks"));
    }
}
