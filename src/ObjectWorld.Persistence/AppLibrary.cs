using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Persistence;

/// <summary>One app in the app library.</summary>
/// <param name="Origin">"saved" when this machine saved it from a world; "imported" when it came from a file.</param>
public sealed record AppLibraryEntry(Guid AppId, string Title, int Version, DateTimeOffset SavedAt, string Origin, string Path)
{
    public const string Saved = "saved";
    public const string Imported = "imported";

    public bool IsOwn => Origin == Saved;
}

/// <summary>
/// The app library (Spec 16 §2): the <c>Apps</c> folder of the world library. Each app is one file,
/// <c>&lt;app id&gt;.oapp.json</c>, holding its latest version; <c>apps.json</c> records where each came from.
/// A missing or unreadable record counts as imported, the safe side. File operations are synchronous and small.
/// </summary>
public sealed class AppLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppLibrary(string libraryRoot)
    {
        if (string.IsNullOrWhiteSpace(libraryRoot))
            throw new ArgumentException("The library folder is empty.", nameof(libraryRoot));
        Folder = Path.Combine(Path.GetFullPath(libraryRoot), "Apps");
    }

    /// <summary>The <c>Apps</c> folder; created when the first app is saved.</summary>
    public string Folder { get; }

    private string OriginsPath => Path.Combine(Folder, "apps.json");

    private string FileFor(Guid id) => Path.Combine(Folder, id.ToString("N") + AppFiles.FileExtension);

    /// <summary>The apps in the library, by title.</summary>
    public IReadOnlyList<AppLibraryEntry> List()
    {
        if (!Directory.Exists(Folder))
            return [];
        var origins = ReadOrigins();
        var entries = new List<AppLibraryEntry>();
        foreach (var path in Directory.EnumerateFiles(Folder, "*" + AppFiles.FileExtension))
            if (ReadHeader(path, origins) is { } entry)
                entries.Add(entry);
        return [.. entries.OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.AppId)];
    }

    public AppLibraryEntry? Find(Guid appId) =>
        File.Exists(FileFor(appId)) ? ReadHeader(FileFor(appId), ReadOrigins()) : null;

    /// <summary>The next version number to save an app as: one past the library's latest, or <paramref name="known"/> + 1 if that is higher.</summary>
    public int NextVersion(Guid appId, int known = 0) => Math.Max(Find(appId)?.Version ?? 0, known) + 1;

    /// <summary>Saves a version of an app that this machine made; its file replaces the older version.</summary>
    public AppLibraryEntry Save(Guid appId, byte[] file)
    {
        var parsed = AppFiles.Read(file);
        if (parsed.AppId != appId)
            throw new ArgumentException("The file is for another app.", nameof(file));
        return Store(appId, file, AppLibraryEntry.Saved);
    }

    /// <summary>
    /// Adds an app file from elsewhere. It replaces the library's copy only when it is a newer version.
    /// </summary>
    /// <exception cref="WorldLoadException">The file is not a valid app file, or the library has this version or a newer one.</exception>
    public AppLibraryEntry Import(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var file = AppFiles.Read(bytes);
        if (Find(file.AppId) is { } have && have.Version >= file.Version)
            throw new WorldLoadException($"The library already has version {have.Version} of '{have.Title}'; this file is version {file.Version}.");
        return Store(file.AppId, bytes, AppLibraryEntry.Imported);
    }

    /// <summary>Copies an app's file out, e.g. to send it to someone.</summary>
    public void Export(Guid appId, string path)
    {
        var from = FileFor(appId);
        if (!File.Exists(from))
            throw new FileNotFoundException("That app is no longer in the library.");
        File.Copy(from, path, overwrite: true);
    }

    public byte[] ReadBytes(Guid appId) => File.ReadAllBytes(FileFor(appId));

    public void Delete(Guid appId)
    {
        File.Delete(FileFor(appId));
        var origins = ReadOrigins();
        if (origins.Remove(appId.ToString()))
            WriteOrigins(origins);
    }

    private AppLibraryEntry Store(Guid appId, byte[] bytes, string origin)
    {
        Directory.CreateDirectory(Folder);
        var path = FileFor(appId);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
        var origins = ReadOrigins();
        origins[appId.ToString()] = origin;
        WriteOrigins(origins);
        return ReadHeader(path, origins)!;
    }

    private Dictionary<string, string> ReadOrigins()
    {
        try
        {
            return File.Exists(OriginsPath)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(OriginsPath)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return [];
        }
    }

    private void WriteOrigins(Dictionary<string, string> origins) =>
        File.WriteAllText(OriginsPath, JsonSerializer.Serialize(origins, JsonOptions));

    private static AppLibraryEntry? ReadHeader(string path, Dictionary<string, string> origins)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllBytes(path), documentOptions: new JsonDocumentOptions { MaxDepth = WorldFormat.MaxJsonDepth + 4 }) is not JsonObject root
                || root["format"]?.GetValue<string>() != AppFiles.FormatName
                || !Guid.TryParse(root["appId"]?.GetValue<string>(), out var id)
                || root["version"]?.GetValue<int>() is not { } version)
                return null;
            var origin = origins.GetValueOrDefault(id.ToString()) == AppLibraryEntry.Saved ? AppLibraryEntry.Saved : AppLibraryEntry.Imported;
            return new AppLibraryEntry(id, root["title"]?.GetValue<string>() ?? "App", version,
                DateTimeOffset.TryParse(root["savedAt"]?.GetValue<string>(), out var at) ? at : DateTimeOffset.MinValue, origin, path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
