using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace ObjectWorld.Extensions.Docker;

/// <summary>Access to one Docker engine's API. Tests use a fake one.</summary>
public interface IDockerApi : IDisposable
{
    /// <summary>The JSON at an API path such as <c>/containers/json</c>.</summary>
    Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken);

    /// <summary>The answer at a path as it arrives (events and followed logs).</summary>
    Task<Stream> OpenAsync(string path, CancellationToken cancellationToken);

    /// <summary>Changes something: POST or DELETE. Only <see cref="DockerObject"/>'s confirmed changes use it.</summary>
    Task SendAsync(HttpMethod method, string path, CancellationToken cancellationToken);
}

/// <summary>
/// The engine's HTTP API, over the named pipe (Windows), a Unix socket or TCP, whichever
/// <c>DOCKER_HOST</c> names. Docker contexts, TLS and SSH are not read or spoken.
/// </summary>
public sealed class DockerApi : IDockerApi
{
    private readonly HttpClient _client;

    private DockerApi(HttpClient client) => _client = client;

    /// <summary>Where the engine listens when <c>DOCKER_HOST</c> names nothing else.</summary>
    public static string DefaultAddress =>
        OperatingSystem.IsWindows() ? "npipe:////./pipe/docker_engine" : "unix:///var/run/docker.sock";

    public static IDockerApi Open() => Open(Environment.GetEnvironmentVariable("DOCKER_HOST"));

    public static IDockerApi Open(string? address)
    {
        address = string.IsNullOrWhiteSpace(address) ? DefaultAddress : address.Trim();
        var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(10) };
        var baseAddress = new Uri("http://docker/");
        if (address.StartsWith("npipe://", StringComparison.OrdinalIgnoreCase))
        {
            // npipe:////./pipe/docker_engine is \\.\pipe\docker_engine.
            var parts = address["npipe://".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts is not [var server, "pipe", var name])
                throw new InvalidOperationException($"Not a named pipe address: {address}");
            handler.ConnectCallback = async (_, cancellationToken) =>
            {
                var pipe = new NamedPipeClientStream(server, name, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await pipe.ConnectAsync(5000, cancellationToken).ConfigureAwait(false);
                    return pipe;
                }
                catch (Exception ex)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                    if (ex is TimeoutException)
                        throw new HttpRequestException("Docker doesn't answer. Is it running?", ex);
                    throw;
                }
            };
        }
        else if (address.StartsWith("unix://", StringComparison.OrdinalIgnoreCase))
        {
            var path = address["unix://".Length..];
            handler.ConnectCallback = async (_, cancellationToken) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            };
        }
        else if (address.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase))
        {
            baseAddress = new Uri("http://" + address["tcp://".Length..].TrimEnd('/') + "/");
        }
        else
        {
            throw new InvalidOperationException($"DOCKER_HOST must start with npipe://, unix:// or tcp://, not {address.Split(':')[0]}.");
        }
        return new DockerApi(new HttpClient(handler) { BaseAddress = baseAddress, Timeout = Timeout.InfiniteTimeSpan });
    }

    public async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        // Streams stay open for as long as they like; a plain question doesn't.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await RequestAsync(HttpMethod.Get, path, limit.Token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, default, limit.Token).ConfigureAwait(false);
    }

    public async Task<Stream> OpenAsync(string path, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(HttpMethod.Get, path, cancellationToken).ConfigureAwait(false);
        // Disposing the stream closes the connection.
        return await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SendAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var response = await RequestAsync(method, path, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> RequestAsync(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path.TrimStart('/'));
        var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        // 304: already started or stopped.
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotModified)
            return response;
        var message = $"{(int)response.StatusCode} {response.ReasonPhrase}";
        try
        {
            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (error.RootElement.TryGetProperty("message", out var text))
                message = $"{message}: {text.GetString()}";
        }
        catch (JsonException)
        {
        }
        finally
        {
            response.Dispose();
        }
        throw new HttpRequestException(message);
    }

    public void Dispose() => _client.Dispose();
}
