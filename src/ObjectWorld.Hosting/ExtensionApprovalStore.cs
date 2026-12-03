using System.Text.Json;

namespace ObjectWorld.Hosting;

public sealed record ExtensionApproval(string Id, string Version, string Hash, DateTimeOffset ApprovedAt);

/// <summary>
/// Which extensions the user has approved (by content hash) or disabled. Stored as JSON in the user's
/// local app data. A missing or unreadable file means nothing is approved, which fails safe: no
/// unapproved code runs, and the user is simply asked again.
/// </summary>
public sealed class ExtensionApprovalStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, ExtensionApproval> _approved = new(StringComparer.Ordinal);
    private readonly HashSet<string> _disabled = new(StringComparer.Ordinal);

    public ExtensionApprovalStore(string path, TimeProvider? time = null)
    {
        _path = path;
        _time = time ?? TimeProvider.System;
        Load();
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObjectWorld", "extensions-approved.json");

    /// <summary>Set when the file existed but could not be read; it will be rewritten on the next change.</summary>
    public string? LoadError { get; private set; }

    public IReadOnlyCollection<ExtensionApproval> Approvals => _approved.Values;

    public bool IsApproved(string id, string hash) => _approved.TryGetValue(id, out var a) && a.Hash == hash;

    public bool IsDisabled(string id) => _disabled.Contains(id);

    public void Approve(string id, string version, string hash)
    {
        _approved[id] = new ExtensionApproval(id, version, hash, _time.GetUtcNow());
        Save();
    }

    public void SetDisabled(string id, bool disabled)
    {
        if (disabled ? _disabled.Add(id) : _disabled.Remove(id))
            Save();
    }

    private sealed record FileModel(int Version, List<ExtensionApproval> Approved, List<string> Disabled);

    private void Load()
    {
        if (!File.Exists(_path))
            return;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllBytes(_path), JsonOptions);
            foreach (var approval in model?.Approved ?? [])
                _approved[approval.Id] = approval;
            foreach (var id in model?.Disabled ?? [])
                _disabled.Add(id);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LoadError = $"Could not read {_path}: {ex.Message}. No extensions are treated as approved.";
            _approved.Clear();
            _disabled.Clear();
        }
    }

    private void Save()
    {
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(
            new FileModel(1, [.. _approved.Values.OrderBy(a => a.Id)], [.. _disabled.Order()]), JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }
}
