using System.Runtime.CompilerServices;
using System.Text.Json;

namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>A cluster made of canned JSON by path. Everything in it is made up.</summary>
public sealed class FakeCluster : IKubeApi
{
    public Dictionary<string, string> Responses { get; } = [];
    public List<string> Requests { get; } = [];
    public bool Disposed { get; private set; }

    public string Context => "fake";

    public Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        lock (Requests)
            Requests.Add(path);
        return Responses.TryGetValue(path, out var json)
            ? Task.FromResult(JsonDocument.Parse(json))
            : Task.FromException<JsonDocument>(new HttpRequestException($"404 Not Found: {path}"));
    }

    public async IAsyncEnumerable<string> LinesAsync(string path, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        lock (Requests)
            Requests.Add(path);
        await Task.Yield();
        if (Responses.TryGetValue(path, out var text))
        {
            foreach (var line in text.Split('\n'))
                yield return line;
        }
    }

    public List<string> Forwards { get; } = [];

    /// <summary>The far end of a forward answers with this.</summary>
    public string ForwardReply { get; set; } = "hello";

    public Task<Stream> ForwardAsync(string @namespace, string pod, int port, CancellationToken cancellationToken)
    {
        lock (Forwards)
            Forwards.Add($"{@namespace}/{pod}:{port}");
        return Task.FromResult<Stream>(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(ForwardReply)));
    }

    /// <summary>Changes asked for, as "METHOD path body".</summary>
    public List<string> Changes { get; } = [];

    public Task<JsonDocument> SendAsync(HttpMethod method, string path, string? body, string contentType, CancellationToken cancellationToken)
    {
        lock (Changes)
            Changes.Add($"{method} {path} {body}");
        return Task.FromResult(JsonDocument.Parse(Responses.GetValueOrDefault($"{method} {path}", "{}")));
    }

    public void Dispose() => Disposed = true;

    public const string Pods = """
        { "items": [
          { "metadata": { "namespace": "demo", "name": "shop-1", "creationTimestamp": "2026-01-05T10:00:00Z" },
            "spec": { "nodeName": "node-a" },
            "status": { "phase": "Running", "containerStatuses": [ { "ready": true, "restartCount": 1, "state": { "running": {} } } ] } },
          { "metadata": { "namespace": "demo", "name": "mail-1" },
            "status": { "phase": "Running", "containerStatuses": [ { "ready": false, "restartCount": 7, "state": { "waiting": { "reason": "CrashLoopBackOff" } } } ] } },
          { "metadata": { "namespace": "demo", "name": "job-1" },
            "status": { "phase": "Pending", "conditions": [ { "type": "PodScheduled", "status": "False", "reason": "Unschedulable" } ] } }
        ] }
        """;
}
