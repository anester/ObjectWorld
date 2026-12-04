using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Http;

/// <param name="ItemsPath">Where the rows are in a JSON response; empty for the whole document.</param>
public sealed record HttpCall(
    string Method,
    string Path,
    IReadOnlyDictionary<string, WorldValue>? Query = null,
    IReadOnlyDictionary<string, WorldValue>? Parameters = null,
    string Body = "",
    string ContentType = "application/json",
    string ItemsPath = "",
    int MaxRows = 10_000);

/// <summary>
/// Runtime of an endpoint: one pooled <see cref="HttpClient"/> (connections recycled every few minutes so
/// DNS changes are picked up), the auth secret resolved per request, and the readOnly/host rules.
/// </summary>
public sealed class HttpEndpointRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    private readonly HttpClient _client = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = false, // a redirect to another host must not carry the auth header there
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = Timeout.InfiniteTimeSpan, // per-request timeout below, so it follows the endpoint's setting
    };

    public async Task<HttpResult> SendAsync(HttpCall call, CancellationToken cancellationToken)
    {
        var endpoint = Context.World.GetSnapshot(Context.Id);
        if (HttpJson.Refusal(call.Method, endpoint.GetProperty("readOnly").AsBool()) is { } refusal)
            throw new InvalidOperationException(refusal);

        var parameters = call.Parameters ?? new Dictionary<string, WorldValue>();
        var uri = HttpJson.Resolve(endpoint.GetProperty("baseUrl").AsString(), call.Path, call.Query ?? new Dictionary<string, WorldValue>(), parameters);
        using var request = new HttpRequestMessage(new HttpMethod(call.Method.ToUpperInvariant()), uri);

        if (endpoint.GetProperty("headers") is MapValue headers)
        {
            foreach (var (name, value) in headers.Entries)
                request.Headers.TryAddWithoutValidation(name, value is StringValue s ? s.Value : value.ToString());
        }
        var authSecret = endpoint.GetProperty("authSecret").AsString();
        if (authSecret.Length > 0)
        {
            var value = Context.Services.Secrets.GetRequired(authSecret, $"HTTP endpoint '{endpoint.Name ?? endpoint.TypeKey}'");
            request.Headers.TryAddWithoutValidation(endpoint.GetProperty("authHeader").AsString(), value);
        }
        if (call.Body.Length > 0 && !HttpJson.ReadMethods.Contains(call.Method))
        {
            var body = HttpJson.Fill(call.Body, parameters, HttpJson.JsonEscape);
            request.Content = new StringContent(body, HttpJson.Utf8, MediaTypeHeaderValue.Parse(call.ContentType));
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(endpoint.GetProperty("timeoutSec").AsInt()));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing, timeout.Token);
        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"{call.Method.ToUpperInvariant()} {uri.GetLeftPart(UriPartial.Path)} did not respond within {endpoint.GetProperty("timeoutSec").AsInt()} s.");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            var at = Context.Services.Time.GetUtcNow();
            if (!response.IsSuccessStatusCode)
                throw new HttpStatusException((int)response.StatusCode, response.ReasonPhrase ?? "", HttpJson.Excerpt(text));

            WorldValue body;
            DataResult table;
            if (HttpJson.IsJson(response.Content.Headers.ContentType?.MediaType) || LooksLikeJson(text))
            {
                using var document = JsonDocument.Parse(text.Length == 0 ? "null" : text);
                body = HttpJson.ToWorldValue(document.RootElement);
                table = HttpJson.ToTable(HttpJson.Select(document.RootElement, call.ItemsPath), at, call.MaxRows);
            }
            else
            {
                body = WorldValue.Of(text);
                var single = new DataResultBuilder([new DataColumn("value", ValueKind.String)]);
                single.AddRow(WorldValue.Of(text));
                table = single.Build(at);
            }
            return new HttpResult((int)response.StatusCode, response.ReasonPhrase ?? "", body, table, stopwatch.Elapsed);
        }
    }

    private static bool LooksLikeJson(string text) => text.TrimStart() is { Length: > 0 } t && (t[0] == '{' || t[0] == '[');

    public override ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A non-2xx response. The message carries the status and the start of the body.</summary>
public sealed class HttpStatusException(int status, string reason, string excerpt)
    : Exception($"HTTP {status} {reason}{(excerpt.Length > 0 ? ": " + excerpt : "")}")
{
    public int Status { get; } = status;
}

/// <summary>Runtime of a request object: sends it via the referenced endpoint and publishes the table.</summary>
public sealed class HttpRequestRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context), IRefreshable
{
    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken) => SendAsync(cancellationToken);

    public async Task<HttpResult> SendAsync(CancellationToken cancellationToken)
    {
        var snapshot = Context.World.GetSnapshot(Context.Id);
        var self = Self;
        try
        {
            if (!snapshot.References.TryGetValue("endpoint", out var endpointId))
                throw new InvalidOperationException("This request has no endpoint. Set its 'endpoint' reference, e.g. request.SetReference(\"endpoint\", api).");
            var endpoint = Context.World.GetRuntime<HttpEndpointRuntime>(endpointId);
            var call = new HttpCall(
                snapshot.GetProperty("method").AsString().Trim(),
                snapshot.GetProperty("path").AsString(),
                Map(snapshot.GetProperty("query")),
                Map(snapshot.GetProperty("parameters")),
                snapshot.GetProperty("body").AsString(),
                snapshot.GetProperty("contentType").AsString(),
                snapshot.GetProperty("itemsPath").AsString(),
                (int)snapshot.GetProperty("maxRows").AsInt());

            var result = await endpoint.SendAsync(call, cancellationToken).ConfigureAwait(false);
            Publish(result.Table);
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["lastStatus"] = WorldValue.Of((long)result.Status),
                ["lastRunAt"] = WorldValue.Of(Context.Services.Time.GetUtcNow()),
                ["rowCount"] = WorldValue.Of((long)result.Table.RowCount),
                ["elapsedMs"] = WorldValue.Of((long)result.Elapsed.TotalMilliseconds),
                ["lastError"] = WorldValue.Of(""),
            }));
            Context.Events.Raise(Context.Id, "Completed", WorldValue.FromObject(new Dictionary<string, object?>
            {
                ["status"] = result.Status,
                ["rows"] = result.Table.RowCount,
                ["elapsedMs"] = (long)result.Elapsed.TotalMilliseconds,
                ["truncated"] = result.Table.Truncated,
            }));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.World.IsClosed)
        {
            var status = ex is HttpStatusException h ? h.Status : 0;
            try
            {
                self.SetProperty("lastError", ex.Message);
                self.SetProperty("lastStatus", (long)status);
            }
            catch (WorldException) { }
            Context.Events.Raise(Context.Id, "Failed", WorldValue.FromObject(new Dictionary<string, object?> { ["status"] = status, ["message"] = ex.Message }));
            throw;
        }
    }

    private static IReadOnlyDictionary<string, WorldValue> Map(WorldValue value) =>
        value is MapValue map ? map.Entries : new Dictionary<string, WorldValue>();
}
