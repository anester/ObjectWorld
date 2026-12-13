using System.Text.Json;
using k8s;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>Read access to one cluster's API: only GET. Tests use a fake one.</summary>
public interface IKubeApi : IDisposable
{
    /// <summary>The kubeconfig context in use.</summary>
    string Context { get; }

    /// <summary>The JSON at an API path such as <c>/api/v1/pods</c>.</summary>
    Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken);

    /// <summary>The text at a path, line by line as it arrives (watches and followed logs).</summary>
    IAsyncEnumerable<string> LinesAsync(string path, CancellationToken cancellationToken);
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

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_client.BaseUri, path.TrimStart('/')));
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
