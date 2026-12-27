namespace ObjectWorld.Core.Files;

/// <summary>
/// Paths and names in a world's file system (Spec 41 §2): they start with <c>/</c>, use <c>/</c>, keep
/// their case and compare without it. Every allowed name is also a valid name in Windows, so any file can be exported.
/// </summary>
public static class WorldPath
{
    public const string Root = "/";
    public const int MaxNameLength = 255;

    /// <summary>Folders inside each other.</summary>
    public const int MaxDepth = 32;

    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>What is wrong with a file or folder name, or null when it can be used.</summary>
    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return "A name can't be empty.";
        if (name is "." or "..")
            return $"'{name}' can't be used as a name.";
        if (name.Length > MaxNameLength)
            return $"A name can have at most {MaxNameLength} characters.";
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsControl(c))
                return "A name can't contain control characters.";
            if (c is '/' or '\\' or '<' or '>' or ':' or '"' or '|' or '?' or '*')
                return $"A name can't contain '{c}'.";
            // Half of a character pair can't be written to the world file.
            if (char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[++i])))
                return "The name contains an invalid character.";
        }
        if (name[^1] is '.' or ' ')
            return "A name can't end with a dot or a space.";
        // Windows reserves these with any extension too: "nul.txt" is the null device.
        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        return Reserved.Contains(stem) ? $"'{stem}' is a name Windows keeps for itself." : null;
    }

    /// <summary>The names in a path; none for the root. A trailing <c>/</c> is accepted.</summary>
    /// <exception cref="WorldFileException">It isn't a path, or a name in it can't exist.</exception>
    public static IReadOnlyList<string> Split(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/')
            throw new WorldFileException($"'{path}' is not a path in the world: paths start with '/'.");
        if (path == Root)
            return [];
        var names = (path[^1] == '/' ? path[1..^1] : path[1..]).Split('/');
        foreach (var name in names)
            if (ValidateName(name) is { } problem)
                throw new WorldFileException($"'{path}' is not a valid path: {problem}");
        return names;
    }

    public static string Combine(string folder, string name) => folder == Root ? Root + name : $"{folder}/{name}";

    /// <summary>The extension in lower case without the dot, or "": "Photo.JPG" gives "jpg". A name that only starts with a dot has none.</summary>
    public static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? "" : name[(dot + 1)..].ToLowerInvariant();
    }

    /// <summary>"name (2).txt", "name (3).txt", …: the first one that isn't taken, or the name itself when it is free.</summary>
    public static string FreeName(string name, Func<string, bool> isTaken)
    {
        if (!isTaken(name))
            return name;
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot <= 0 ? (name, "") : (name[..dot], name[dot..]);
        for (var n = 2; ; n++)
        {
            var suffix = $" ({n})";
            var room = MaxNameLength - suffix.Length - extension.Length;
            var kept = stem.Length <= room ? stem : stem[..Math.Max(1, room)];
            if (char.IsHighSurrogate(kept[^1]) && kept.Length > 1)
                kept = kept[..^1];
            var candidate = kept + suffix + extension;
            if (!isTaken(candidate))
                return candidate;
        }
    }

    /// <summary>A name made valid by replacing what isn't allowed, e.g. an object's name turned into a file name.</summary>
    public static string MakeName(string? text, string fallback)
    {
        var name = new string([.. (text ?? "").Trim().Select(c => ValidateName($"a{c}a") is null ? c : '_')]).TrimEnd('.', ' ');
        if (name.Length > 200)
            name = name[..200].TrimEnd('.', ' ');
        return name.Length == 0 ? fallback : ValidateName(name) is null ? name : ValidateName($"_{name}") is null ? $"_{name}" : fallback;
    }
}

/// <summary>A file or folder doesn't exist, can't be used that way, or a path is wrong. The message names the path and the reason.</summary>
public sealed class WorldFileException(string message) : WorldException(message);
