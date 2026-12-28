namespace ObjectWorld.Core.Mounts;

/// <summary>Which folders can't be mounted (Spec 42 §2): ObjectWorld's own, what is in them, and whatever contains them.</summary>
public static class MountRules
{
    /// <summary>Why a folder is refused, or null. It looks at the disk, so don't call it where waiting matters.</summary>
    /// <param name="own">The library, data, settings and secrets folders, as this run uses them. They needn't exist yet.</param>
    public static string? Refuse(string folder, IEnumerable<string> own)
    {
        if (!Path.IsPathFullyQualified(folder))
            return "Choose a folder with its full path.";
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder) || RealPaths.OfFolder(folder) is not { } place)
            return "The folder isn't there, or can't be read.";
        var above = Above(folder).Select(RealPaths.Identity).OfType<(uint, ulong)>().ToHashSet();
        var itself = RealPaths.Identity(folder);
        foreach (var each in own)
        {
            // Compared by where they are and by which folder it is: a link, a short name or a network name leads to the same one.
            var (exists, rest) = Nearest(Path.GetFullPath(each));
            if (exists is null)
                continue;
            var ownPlace = RealPaths.OfFolder(exists) is { } real ? Path.Join(real, rest) : null;
            if ((ownPlace is not null && (RealPaths.IsInside(place, ownPlace) || RealPaths.IsInside(ownPlace, place)))
                || (rest.Length == 0 && RealPaths.Identity(exists) is { } known && above.Contains(known))
                || (itself is { } id && Above(exists).Any(a => RealPaths.Identity(a) == id)))
                return "ObjectWorld keeps its own worlds, settings or secrets in this folder, or in a folder inside it, so it can't be mounted. Choose another one.";
        }
        return null;
    }

    /// <summary>What to say before a folder that is allowed but very wide is mounted, or null.</summary>
    public static string? Warn(string folder, string userProfile)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (Path.GetPathRoot(folder) is { } root && string.Equals(Path.TrimEndingDirectorySeparator(root), folder, StringComparison.OrdinalIgnoreCase))
            return "This is a whole drive. A folder with only what is needed is safer.";
        return userProfile.Length > 0 && (RealPaths.OfFolder(folder) ?? folder) is var place && (RealPaths.OfFolder(userProfile) ?? userProfile) is var profile && RealPaths.IsInside(profile, place)
            ? "This is everything in a user's own folder, private files included. A folder with only what is needed is safer." : null;
    }

    /// <summary>A folder and those it is in.</summary>
    private static IEnumerable<string> Above(string folder)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
            yield return at;
    }

    /// <summary>The nearest folder on the way that exists, and the rest of the path.</summary>
    private static (string? Folder, string Below) Nearest(string path)
    {
        foreach (var at in Above(path))
            if (Directory.Exists(at))
                return (at, path[at.Length..].Trim('\\'));
        return (null, "");
    }
}
