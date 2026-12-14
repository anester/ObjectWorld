using System.Text.Json;

namespace ObjectWorld.Extensions.Docker;

/// <summary>Reading the engine's answers, where anything may be missing or null.</summary>
internal static class DockerJson
{
    public static JsonElement? At(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
                return null;
        }
        return element;
    }

    public static string Text(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.String } found ? found.GetString()! : "";

    public static long Number(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Number } found && found.TryGetInt64(out var number) ? number : 0;

    public static bool Flag(JsonElement element, params string[] path) => At(element, path) is { ValueKind: JsonValueKind.True };

    public static IEnumerable<JsonElement> Items(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Array } found ? found.EnumerateArray() : [];

    public static IEnumerable<JsonProperty> Entries(JsonElement element, params string[] path) =>
        At(element, path) is { ValueKind: JsonValueKind.Object } found ? found.EnumerateObject() : [];
}
