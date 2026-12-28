using System.Text.Json;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Hosting;

/// <summary>Pane sizes, collapsed panes and window placement, as last left by the user.</summary>
/// <param name="FullScreen">Whether run mode was last left in full screen (Spec 8 §4).</param>
public sealed record WindowSize(double Width, double Height, bool FullScreen = false);

/// <summary>The explorer's selected tab ("Objects", "Queries" or "Other") and scroll offset in a world (Spec 27 §3).</summary>
public sealed record ExplorerViewState(string Tab, double Scroll);

/// <summary>
/// What the user put on the ribbon (Spec 28 §3): entries are <c>cat:&lt;category&gt;</c>, <c>tool:&lt;command id&gt;</c>
/// and <c>sep</c>, in order. Entries for tools that aren't available this session are kept, not shown.
/// </summary>
/// <param name="Items">Null means the default ribbon.</param>
/// <param name="IconsOnly">Show icons without labels on tool buttons.</param>
/// <param name="Sections">The sections the user made (Spec 33 §3), by name; an entry <c>sec:&lt;name&gt;</c> in <paramref name="Items"/> puts one on the ribbon.</param>
public sealed record RibbonSettings(IReadOnlyList<string>? Items, bool IconsOnly = false, IReadOnlyDictionary<string, RibbonSection>? Sections = null);

/// <summary>A ribbon section: an icon and the command IDs of its tools (<c>create:&lt;type&gt;</c>), kept even while a tool isn't available.</summary>
public sealed record RibbonSection(string Icon, IReadOnlyList<string> Tools);

public sealed record ShellLayout
{
    public double LeftWidth { get; init; } = 280;
    public bool LeftCollapsed { get; init; }
    public double InspectorWidth { get; init; } = 340;
    public bool InspectorCollapsed { get; init; }
    public double DeveloperHeight { get; init; } = 240;
    public bool DeveloperCollapsed { get; init; } = true;
    public double? WindowWidth { get; init; }
    public double? WindowHeight { get; init; }
    public int? WindowX { get; init; }
    public int? WindowY { get; init; }
    public bool Maximized { get; init; }
    public bool SnapToGrid { get; init; }

    /// <summary>Explorer rows as before Spec 27 (taller, type on the right) instead of the compact default.</summary>
    public bool ExplorerComfortable { get; init; }

    /// <summary>Whether the left dock was last left on the Tools panel (Spec 28 §2) rather than the Explorer.</summary>
    public bool LeftTools { get; init; }

    /// <summary>Whether the editor was last left in full screen (Spec 8 §4); run mode remembers its own per world.</summary>
    public bool FullScreen { get; init; }

    /// <summary>The help pane (Spec 5 §5): hidden by default, to the right of the inspector.</summary>
    public double HelpWidth { get; init; } = 420;
    public bool HelpCollapsed { get; init; } = true;

    /// <summary>Run mode's window size per world ID (Spec 3 §5), so a dashboard reopens at its last size.</summary>
    public IReadOnlyDictionary<string, WindowSize>? RunWindowSizes { get; init; }

    /// <summary>
    /// The explorer's collapsed rows per world ID (Spec 6 §4): heading keys ("#Queries") and object IDs.
    /// Oldest world first, so the oldest is dropped at the cap.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? ExplorerCollapsed { get; init; }

    /// <summary>The explorer's tab and scroll per world ID, oldest first. Kept here until the state store (Spec 29) exists.</summary>
    public IReadOnlyDictionary<string, ExplorerViewState>? ExplorerViews { get; init; }
}

/// <summary>
/// Per-user shell settings, stored as JSON in local app data and never in world files: the ordered
/// list of favorite command IDs and the window layout. A missing file gives the defaults; an unreadable one
/// gives the defaults and <see cref="LoadError"/>, and is rewritten on the next change.
/// </summary>
/// <summary>A folder of this computer the user looks at (Spec 42 §3). It is only ever in the settings, never in a world.</summary>
public sealed record PersonalMount(string Name, string Folder);

