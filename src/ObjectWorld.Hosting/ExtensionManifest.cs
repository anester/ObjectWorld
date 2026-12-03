using System.Text.Json;
using System.Text.RegularExpressions;

namespace ObjectWorld.Hosting;

/// <summary>
/// <c>objectworld-extension.json</c>: read and validated before any extension code is loaded, so the host
/// can describe, approve or reject an extension without running it.
/// </summary>
public sealed partial record ExtensionManifest(
    string Id,
    string Name,
    string Version,
    string? Publisher,
    Version Sdk,
    string Assembly,
    string? Description,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> Uses)
{
    public const string FileName = "objectworld-extension.json";
    private const int MaxManifestBytes = 64 * 1024;

    /// <summary>Reads and validates a manifest. The entry assembly must sit inside <paramref name="folder"/>.</summary>
    /// <exception cref="ExtensionManifestException">Missing, malformed or invalid.</exception>
    public static ExtensionManifest Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            throw new ExtensionManifestException($"No {FileName} in {folder}.");
        if (new FileInfo(path).Length > MaxManifestBytes)
            throw new ExtensionManifestException($"{FileName} is larger than {MaxManifestBytes / 1024} KB.");

        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new ExtensionManifestException($"{FileName} is not valid JSON: {ex.Message}");
        }
        if (root.ValueKind != JsonValueKind.Object)
            throw new ExtensionManifestException($"{FileName} must be a JSON object.");

        var id = Required(root, "id");
        if (!IdPattern().IsMatch(id))
            throw new ExtensionManifestException($"Extension id '{id}' must be lower case and namespaced, like 'vendor.name'.");

        var sdkText = Required(root, "sdk");
        if (!System.Version.TryParse(sdkText.Contains('.') ? sdkText : sdkText + ".0", out var sdk))
            throw new ExtensionManifestException($"'sdk' must be a version like \"1.0\", not '{sdkText}'.");

        var assembly = Required(root, "assembly");
        var assemblyPath = Path.GetFullPath(Path.Combine(folder, assembly));
        var folderPath = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!assemblyPath.StartsWith(folderPath, StringComparison.OrdinalIgnoreCase) || !assembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            throw new ExtensionManifestException($"'assembly' must be a .dll file inside the extension folder, not '{assembly}'.");

        return new ExtensionManifest(
            id,
            Optional(root, "name") ?? id,
            Required(root, "version"),
            Optional(root, "publisher"),
            sdk,
            assembly,
            Optional(root, "description"),
            StringList(root, "types"),
            StringList(root, "uses"));
    }

    public string AssemblyPath(string folder) => Path.GetFullPath(Path.Combine(folder, Assembly));

    private static string Required(JsonElement root, string name) =>
        Optional(root, name) is { Length: > 0 } value ? value : throw new ExtensionManifestException($"'{name}' is required.");

    private static string? Optional(JsonElement root, string name) =>
        !root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.String ? value.GetString()
        : throw new ExtensionManifestException($"'{name}' must be a string.");

    private static IReadOnlyList<string> StringList(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return [];
        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
            throw new ExtensionManifestException($"'{name}' must be an array of strings.");
        return [.. value.EnumerateArray().Select(v => v.GetString()!)];
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z0-9][a-z0-9-]*)+$")]
    private static partial Regex IdPattern();
}

public sealed class ExtensionManifestException(string message) : Exception(message);
