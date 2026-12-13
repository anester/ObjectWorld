using ObjectWorld.Core;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Observability;

/// <summary>Something that should be in the alerts list now.</summary>
public sealed record Finding(string Key, string Title, string Detail, bool PopUp);

/// <summary>"&gt; 1000" or "&lt; 1", held for a number of minutes before it counts.</summary>
public sealed record Threshold(bool Above, double Limit, double Minutes)
{
    public static Threshold? Parse(string text, double minutes)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        return text[0] is '>' or '<' && double.TryParse(text[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var limit)
            ? new(text[0] == '>', limit, Math.Max(0, minutes))
            : throw new FormatException($"A threshold looks like '> 1000' or '< 1', not '{text}'.");
    }

    public bool Crossed(double value) => Above ? value > Limit : value < Limit;

    public override string ToString() => FormattableString.Invariant($"{(Above ? '>' : '<')} {Limit}");
}

/// <summary>
/// Asks a server over HTTP every few seconds. It only reads. The alerts it raises are cleared when
/// their cause goes away, and when the object does.
/// </summary>
public abstract class PollingRuntime(ObjectRuntimeContext context, Func<HttpMessageHandler> handler) : LiveDataSourceRuntime(context)
{
    private readonly HttpClient _http = new(handler(), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(30) };
    private readonly HashSet<string> _raised = [];
    private readonly Dictionary<string, DateTimeOffset> _since = [];

    protected DateTimeOffset Now => Context.Services.Time.GetUtcNow();

    /// <summary>Asks once and publishes. False when there is nothing more to ask.</summary>
    protected abstract Task<bool> PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken);

    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            var settings = Context.World.TryGetSnapshot(Context.Id) ?? throw new InvalidOperationException("The object is gone.");
            if (!await PollAsync(settings, stream, cancellationToken).ConfigureAwait(false))
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            var seconds = Math.Max(1, settings.GetProperty("intervalSeconds").AsInt());
            await Task.Delay(TimeSpan.FromSeconds(seconds), Context.Services.Time, cancellationToken).ConfigureAwait(false);
        }
    }

    protected static string Text(ObjectSnapshot settings, string key) => settings.GetProperty(key).AsString().Trim();

    protected async Task<JsonDocument> GetAsync(ObjectSnapshot settings, string path, CancellationToken cancellationToken)
    {
        var address = Text(settings, "address").TrimEnd('/');
        if (!Uri.TryCreate(address + path, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Set address to the server's http or https URL.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var name = Text(settings, "authSecret");
        if (name.Length > 0)
        {
            var secret = Context.Services.Secrets.TryGet(name, out var found) ? found : throw new InvalidOperationException($"The secret store has no '{name}'.");
            request.Headers.Authorization = secret.Contains(':', StringComparison.Ordinal)
                ? new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)))
                : new AuthenticationHeaderValue("Bearer", secret);
        }
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"The server answered {(int)response.StatusCode}: {(body.Length > 300 ? body[..300] : body)}");
        return JsonDocument.Parse(body);
    }

    /// <summary>True once the threshold has been crossed for its minutes without a break.</summary>
    protected bool Holds(string key, Threshold threshold, double value)
    {
        if (!threshold.Crossed(value))
        {
            _since.Remove(key);
            return false;
        }
        if (!_since.TryGetValue(key, out var since))
            _since[key] = since = Now;
        return Now - since >= TimeSpan.FromMinutes(threshold.Minutes);
    }

    /// <summary>Makes this object's alerts exactly these.</summary>
    protected void Alert(IReadOnlyList<Finding> findings)
    {
        var prefix = $"obs:{Context.Id}:";
        lock (_raised)
        {
            foreach (var key in _raised.Where(k => !findings.Any(f => prefix + f.Key == k)).ToList())
            {
                Context.World.Alerts.Clear(key);
                _raised.Remove(key);
            }
            foreach (var finding in findings)
            {
                Context.World.Alerts.Raise(finding.PopUp ? AlertSeverity.Critical : AlertSeverity.Warning, finding.Title, finding.Detail, prefix + finding.Key, finding.PopUp);
                _raised.Add(prefix + finding.Key);
            }
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);
        if (!Context.World.IsClosed)
            Alert([]);
        _http.Dispose();
    }
}
