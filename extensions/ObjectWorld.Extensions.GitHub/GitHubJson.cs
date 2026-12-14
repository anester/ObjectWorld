using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>Reading GitHub's answers, where anything may be missing or null.</summary>
internal static partial class GitHubJson
{
    public static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.String ? found.GetString()! : "";

    public static long Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Number && found.TryGetInt64(out var number) ? number : 0;

    public static DateTimeOffset? Time(JsonElement e, string name) =>
        DateTimeOffset.TryParse(Text(e, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    public static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Array ? found.EnumerateArray() : [];

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+/[A-Za-z0-9_.\-]+$")]
    private static partial Regex Repository();

    /// <summary><c>owner/name</c>, checked so it can't be anything else in an API path.</summary>
    public static string RepositoryName(string text)
    {
        text = text.Trim();
        return Repository().IsMatch(text) && !text.Split('/').Any(part => part is "." or "..")
            ? text
            : throw new InvalidOperationException($"A repository is written owner/name, not '{text}'.");
    }

    public static long Id(string text, string what) =>
        long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : throw new InvalidOperationException($"'{text}' isn't the number of a {what}.");
}