public sealed class UserSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string? _path;
    private List<string> _favorites;
    private ShellLayout _layout = new();
    private RibbonSettings _ribbon = new(null);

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

    public ShellLayout Layout => _layout;

    public RibbonSettings Ribbon => _ribbon;

    private static bool SameSections(IReadOnlyDictionary<string, RibbonSection>? a, IReadOnlyDictionary<string, RibbonSection>? b)
    {
        a ??= new Dictionary<string, RibbonSection>();
        b ??= new Dictionary<string, RibbonSection>();
        return a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other) && other.Icon == p.Value.Icon && other.Tools.SequenceEqual(p.Value.Tools, StringComparer.Ordinal));
    }

    public void SetRibbon(RibbonSettings ribbon)
    {
        if (ribbon.IconsOnly == _ribbon.IconsOnly && ribbon.Items is null == _ribbon.Items is null &&
            (ribbon.Items is null || ribbon.Items.SequenceEqual(_ribbon.Items!, StringComparer.Ordinal)) &&
            SameSections(ribbon.Sections, _ribbon.Sections))
            return;
        _ribbon = ribbon;
        Save();
    }

    public void SetLayout(ShellLayout layout)
    {
        if (layout == _layout)
            return;
        _layout = layout;
        Save();
    }

    /// <summary>This computer's limits on worlds' files (Spec 41 §5), always within their allowed ranges.</summary>
    public WorldFileLimits WorldFiles { get; private set; } = WorldFileLimits.Default;

    public void SetWorldFiles(WorldFileLimits limits)
    {
        limits = limits.Clamped();
        if (limits == WorldFiles)
            return;
        WorldFiles = limits;
        Save();
    }

    /// <summary>The file type to open a file extension with, chosen with Open with… (Spec 41 §6): extension to type ID.</summary>
    public IReadOnlyDictionary<string, string> OpenWith { get; private set; } = new Dictionary<string, string>();

    /// <param name="typeId">Null forgets the choice.</param>
    public void SetOpenWith(string extension, string? typeId)
    {
        if (extension.Length == 0 || OpenWith.GetValueOrDefault(extension) == typeId)
            return;
        var next = new Dictionary<string, string>(OpenWith, StringComparer.Ordinal);
        if (typeId is null)
            next.Remove(extension);
        else
            next[extension] = typeId;
        OpenWith = next;
        Save();
    }

    /// <summary>The folders under On this computer in the Files pane, the same in every world (Spec 42 §3).</summary>
    public IReadOnlyList<PersonalMount> Mounts { get; private set; } = [];

    public void SetMounts(IReadOnlyList<PersonalMount> mounts)
    {
        if (mounts.SequenceEqual(Mounts))
            return;
        Mounts = [.. mounts];
        Save();
    }

    private static List<string> Distinct(IEnumerable<string> ids) =>
        [.. ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)];

    private sealed record FileModel(int Version, List<string>? Favorites, ShellLayout? Layout = null, RibbonSettings? Ribbon = null, WorldFileLimits? WorldFiles = null, Dictionary<string, string>? OpenWith = null, List<PersonalMount>? Mounts = null);

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllBytes(_path), JsonOptions);
            if (model?.Favorites is { } favorites)
                _favorites = Distinct(favorites);
            if (model?.Layout is { } layout)
                _layout = layout;
            if (model?.Ribbon is { } ribbon)
                _ribbon = ribbon;
            if (model?.WorldFiles is { } limits)
                WorldFiles = limits.Clamped();
            if (model?.OpenWith is { } openWith)
                OpenWith = openWith;
            if (model?.Mounts is { } mounts)
                Mounts = [.. mounts.Where(m => m is { Name.Length: > 0, Folder: not null } && Path.IsPathFullyQualified(m.Folder))];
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
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new FileModel(1, _favorites, _layout, _ribbon, WorldFiles == WorldFileLimits.Default ? null : WorldFiles,
            OpenWith.Count == 0 ? null : new Dictionary<string, string>(OpenWith), Mounts.Count == 0 ? null : [.. Mounts]), JsonOptions));
        File.Move(temp, _path, overwrite: true);
        LoadError = null;
    }
}
