using System.Text.Json;

namespace ObjectWorld.Hosting;

/// <summary>
/// Which folder of this computer each declared mount is (Spec 42 §4), by world, app and mount name. Kept in the data folder, never in the
/// library, a world, its history or a log. Nothing here is given to scripts.
/// </summary>
public sealed class MountChoices
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string? _path;
    private readonly Dictionary<string, string> _once = new(StringComparer.OrdinalIgnoreCase);
    private List<Choice> _choices = [];

    /// <param name="App">The App object of the world that declared it; null for the world itself.</param>
    private sealed record Choice(Guid World, Guid? App, string Name, string Folder);

    /// <param name="dataFolder">Null keeps the choices in memory only.</param>
    /// <param name="once">Folders for a world's own mounts for this run (<c>--mount</c>), which are never saved.</param>
    public MountChoices(string? dataFolder, IEnumerable<KeyValuePair<string, string>>? once = null)
    {
        _path = dataFolder is null ? null : Path.Combine(dataFolder, "mounts.json");
        foreach (var (name, folder) in once ?? [])
            _once[name] = folder;
        try
        {
            if (_path is not null && File.Exists(_path))
                _choices = [.. (JsonSerializer.Deserialize<List<Choice?>>(File.ReadAllBytes(_path), Options) ?? []).OfType<Choice>()
                    .Where(c => c is { Name.Length: > 0, Folder: not null } && Path.IsPathFullyQualified(c.Folder))];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { } // the user is asked again
    }

    /// <summary>A choice was made, changed or cleared.</summary>
    public event Action? Changed;

    /// <summary>The folder chosen for a mount, or null. An app is never given the world's own.</summary>
    public string? Find(Guid world, Guid? app, string name) =>
        app is null && _once.TryGetValue(name, out var once) ? once : _choices.Find(c => Is(c, world, app, name))?.Folder;

    /// <param name="folder">Null forgets the choice.</param>
    public void Set(Guid world, Guid? app, string name, string? folder)
    {
        var next = _choices.Where(c => !Is(c, world, app, name)).ToList();
        if (folder is not null)
            next.Add(new Choice(world, app, name, folder));
        if (app is null)
            _once.Remove(name); // chosen by hand now
        Save(next);
    }

    /// <summary>A world was duplicated on this computer: its copy, and the apps in it, use the same folders.</summary>
    public void CopyWorld(Guid from, Guid to) => Save([.. _choices.Where(c => c.World != to), .. _choices.Where(c => c.World == from).Select(c => c with { World = to })]);

    /// <summary>A world was deleted for good.</summary>
    public void RemoveWorld(Guid world) => Save([.. _choices.Where(c => c.World != world)]);

    private static bool Is(Choice c, Guid world, Guid? app, string name) =>
        c.World == world && c.App == app && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase);

    private void Save(List<Choice> next)
    {
        if (!next.SequenceEqual(_choices) && _path is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next, Options));
            File.Move(temp, _path, overwrite: true);
        }
        _choices = next;
        Changed?.Invoke();
    }
}
