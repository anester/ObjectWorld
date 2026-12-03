using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Http;

/// <summary>JSON ↔ world values, response tables, templates and URL rules. Pure: no IO.</summary>
public static partial class HttpJson
{
    public static readonly IReadOnlySet<string> ReadMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD" };

    /// <returns>An explanation when the method must not be sent, otherwise null.</returns>
    public static string? Refusal(string method, bool readOnly) =>
        string.IsNullOrWhiteSpace(method) ? "The request has no method."
        : !MethodPattern().IsMatch(method) ? $"'{method}' is not a valid HTTP method."
        : readOnly && !ReadMethods.Contains(method) ? $"{method.ToUpperInvariant()} can change data, and this endpoint is read-only. Turn off readOnly on the endpoint to allow it."
        : null;

    /// <summary>
    /// Resolves a request path against the endpoint's base URL. The result must stay on the base URL's
    /// scheme, host and port, so a world cannot redirect the endpoint's credentials elsewhere.
    /// </summary>
    public static Uri Resolve(string baseUrl, string path, IReadOnlyDictionary<string, WorldValue> query, IReadOnlyDictionary<string, WorldValue> parameters)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var root) || root.Scheme is not ("http" or "https"))
            throw new InvalidOperationException($"The endpoint's baseUrl must be an absolute http or https URL, not '{baseUrl}'.");
        if (!root.AbsolutePath.EndsWith('/'))
            root = new Uri(root + "/");

        var relative = Fill(path, parameters, Uri.EscapeDataString).TrimStart('/');
        if (Uri.TryCreate(relative, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" or "file" or "ftp")
            throw new InvalidOperationException("A request path must be relative to its endpoint's baseUrl; full URLs are not allowed.");
        var target = new Uri(root, relative);
        if (!string.Equals(target.Scheme, root.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(target.Host, root.Host, StringComparison.OrdinalIgnoreCase) || target.Port != root.Port)
            throw new InvalidOperationException("A request path must stay on its endpoint's host.");

        if (query.Count == 0)
            return target;
        var builder = new UriBuilder(target);
        var pairs = query.Select(q => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(Fill(Text(q.Value), parameters, s => s))}");
        builder.Query = string.IsNullOrEmpty(builder.Query) ? string.Join('&', pairs) : builder.Query.TrimStart('?') + "&" + string.Join('&', pairs);
        return builder.Uri;
    }

    /// <summary>Replaces <c>{{name}}</c> with parameter values, encoded for where they go (URL or JSON).</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, WorldValue> parameters, Func<string, string> encode) =>
        Placeholder().Replace(template, match =>
            parameters.TryGetValue(match.Groups[1].Value, out var value)
                ? encode(Text(value))
                : throw new InvalidOperationException($"The template uses {{{{{match.Groups[1].Value}}}}} but no parameter with that name is set."));

    /// <summary>Encodes a value for inside a JSON string literal (without the quotes).</summary>
    public static string JsonEscape(string text) => JsonSerializer.Serialize(text)[1..^1];

    private static string Text(WorldValue value) => value is StringValue s ? s.Value : value.IsNull ? "" : value.ToString() ?? "";

    // ---- Responses ----

    /// <summary>JSON as a world value: objects → maps, arrays → lists, integers → Int, other numbers → Double.</summary>
    public static WorldValue ToWorldValue(JsonElement element, int depth = 0)
    {
        if (depth >= ValueLimits.MaxDepth)
            return WorldValue.Of(element.GetRawText());
        return element.ValueKind switch
        {
            JsonValueKind.Object => WorldValue.Map(element.EnumerateObject().Take(ValueLimits.MaxCollectionCount)
                .GroupBy(p => p.Name).Select(g => new KeyValuePair<string, WorldValue>(g.Key.Length == 0 ? "_" : g.Key, ToWorldValue(g.Last().Value, depth + 1)))),
            JsonValueKind.Array => WorldValue.List(element.EnumerateArray().Take(ValueLimits.MaxCollectionCount).Select(e => ToWorldValue(e, depth + 1))),
            JsonValueKind.String => WorldValue.Of(element.GetString()),
            JsonValueKind.Number => element.TryGetInt64(out var i) ? WorldValue.Of(i) : WorldValue.Of(element.GetDouble()),
            JsonValueKind.True => WorldValue.Of(true),
            JsonValueKind.False => WorldValue.Of(false),
            _ => WorldValue.Null,
        };
    }

    /// <summary>The element at a dotted path (e.g. <c>data.items</c>); the whole document when empty.</summary>
    public static JsonElement Select(JsonElement root, string itemsPath)
    {
        var current = root;
        foreach (var segment in itemsPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(segment, out var next))
                current = next;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(segment, out var index) && index >= 0 && index < current.GetArrayLength())
                current = current[index];
            else
                throw new InvalidOperationException($"The response has no '{segment}' in itemsPath '{itemsPath}'.");
        }
        return current;
    }

    /// <summary>
    /// A table view of JSON: an array of objects → one column per field; an array of scalars → one
    /// value column; an object → one row of its fields. Nested objects and arrays become JSON text,
    /// so cells stay readable. Unlike <see cref="ToWorldValue"/> this is bounded only by maxRows.
    /// </summary>
    public static DataResult ToTable(JsonElement element, DateTimeOffset at, int maxRows)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var items = element.EnumerateArray();
            if (element.GetArrayLength() > 0 && element.EnumerateArray().All(e => e.ValueKind == JsonValueKind.Object))
            {
                var truncated = element.GetArrayLength() > maxRows;
                return DataResult.FromRows(items.Take(maxRows).Select(Row), at, maxRows) is var result && truncated
                    ? Truncate(result, at)
                    : result;
            }
            var builder = new DataResultBuilder([new("value", ValueKind.Null)], maxRows);
            foreach (var item in items)
            {
                if (!builder.AddRow(Cell(item)))
                    break;
            }
            return builder.Build(at);
        }
        if (element.ValueKind == JsonValueKind.Object)
            return DataResult.FromRows([Row(element)], at, maxRows);
        var single = new DataResultBuilder([new("value", ValueKind.Null)], maxRows);
        single.AddRow(Cell(element));
        return single.Build(at);
    }

    private static DataResult Truncate(DataResult result, DateTimeOffset at)
    {
        var builder = new DataResultBuilder(result.Columns, result.RowCount);
        for (var r = 0; r < result.RowCount; r++)
            builder.AddRow([.. result.GetRow(r)]);
        return builder.Build(at, truncated: true);
    }

    private static IReadOnlyDictionary<string, WorldValue> Row(JsonElement obj)
    {
        var row = new Dictionary<string, WorldValue>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
            row[property.Name.Length == 0 ? "_" : property.Name] = Cell(property.Value);
        return row;
    }

    private static WorldValue Cell(JsonElement element) => element.ValueKind is JsonValueKind.Object or JsonValueKind.Array
        ? WorldValue.Of(element.GetRawText())
        : ToWorldValue(element);

    /// <summary>Response text for errors: the start of the body, single-line.</summary>
    public static string Excerpt(string body, int max = 300)
    {
        var flat = Whitespace().Replace(body, " ").Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }

    public static bool IsJson(string? mediaType) =>
        mediaType is not null && (mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
            mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase));

    public static Encoding Utf8 { get; } = new UTF8Encoding(false);

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.-]+)\s*\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex("^[A-Za-z]+$")]
    private static partial Regex MethodPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
