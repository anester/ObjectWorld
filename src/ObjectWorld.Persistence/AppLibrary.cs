using System.Text.Json;
using System.Text.Json.Nodes;
using ObjectWorld.Core.Files;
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

    /// <summary>This computer's limits (Spec 41 §5), for what may be imported.</summary>
    public WorldFileLimits FileLimits { get; set; } = WorldFileLimits.Default;

    private string FileFor(Guid id, bool zip) => Path.Combine(Folder, id.ToString("N") + (zip ? AppFiles.ZipExtension : AppFiles.FileExtension));

    /// <summary>The app's file: the plain one, or the zip when the app has files of its own. If a crash left both, the later one.</summary>
    private string FileFor(Guid id)
    {
        var (plain, zip) = (FileFor(id, zip: false), FileFor(id, zip: true));
        return File.Exists(zip) && (!File.Exists(plain) || File.GetLastWriteTimeUtc(zip) >= File.GetLastWriteTimeUtc(plain)) ? zip : plain;
    }

    /// <summary>The apps in the library, by title.</summary>
    public IReadOnlyList<AppLibraryEntry> List()
    {
        if (!Directory.Exists(Folder))
            return [];
        var origins = ReadOrigins();
        var entries = new List<AppLibraryEntry>();
        foreach (var path in Directory.EnumerateFiles(Folder, "*" + AppFiles.FileExtension).Concat(Directory.EnumerateFiles(Folder, "*" + AppFiles.ZipExtension)))
            if (ReadHeader(path, origins) is { } entry)
                entries.Add(entry);
        // Both kinds of file for one app can only be left by a crash between writing one and deleting the other.
        return [.. entries.GroupBy(e => e.AppId).Select(g => g.First(e => g.Count() == 1 || e.Path == FileFor(e.AppId))).OrderBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(e => e.AppId)];
    }

    public AppLibraryEntry? Find(Guid appId) =>
        File.Exists(FileFor(appId)) ? ReadHeader(FileFor(appId), ReadOrigins()) : null;

    /// <summary>The next version number to save an app as: one past the library's latest, or <paramref name="known"/> + 1 if that is higher.</summary>
    public int NextVersion(Guid appId, int known = 0) => Math.Max(Find(appId)?.Version ?? 0, known) + 1;

    /// <summary>Saves a version of an app that this machine made; its file replaces the older version.</summary>
    /// <param name="contents">Where the contents of the app's own files are; needed only when it has any.</param>
    public AppLibraryEntry Save(Guid appId, byte[] file, IContentStore? contents = null)
    {
        var parsed = AppFiles.Read(file);
        if (parsed.AppId != appId)
            throw new ArgumentException("The file is for another app.", nameof(file));
        var files = parsed.App.App!.World.Files;
        if (!files.Contents.Any())
            return Store(appId, zip: false, temp => File.WriteAllBytes(temp, file), AppLibraryEntry.Saved);
        if (contents is null)
            throw new ArgumentException("The app has files, so their contents are needed.", nameof(contents));
        return Store(appId, zip: true, temp => ZipPackage.Write(temp, AppFiles.PackageDocument, file, [files], contents), AppLibraryEntry.Saved);
    }

    /// <summary>
    /// Adds an app file from elsewhere. It replaces the library's copy only when it is a newer version.
    /// </summary>
    /// <exception cref="WorldLoadException">The file is not a valid app file, or the library has this version or a newer one.</exception>
    public AppLibraryEntry Import(string path)
    {
        // Everything is checked, contents too, before the library changes.
        var file = Read(path, null, new NoStore());
        if (Find(file.AppId) is { } have && have.Version >= file.Version)
            throw new WorldLoadException($"The library already has version {have.Version} of '{have.Title}'; this file is version {file.Version}.");
        return Store(file.AppId, ZipPackage.IsZip(path), temp => File.Copy(path, temp, overwrite: true), AppLibraryEntry.Imported);
    }

    /// <summary>Reads an app from the library and stores the contents of its own files, checked, in <paramref name="contents"/>.</summary>
    /// <exception cref="WorldLoadException">The file is damaged. Contents stored so far are left for clean-up.</exception>
    public AppFile Open(Guid appId, Func<TypeRegistry>? registryFactory, IContentStore contents)
    {
        var file = Read(FileFor(appId), registryFactory, contents);
        if (!LinkedFiles.NeedsFiles(file.App.App!.World, file.Registry))
            return file;
        var kept = new List<string>();
        var app = FileConversion.Convert(file.App, new LinkedFiles(file.Registry, contents, FileLimits, DateTimeOffset.UtcNow), file.Registry, kept);
        return file with { App = app, Warnings = [.. file.Warnings, .. kept] };
    }

    private AppFile Read(string path, Func<TypeRegistry>? registryFactory, IContentStore contents)
    {
        using var package = ZipPackage.IsZip(path) ? ZipPackage.Open(path, AppFiles.PackageDocument, FileLimits) : null;
        var file = AppFiles.Read(package?.Document ?? File.ReadAllBytes(path), registryFactory);
        var files = file.App.App!.World.Files;
        var inline = file.InlineContents.Select(b => ContentRef.Of(b)).ToHashSet();
        var named = files.Contents.Where(c => !inline.Contains(c)).ToList();
        foreach (var bytes in file.InlineContents)
            contents.Add(bytes);
        if (package is not null)
            package.Extract(named, contents);
        else if (named.Count > 0)
            throw new WorldLoadException("This app has files, but the file holds only their names. Export the app again to get them all.");
        return file;
    }

    /// <summary>Reads contents to check them, and keeps nothing.</summary>
    private sealed class NoStore : IContentStore
    {
        public ContentRef Add(Stream source, long maxBytes = long.MaxValue, CancellationToken cancellationToken = default)
        {
            using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long size = 0;
            int read;
            while ((read = source.Read(buffer)) > 0)
            {
                if ((size += read) > maxBytes)
                    throw new WorldLoadException("The contents of one of its files are larger than they say, so nothing was imported.");
                hash.AppendData(buffer, 0, read);
            }
            return new ContentRef(Convert.ToHexStringLower(hash.GetHashAndReset()), size);
        }

        public Stream Open(ContentRef content) => throw new NotSupportedException();
        public bool Exists(string hash) => false;
        public bool Delete(string hash) => false;
        public IReadOnlyList<StoredContent> List() => [];
    }

    /// <summary>Copies an app's file out, e.g. to send it to someone.</summary>
    public void Export(Guid appId, string path)
    {
        var from = FileFor(appId);
        if (!File.Exists(from))
            throw new FileNotFoundException("That app is no longer in the library.");
        File.Copy(from, path, overwrite: true);
    }

    public void Delete(Guid appId)
    {
        File.Delete(FileFor(appId, zip: false));
        File.Delete(FileFor(appId, zip: true));
        var origins = ReadOrigins();
        if (origins.Remove(appId.ToString()))
            WriteOrigins(origins);
    }

    private AppLibraryEntry Store(Guid appId, bool zip, Action<string> write, string origin)
    {
        Directory.CreateDirectory(Folder);
        var path = FileFor(appId, zip);
        var temp = path + ".tmp";
        write(temp);
        File.Move(temp, path, overwrite: true);
        File.Delete(FileFor(appId, !zip));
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
            using var package = path.EndsWith(AppFiles.ZipExtension, StringComparison.OrdinalIgnoreCase)
                ? ZipPackage.Open(path, AppFiles.PackageDocument, WorldFileLimits.Unlimited) : null;
            if (JsonNode.Parse(package?.Document ?? File.ReadAllBytes(path), documentOptions: new JsonDocumentOptions { MaxDepth = WorldFormat.MaxJsonDepth + 4 }) is not JsonObject root
                || root["format"]?.GetValue<string>() != AppFiles.FormatName
                || !Guid.TryParse(root["appId"]?.GetValue<string>(), out var id)
                || root["version"]?.GetValue<int>() is not { } version)
                return null;
            var origin = origins.GetValueOrDefault(id.ToString()) == AppLibraryEntry.Saved ? AppLibraryEntry.Saved : AppLibraryEntry.Imported;
            return new AppLibraryEntry(id, root["title"]?.GetValue<string>() ?? "App", version,
                DateTimeOffset.TryParse(root["savedAt"]?.GetValue<string>(), out var at) ? at : DateTimeOffset.MinValue, origin, path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException or WorldLoadException)
        {
            return null;
        }
    }
}
