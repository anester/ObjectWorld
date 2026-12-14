using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>What GitHub said it has left, from the latest answer.</summary>
public sealed record RateLimit(long Remaining, long Limit, DateTimeOffset Reset);

/// <summary>
/// GitHub's REST API. The token goes only to the API's own address: downloads it redirects to are
/// fetched without it.
/// </summary>
public sealed class GitHubApi : IDisposable
{
    public const string AddressVariable = "OBJECTWORLD_GITHUB_API";
    private const int MaxRemembered = 200;

    private readonly Uri _address;
    private readonly Func<string?> _token;
    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(100) };

    // An unchanged answer to a remembered request doesn't count against the rate limit.
    private readonly Dictionary<string, (EntityTagHeaderValue Tag, string Body)> _remembered = [];

    public GitHubApi(Uri address, Func<string?> token)
    {
        _address = address;
        _token = token;
    }

    public RateLimit? RateLimit { get; private set; }

    /// <summary>
    /// GitHub's address, or the one in <see cref="AddressVariable"/> for tests. Only this computer is
    /// accepted there, so it can never send a token to another server.
    /// </summary>
    public static Uri Address(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
            return new Uri("https://api.github.com/");
        return Uri.TryCreate(setting.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.IsLoopback
            ? uri
            : throw new InvalidOperationException($"{AddressVariable} may only name an address on this computer.");
    }

    public async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken)
    {
        (EntityTagHeaderValue Tag, string Body) known;
        bool remembered;
        lock (_remembered)
            remembered = _remembered.TryGetValue(path, out known);
        using var request = Request(HttpMethod.Get, path);
        if (remembered)
            request.Headers.IfNoneMatch.Add(known.Tag);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified && remembered)
            return JsonDocument.Parse(known.Body);
        await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.Headers.ETag is { } tag)
        {
            lock (_remembered)
            {
                if (_remembered.Count >= MaxRemembered)
                    _remembered.Clear();
                _remembered[path] = (tag, body);
            }
        }
        return JsonDocument.Parse(body);
    }

    public async Task PostAsync(string path, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, path);
        using var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A log or an artifact: GitHub answers with where to fetch it from.</summary>
    public async Task<HttpResponseMessage> DownloadAsync(string path, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, path);
        var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently or HttpStatusCode.TemporaryRedirect && response.Headers.Location is { } location)
        {
            response.Dispose();
            var target = new Uri(_address, location);
            if (target.Scheme != "https" && !(_address.IsLoopback && target.IsLoopback))
                throw new HttpRequestException("GitHub sent the download to an address that isn't https.");
            // No token and no other header of ours: this is another server.
            response = await _http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        try
        {
            await EnsureAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            response.Dispose();
            throw;
        }
        return response;
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, new Uri(_address, path.TrimStart('/')));
        request.Headers.UserAgent.ParseAdd("ObjectWorld");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (_token() is { Length: > 0 } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        long? Header(string name) => response.Headers.TryGetValues(name, out var values) && long.TryParse(values.First(), CultureInfo.InvariantCulture, out var number) ? number : null;
        if (Header("x-ratelimit-remaining") is { } remaining && Header("x-ratelimit-limit") is { } limit && Header("x-ratelimit-reset") is { } reset)
            RateLimit = new(remaining, limit, DateTimeOffset.FromUnixTimeSeconds(reset));
        return response;
    }

    private async Task EnsureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests && RateLimit is { Remaining: 0 } used)
            throw new HttpRequestException($"GitHub's rate limit is used up until {used.Reset.ToLocalTime():HH:mm}.");
        var message = $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}";
        try
        {
            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            if (error.RootElement.ValueKind == JsonValueKind.Object && error.RootElement.TryGetProperty("message", out var text))
                message = $"{message}: {text.GetString()}";
        }
        catch (JsonException)
        {
        }
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    public void Dispose() => _http.Dispose();
}
