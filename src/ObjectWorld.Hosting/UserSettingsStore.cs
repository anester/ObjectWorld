using System.Text.Json;

namespace ObjectWorld.Hosting;

/// <summary>
/// Per-user shell settings, stored as JSON in local app data and never in world files. Today that is
/// the ordered list of favorite command IDs. A missing file gives the defaults; an unreadable one
/// gives the defaults and <see cref="LoadError"/>, and is rewritten on the next change.
/// </summary>
public sealed class UserSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string? _path;
    private List<string> _favorites;

    /// <param name="path">The settings file, or null to keep settings in memory only (tests).</param>
    /// <param name="defaultFavorites">Used when there is no file yet, or it cannot be read.</param>
    public UserSettingsStore(string? path, IReadOnlyList<string> defaultFavorites)
    {
        _path = path;
        _favorites = Distinct(defaultFavorites);
        Load();
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObjectWorld", "settings.json");

    public string? LoadError { get; private set; }

    /// <summary>Favorite command IDs in display order, including ones not available this session.</summary>
    public IReadOnlyList<string> Favorites => _favorites;

    public void SetFavorites(IEnumerable<string> favorites)
    {
        var next = Distinct(favorites);
        if (next.SequenceEqual(_favorites, StringComparer.Ordinal))
            return;
        _favorites = next;
        Save();
    }

    private static List<string> Distinct(IEnumerable<string> ids) =>
        [.. ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)];

    private sealed record FileModel(int Version, List<string>? Favorites);

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;
        try
        {
            if (JsonSerializer.Deserialize<FileModel>(File.ReadAllBytes(_path), JsonOptions)?.Favorites is { } favorites)
                _favorites = Distinct(favorites);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LoadError = $"Could not read {_path}: {ex.Message}. Using the default favorites.";
        }
    }

    private void Save()
    {
        if (_path is null)
            return;
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new FileModel(1, _favorites), JsonOptions));
        File.Move(temp, _path, overwrite: true);
        LoadError = null;
    }
}
