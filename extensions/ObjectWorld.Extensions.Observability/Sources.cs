using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Observability;

internal static class Json
{
    public static IEnumerable<JsonElement> Items(JsonElement element, params string[] path) =>
        Find(element, path) is { ValueKind: JsonValueKind.Array } found ? found.EnumerateArray() : [];

    public static IEnumerable<KeyValuePair<string, string>> Labels(JsonElement element, string name) =>
        Find(element, [name]) is { ValueKind: JsonValueKind.Object } found
            ? found.EnumerateObject().Select(p => new KeyValuePair<string, string>(p.Name, p.Value.ToString()))
            : [];

    public static string Text(JsonElement element, params string[] path) => Find(element, path)?.ToString() ?? "";

    public static double Number(JsonElement element, params string[] path) =>
        double.TryParse(Text(element, path), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : 0;

    public static string Describe(IEnumerable<KeyValuePair<string, string>> labels) => string.Join(", ", labels.Select(l => $"{l.Key}={l.Value}"));

    private static JsonElement? Find(JsonElement element, string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return null;
        }
        return element;
    }
}

/// <summary>
/// A PromQL query. Instant: a column per label, and the value. Range: time, series and value rows for
/// the time-series chart. A threshold applies to each series' latest value.
/// </summary>
public sealed class PrometheusRuntime(ObjectRuntimeContext context, Func<HttpMessageHandler> handler) : PollingRuntime(context, handler)
{
    protected override async Task<bool> PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var query = Text(settings, "query");
        if (query.Length == 0)
        {
            Alert([]);
            return false;
        }
        var range = Text(settings, "mode").Equals("range", StringComparison.OrdinalIgnoreCase);
        var path = "/api/v1/query?query=" + Uri.EscapeDataString(query);
        if (range)
        {
            var seconds = Math.Max(1, settings.GetProperty("minutes").AsInt()) * 60L;
            var end = Now.ToUnixTimeSeconds();
            path = FormattableString.Invariant($"/api/v1/query_range?query={Uri.EscapeDataString(query)}&start={end - seconds}&end={end}&step={Math.Max(1, seconds / 200)}");
        }
        using var json = await GetAsync(settings, path, cancellationToken).ConfigureAwait(false);
        var series = Json.Items(json.RootElement, "data", "result")
            .Select(r => (
                Labels: Json.Labels(r, "metric").ToDictionary(),
                Points: (range ? Json.Items(r, "values") : [r.GetProperty("value")]).Select(Point).OfType<(DateTimeOffset At, double Value)>().ToList()))
            .ToList();

