using System.Text.Json;
using System.Text.RegularExpressions;
using ObjectWorld.Extensibility;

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
    IReadOnlyList<string> Uses,
    ExtensionKind Kind = ExtensionKind.Extension,
    IReadOnlyList<string>? Imports = null,
    IReadOnlyDictionary<string, string>? ExplorerTabs = null)
{
    /// <summary>The file types it adds (Spec 41 §6): ID, name and file extensions, known without running the extension.</summary>
    public IReadOnlyList<ManifestFileType> FileTypes { get; init; } = [];

    /// <summary>The explorer tabs a manifest may name (Spec 40.12).</summary>
    public static readonly IReadOnlyList<string> TabNames = ["data", "documents", "logic", "apps"];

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

        var kind = Optional(root, "kind")?.ToLowerInvariant() switch
        {
            null or "extension" => ExtensionKind.Extension,
            "library" => ExtensionKind.Library,
            var other => throw new ExtensionManifestException($"'kind' must be \"extension\" or \"library\", not '{other}'."),
        };
        var types = StringList(root, "types");
        var imports = StringList(root, "imports");
        if (kind == ExtensionKind.Library)
        {
            if (sdk < ExtensionSdk.LibrarySince)
                throw new ExtensionManifestException($"A code library needs \"sdk\": \"{ExtensionSdk.LibrarySince.ToString(2)}\" or later, not \"{sdkText}\".");
            if (types.Count > 0)
                throw new ExtensionManifestException("A code library has no object types; remove 'types'.");
        }
        else if (imports.Count > 0)
            throw new ExtensionManifestException("'imports' is only for code libraries (\"kind\": \"library\"); an extension adds imports in Register.");

        var tabs = ExplorerTabMap(root, types);

        return new ExtensionManifest(
            id,
            Optional(root, "name") ?? id,
            Required(root, "version"),
            Optional(root, "publisher"),
            sdk,
            assembly,
            Optional(root, "description"),
            types,
            StringList(root, "uses"),
            kind,
            imports,
            tabs) { FileTypes = FileTypeList(root) };
    }

    public string AssemblyPath(string folder) => Path.GetFullPath(Path.Combine(folder, Assembly));

    private static string Required(JsonElement root, string name) =>
        Optional(root, name) is { Length: > 0 } value ? value : throw new ExtensionManifestException($"'{name}' is required.");

    private static string? Optional(JsonElement root, string name) =>
        !root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
        : value.ValueKind == JsonValueKind.String ? value.GetString()
        : throw new ExtensionManifestException($"'{name}' must be a string.");

    /// <summary>"explorerTabs": { "vendor.type": "data" }: the tab for the extension's own types, used when the type doesn't set one itself.</summary>
    private static IReadOnlyDictionary<string, string> ExplorerTabMap(JsonElement root, IReadOnlyList<string> types)
    {
        if (!root.TryGetProperty("explorerTabs", out var value) || value.ValueKind == JsonValueKind.Null)
            return new Dictionary<string, string>();
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String))
            throw new ExtensionManifestException("'explorerTabs' must be an object of type key to tab name.");
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!types.Contains(property.Name))
                throw new ExtensionManifestException($"'explorerTabs' names '{property.Name}', which is not one of this extension's 'types'.");
            var tab = property.Value.GetString()!;
            if (!TabNames.Contains(tab))
                throw new ExtensionManifestException($"'explorerTabs' gives '{property.Name}' the tab '{tab}'; use {string.Join(", ", TabNames)}.");
            map[property.Name] = tab;
        }
        return map;
    }

    private static IReadOnlyList<ManifestFileType> FileTypeList(JsonElement root)
    {
        if (!root.TryGetProperty("fileTypes", out var value) || value.ValueKind == JsonValueKind.Null)
            return [];
        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Object))
            throw new ExtensionManifestException("'fileTypes' must be an array of objects with 'id', 'name' and 'extensions'.");
        return [.. value.EnumerateArray().Select(t => new ManifestFileType(Required(t, "id"), Required(t, "name"), StringList(t, "extensions")))];
    }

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

/// <summary>A file type as an extension's manifest lists it.</summary>
public sealed record ManifestFileType(string Id, string Name, IReadOnlyList<string> Extensions);

/// <summary>What an extension folder holds (Spec 13 §9).</summary>
public enum ExtensionKind
{
    /// <summary>An assembly with an entry class that registers types, panels and so on.</summary>
    Extension,

    /// <summary>A class library whose public types scripts and shared code can use. No entry class.</summary>
    Library,
}

public sealed class ExtensionManifestException(string message) : Exception(message);
