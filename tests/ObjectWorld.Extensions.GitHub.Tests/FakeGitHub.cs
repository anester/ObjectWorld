using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ObjectWorld.Extensions.GitHub.Tests;

/// <summary>A GitHub on 127.0.0.1: answers paths from a dictionary and remembers what was asked.</summary>
public sealed class FakeGitHub : IDisposable
{
    public sealed record Answer(string Body, int Status = 200, Dictionary<string, string>? Headers = null);

    public sealed record Asked(string Method, string Path, string? Authorization, string? IfNoneMatch);

    private readonly HttpListener _listener = new();

    public FakeGitHub()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Address = $"http://127.0.0.1:{port}";
        _listener.Prefixes.Add(Address + "/");
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    public string Address { get; }

    public Dictionary<string, Answer> Answers { get; } = [];

    private readonly List<Asked> _asked = [];

    public IReadOnlyList<Asked> Requests
    {
        get
        {
            lock (_asked)
                return [.. _asked];
        }
    }

    public void Add(string path, string body, int status = 200, Dictionary<string, string>? headers = null) => Answers[path] = new(body, status, headers);

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                var request = context.Request;
                var path = request.Url!.PathAndQuery;
                lock (_asked)
                    _asked.Add(new(request.HttpMethod, path, request.Headers["Authorization"], request.Headers["If-None-Match"]));
                var answer = Answers.GetValueOrDefault(path) ?? new Answer("""{ "message": "Not Found" }""", 404);
                var response = context.Response;
                response.StatusCode = answer.Status;
                if (answer.Headers?.GetValueOrDefault("ETag") is { } tag && request.Headers["If-None-Match"] == tag)
                    response.StatusCode = 304;
                foreach (var (name, value) in answer.Headers ?? [])
                    response.AddHeader(name, value);
                if (response.StatusCode != 304)
                {
                    var bytes = Encoding.UTF8.GetBytes(answer.Body);
                    response.ContentLength64 = bytes.Length;
                    await response.OutputStream.WriteAsync(bytes);
                }
                response.Close();
            }
            catch (Exception) when (!_listener.IsListening)
            {
                return;
            }
        }
    }

    public void Dispose() => _listener.Close();
}