        DataResultBuilder table;
        if (range)
        {
            table = new DataResultBuilder([new("time", ValueKind.DateTime), new("series", ValueKind.String), new("value", ValueKind.Double)]);
            foreach (var (labels, points) in series)
            {
                var name = labels.Count > 0 ? Json.Describe(labels.Where(l => l.Key != "__name__")) : query;
                foreach (var (at, value) in points)
                    table.AddRow([WorldValue.Of(at), WorldValue.Of(name), WorldValue.Of(value)]);
            }
        }
        else
        {
            string[] names = [.. series.SelectMany(s => s.Labels.Keys).Distinct().Where(n => n != "value").Order(StringComparer.Ordinal)];
            table = new DataResultBuilder([.. names.Select(n => new DataColumn(n, ValueKind.String)), new("value", ValueKind.Double)]);
            foreach (var (labels, points) in series)
            {
                foreach (var (_, value) in points)
                    table.AddRow([.. names.Select(n => WorldValue.Of(labels.GetValueOrDefault(n, ""))), WorldValue.Of(value)]);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        var mode = Text(settings, "thresholdAlert").ToLowerInvariant();
        var threshold = Threshold.Parse(Text(settings, "threshold"), settings.GetProperty("forMinutes").AsInt());
        var findings = new List<Finding>();
        if (threshold is not null && mode != "off")
        {
            foreach (var (labels, points) in series.Where(s => s.Points.Count > 0))
            {
                var key = Json.Describe(labels);
                if (Holds(key, threshold, points[^1].Value))
                    findings.Add(new(key, $"{settings.Name}: {points[^1].Value.ToString(CultureInfo.InvariantCulture)} is {threshold}", key, mode == "popup"));
            }
        }
        Alert(findings);
        stream.Publish(table.Build(Now));
        return true;
    }

    private static (DateTimeOffset, double)? Point(JsonElement pair) =>
        pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() == 2 &&
        double.TryParse(pair[1].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? (DateTimeOffset.FromUnixTimeMilliseconds((long)(pair[0].GetDouble() * 1000)), value)
            : null;
}

/// <summary>Prometheus's own alerts, in the alerts list while they fire.</summary>
public sealed class PrometheusAlertsRuntime(ObjectRuntimeContext context, Func<HttpMessageHandler> handler) : PollingRuntime(context, handler)
{
    protected override async Task<bool> PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        using var json = await GetAsync(settings, "/api/v1/alerts", cancellationToken).ConfigureAwait(false);
        var table = new DataResultBuilder(
            [new("alert", ValueKind.String), new("severity", ValueKind.String), new("state", ValueKind.String), new("summary", ValueKind.String), new("labels", ValueKind.String)]);
        var findings = new List<Finding>();
        foreach (var alert in Json.Items(json.RootElement, "data", "alerts"))
        {
            var name = Json.Text(alert, "labels", "alertname");
            var severity = Json.Text(alert, "labels", "severity");
            var state = Json.Text(alert, "state");
            var summary = Json.Text(alert, "annotations", "summary") is { Length: > 0 } s ? s : Json.Text(alert, "annotations", "description");
            var described = Json.Describe(Json.Labels(alert, "labels"));
            table.AddRow([WorldValue.Of(name), WorldValue.Of(severity), WorldValue.Of(state), WorldValue.Of(summary), WorldValue.Of(described)]);
            var mode = Text(settings, severity.Equals("critical", StringComparison.OrdinalIgnoreCase) ? "critical" : "others").ToLowerInvariant();
            if (state == "firing" && mode != "off")
                findings.Add(new(described, name, summary.Length > 0 ? summary : described, mode == "popup"));
        }
        cancellationToken.ThrowIfCancellationRequested();
        Alert([.. findings.DistinctBy(f => f.Key)]);
        stream.Publish(table.Build(Now));
        return true;
    }
}

/// <summary>A LogQL query over the last minutes, optionally followed, as a log and as rows.</summary>
public sealed class LokiRuntime(ObjectRuntimeContext context, Func<HttpMessageHandler> handler) : PollingRuntime(context, handler), ILogSource
{
    private const int Limit = 1_000;
    private readonly List<WorldValue[]> _rows = [];
    private string _asked = "";
    private long _next;

    public LogBuffer Log { get; } = new();

    protected override async Task<bool> PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var query = Text(settings, "query");
        if (query.Length == 0)
            return false;
        var follow = settings.GetProperty("follow").AsBool();
        var minutes = Math.Max(1, settings.GetProperty("minutes").AsInt());
        var asked = $"{Text(settings, "address")}\n{query}\n{minutes}";
        if (asked != _asked)
        {
            (_asked, _next) = (asked, 0);
            _rows.Clear();
            if (Log.Count > 0)
                Log.Append("> new query");
        }
        var end = Now.ToUnixTimeMilliseconds() * 1_000_000;
        var start = _next > 0 ? _next : end - (minutes * 60_000_000_000L);
        // The newest lines first, so that the limit drops the oldest.
        var path = FormattableString.Invariant($"/loki/api/v1/query_range?query={Uri.EscapeDataString(query)}&start={start}&end={end}&limit={Limit}&direction=backward");
        using var json = await GetAsync(settings, path, cancellationToken).ConfigureAwait(false);
        var lines = Json.Items(json.RootElement, "data", "result")
            .SelectMany(r => Json.Items(r, "values").Select(v => (At: long.Parse(v[0].ToString(), CultureInfo.InvariantCulture), Line: v[1].ToString(), Labels: Json.Describe(Json.Labels(r, "stream")))))
            .OrderBy(l => l.At)
            .ToList();
        cancellationToken.ThrowIfCancellationRequested();
        if (lines.Count > 0)
        {
            _next = lines[^1].At + 1;
            Log.AppendRange(lines.Select(l => l.Line));
            _rows.AddRange(lines.Select(l => new[] { WorldValue.Of(DateTimeOffset.FromUnixTimeMilliseconds(l.At / 1_000_000)), WorldValue.Of(l.Line), WorldValue.Of(l.Labels) }));
            _rows.RemoveRange(0, Math.Max(0, _rows.Count - Limit));
        }
        var table = new DataResultBuilder([new("time", ValueKind.DateTime), new("line", ValueKind.String), new("labels", ValueKind.String)]);
        foreach (var row in _rows)
            table.AddRow(row);
        stream.Publish(table.Build(Now));
        return follow;
    }
}

