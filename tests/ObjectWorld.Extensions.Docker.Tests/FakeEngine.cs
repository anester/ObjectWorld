using System.Text;
using System.Text.Json;

namespace ObjectWorld.Extensions.Docker.Tests;

/// <summary>Answers API paths from a dictionary; a path it doesn't know is a 404.</summary>
public sealed class FakeEngine : IDockerApi
{
    public Dictionary<string, string> Responses { get; } = [];

    /// <summary>Raw answers for streams, e.g. framed log lines.</summary>
    public Dictionary<string, byte[]> Streams { get; } = [];

    public List<string> Requests { get; } = [];

    public List<string> Changes { get; } = [];

    public bool Disposed { get; private set; }

    /// <summary>What the next change throws, or null.</summary>
    public string? Refuse { get; set; }

    public Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        Record(path);
        return Responses.TryGetValue(path, out var json)
            ? Task.FromResult(JsonDocument.Parse(json))
            : Task.FromException<JsonDocument>(new HttpRequestException($"404 Not Found: {path}"));
    }

    public Task<Stream> OpenAsync(string path, CancellationToken cancellationToken)
    {
        Record(path);
        if (Streams.TryGetValue(path, out var bytes))
            return Task.FromResult<Stream>(new MemoryStream(bytes));
        if (Responses.TryGetValue(path, out var text))
            return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(text)));
        return Task.FromException<Stream>(new HttpRequestException($"404 Not Found: {path}"));
    }

    public Task SendAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        if (Refuse is { } message)
            return Task.FromException(new HttpRequestException(message));
        lock (Changes)
            Changes.Add($"{method} {path}");
        return Task.CompletedTask;
    }

    private void Record(string path)
    {
        lock (Requests)
            Requests.Add(path);
    }

    public void Dispose() => Disposed = true;
}
