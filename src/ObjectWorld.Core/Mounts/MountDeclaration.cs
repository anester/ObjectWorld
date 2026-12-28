using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObjectWorld.Core.Mounts;

/// <summary>A folder a world or an app asks for by name (Spec 42 §4). It is saved with them; which folder that is on a computer is not.</summary>
public sealed record MountDeclaration
{
    /// <summary>An identifier, as in <c>Mounts["Music"]</c>.</summary>
    public string Name { get; init; } = "";

    /// <summary>What the folder is for, shown to the user who chooses one.</summary>
    public string Purpose { get; init; } = "";

    /// <summary>The file extensions that are listed, such as <c>mp3; ogg</c>; empty for all.</summary>
    public string FileTypes { get; init; } = "";

    public bool Required { get; init; }
}

/// <summary>The <c>mounts</c> property of a world and an App: a JSON list of <see cref="MountDeclaration"/>.</summary>
public static class MountDeclarations
{
    public const int MaxMounts = 20;
    public const int MaxNameLength = 40;
    public const int MaxPurposeLength = 300;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    /// <summary>What to store; no mounts are an empty text.</summary>
    public static string Write(IReadOnlyCollection<MountDeclaration> mounts) => mounts.Count == 0 ? "" : JsonSerializer.Serialize(mounts, Options);

    /// <summary>The mounts of a property; none, with the reason, when it isn't valid.</summary>
    public static IReadOnlyList<MountDeclaration> Parse(string? json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
            return [];
        List<MountDeclaration?>? found;
        try { found = JsonSerializer.Deserialize<List<MountDeclaration?>>(json, Options); }
        catch (JsonException)
        {
            error = "The mounts aren't valid JSON.";
            return [];
        }
        List<MountDeclaration> mounts = [.. (found ?? []).OfType<MountDeclaration>()
            .Select(m => m with { Name = m.Name ?? "", Purpose = m.Purpose ?? "", FileTypes = m.FileTypes ?? "" })];
        error = Problem(mounts);
        return error is null ? mounts : [];
    }

    public static string? Problem(IReadOnlyList<MountDeclaration> mounts)
    {
        if (mounts.Count > MaxMounts)
            return $"There can be at most {MaxMounts} mounts.";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mount in mounts)
        {
            if (!IsName(mount.Name))
                return $"'{mount.Name}' isn't a name for a mount: use letters, digits and _, not starting with a digit, at most {MaxNameLength}.";
            if (!names.Add(mount.Name))
                return $"There are two mounts named '{mount.Name}'.";
            if (mount.Purpose.Length > MaxPurposeLength || mount.Purpose.Any(char.IsControl))
                return $"The purpose of '{mount.Name}' is one line of at most {MaxPurposeLength} characters.";
            if (mount.FileTypes.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries).Any(t => !t.TrimStart('*').TrimStart('.').All(char.IsAsciiLetterOrDigit)))
                return $"The file types of '{mount.Name}' are extensions, such as mp3; ogg.";
        }
        return null;
    }

    public static bool IsName(string name) =>
        name.Length is > 0 and <= MaxNameLength && !char.IsAsciiDigit(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
