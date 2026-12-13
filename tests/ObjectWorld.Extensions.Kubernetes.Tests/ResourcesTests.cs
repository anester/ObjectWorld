using System.Text.Json;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>Spec 18.2: resources as table rows.</summary>
public class ResourceTableTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void Pods_BecomeRows_WithTheReasonAsStatus()
    {
        var rows = KubeJson.Array(Json(FakeCluster.Pods), "items").Select(p => ResourceTables.Row("pods", p));
        var table = ResourceTables.Build("pods", rows, DateTimeOffset.UnixEpoch);

        Assert.Equal(["name", "namespace", "status", "ready", "restarts", "node", "created"], table.Columns.Select(c => c.Name));
        Assert.Equal(["job-1", "mail-1", "shop-1"], Enumerable.Range(0, 3).Select(r => table.GetValue(r, 0).AsString()));
        Assert.Equal("CrashLoopBackOff", table.GetValue(1, 2).AsString());
    }

    [Fact]
    public void Secrets_ShowKeyNames_NeverValues()
    {
        var row = ResourceTables.Row("secrets", Json("""{ "metadata": { "name": "shop", "namespace": "demo" }, "data": { "password": "bm90LXJlYWw=" } }"""));
        Assert.Equal("password", row[2].AsString());
        Assert.DoesNotContain(row, v => v.ToString().Contains("bm90", StringComparison.Ordinal));
    }
}