/// <summary>A table of queues from RabbitMQ's management API, with warning thresholds on their depth.</summary>
public sealed partial class RabbitMqRuntime(ObjectRuntimeContext context, Func<HttpMessageHandler> handler) : PollingRuntime(context, handler)
{
    /// <summary>Lines such as <c>orders &gt; 1000 for 5</c> (minutes); <c>*</c> is every queue without a line of its own.</summary>
    public static Dictionary<string, Threshold> Thresholds(string text)
    {
        var found = new Dictionary<string, Threshold>(StringComparer.Ordinal);
        foreach (var line in text.Split(['\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = Line().Match(line);
            if (!match.Success)
                throw new FormatException($"A threshold line looks like 'orders > 1000 for 5', not '{line}'.");
            var minutes = match.Groups[3].Success ? double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            found[match.Groups[1].Value] = Threshold.Parse(match.Groups[2].Value, minutes)!;
        }
        return found;
    }

    protected override async Task<bool> PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        using var json = await GetAsync(settings, "/api/queues", cancellationToken).ConfigureAwait(false);
        var thresholds = Thresholds(Text(settings, "thresholds"));
        var mode = Text(settings, "thresholdAlert").ToLowerInvariant();
        var table = new DataResultBuilder(
        [
            new("queue", ValueKind.String), new("vhost", ValueKind.String), new("depth", ValueKind.Double), new("ready", ValueKind.Double),
            new("unacked", ValueKind.Double), new("consumers", ValueKind.Double), new("publishRate", ValueKind.Double), new("deliverRate", ValueKind.Double),
        ]);
        var findings = new List<Finding>();
        foreach (var q in json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray().ToList() : [])
        {
            var name = Json.Text(q, "name");
            var vhost = Json.Text(q, "vhost");
            var depth = Json.Number(q, "messages");
            table.AddRow(
            [
                WorldValue.Of(name), WorldValue.Of(vhost), WorldValue.Of(depth), WorldValue.Of(Json.Number(q, "messages_ready")),
                WorldValue.Of(Json.Number(q, "messages_unacknowledged")), WorldValue.Of(Json.Number(q, "consumers")),
                WorldValue.Of(Json.Number(q, "message_stats", "publish_details", "rate")), WorldValue.Of(Json.Number(q, "message_stats", "deliver_get_details", "rate")),
            ]);
            var key = $"{vhost}/{name}";
            if (mode != "off" && (thresholds.GetValueOrDefault(name) ?? thresholds.GetValueOrDefault("*")) is { } threshold && Holds(key, threshold, depth))
                findings.Add(new(key, $"Queue {name}: {depth.ToString(CultureInfo.InvariantCulture)} messages", $"{(vhost == "/" ? name : key)} is {threshold}", mode == "popup"));
        }
        cancellationToken.ThrowIfCancellationRequested();
        Alert(findings);
        stream.Publish(table.Build(Now));
        return true;
    }

    [GeneratedRegex(@"^(\S+)\s*([<>]\s*[\d.]+)(?:\s+for\s+([\d.]+))?$")]
    private static partial Regex Line();
}
