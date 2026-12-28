using System.Diagnostics.CodeAnalysis;

namespace ObjectWorld.Core.Mounts;

/// <summary>
/// The only form in which a place in a mounted folder is written: names with <c>/</c> between them, from the folder down, and empty for
/// the folder itself (Spec 42 §2). Whatever could mean another place, a stream or a device is refused, not corrected.
/// </summary>
public static class MountPath
{
    private const int MaxLength = 4_000;

    private static readonly HashSet<string> s_devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>The names of a path, or false when it isn't one that can be used.</summary>
    public static bool TryParse(string? path, [NotNullWhen(true)] out string[]? names)
    {
        names = null;
        if (path is null || path.Length > MaxLength)
            return false;
        if (path.Length == 0)
        {
            names = [];
            return true;
        }
        var parts = path.Split('/');
        if (!parts.All(IsName))
            return false;
        names = parts;
        return true;
    }

    /// <summary>Whether a file or folder of this name can be reached. A few that Windows allows only by tricks can't.</summary>
    public static bool IsName(string name) =>
        name.Length is > 0 and <= 255
        && name[^1] is not ('.' or ' ') // also "." and ".."; Windows drops them, so the name would mean another file
        && !name.Any(c => c < ' ' || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
        && !s_devices.Contains(name.Split('.')[0].TrimEnd(' '));
}
