using System.Text.Json;
using k8s;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>Access to one cluster's API. Tests use a fake one.</summary>
public interface IKubeApi : IDisposable
{
    /// <summary>The kubeconfig context in use.</summary>
    string Context { get; }

    /// <summary>The JSON at an API path such as <c>/api/v1/pods</c>.</summary>
    Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken);

    /// <summary>The text at a path, line by line as it arrives (watches and followed logs).</summary>
    IAsyncEnumerable<string> LinesAsync(string path, CancellationToken cancellationToken);

    /// <summary>Changes something: POST, PUT, PATCH or DELETE. Only <see cref="ClusterObject"/>'s confirmed changes use it.</summary>
    Task<JsonDocument> SendAsync(HttpMethod method, string path, string? body, string contentType, CancellationToken cancellationToken);

    /// <summary>A stream to a port of a pod, for one connection.</summary>
    Task<Stream> ForwardAsync(string @namespace, string pod, int port, CancellationToken cancellationToken);
}

/// <summary>The real API, through the official client's kubeconfig, certificates and sign-in.</summary>
public sealed class KubeApi : IKubeApi
{
    private readonly k8s.Kubernetes _client;

    private KubeApi(KubernetesClientConfiguration configuration, string context)
    {
        _client = new k8s.Kubernetes(configuration);
        Context = context;
    }

    public string Context { get; }

    /// <summary>
    /// Opens a context of the kubeconfig (empty for its current one). The file is the one
    /// <c>KUBECONFIG</c> names, else the usual one in the profile; it is read, never copied.
    /// </summary>
    public static IKubeApi Open(string context)
    {
        var path = Environment.GetEnvironmentVariable("KUBECONFIG");
        var file = string.IsNullOrWhiteSpace(path) ? null : path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)[0];
        var configuration = KubernetesClientConfiguration.BuildConfigFromConfigFile(file, context.Length > 0 ? context : null);
        return new KubeApi(configuration, context.Length > 0 ? context : configuration.CurrentContext ?? "");
    }

    public async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(path, cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<string> LinesAsync(string path, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await SendAsync(path, cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            yield return line;
    }

    public async Task<JsonDocument> SendAsync(HttpMethod method, string path, string? body, string contentType, CancellationToken cancellationToken)
    {
        using var content = body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, contentType);
        using var response = await SendAsync(path, cancellationToken, method, content).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Stream> ForwardAsync(string @namespace, string pod, int port, CancellationToken cancellationToken)
    {
        var socket = await _client.WebSocketNamespacedPodPortForwardAsync(pod, @namespace, [port], "v4.channel.k8s.io", cancellationToken: cancellationToken).ConfigureAwait(false);
        var demuxer = new StreamDemuxer(socket, StreamType.PortForward);
        demuxer.Start();
        return new ForwardedStream(demuxer.GetStream((byte?)0, (byte?)0), demuxer);
    }

    // Closes the demultiplexer (and its socket) with the data stream.
    private sealed class ForwardedStream(Stream inner, StreamDemuxer demuxer) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        // The demultiplexer's stream blocks, so read off the caller's thread; disposing ends it.
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var bytes = new byte[buffer.Length];
            var read = await Task.Run(() => inner.Read(bytes, 0, bytes.Length), cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            bytes.AsMemory(0, read).CopyTo(buffer);
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                demuxer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken cancellationToken, HttpMethod? method = null, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, new Uri(_client.BaseUri, path.TrimStart('/'))) { Content = content };
        // HTTP/1.1 keeps a long watch from sharing a connection's limits with everything else.
        request.Version = System.Net.HttpVersion.Version11;
        if (_client.Credentials is { } credentials)
            await credentials.ProcessHttpRequestAsync(request, cancellationToken).ConfigureAwait(false);
        var response = await _client.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return response;
        var message = $"{(int)response.StatusCode} {response.ReasonPhrase}";
        try
        {
            // The API explains itself in a Status object.
            using var status = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (status.RootElement.TryGetProperty("message", out var text))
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
