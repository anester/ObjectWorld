namespace ObjectWorld.Core.Runtime;

/// <summary>A named file of shared C# code (Spec 13): ordinary types, usable from every script.</summary>
public sealed record CodeFile(string Name, string Source)
{
    /// <summary>At most this many code files in a world (Spec 13 §8).</summary>
    public const int MaxFiles = 100;

    /// <summary>At most this much source in all of them together, in characters.</summary>
    public const int MaxTotalLength = 1024 * 1024;

    public const int MaxNameLength = 100;

    /// <summary>What is wrong with a world's set of code files, or null if nothing is.</summary>
    public static string? Validate(IReadOnlyList<CodeFile> files)
    {
        if (files.Count > MaxFiles)
            return $"A world can have at most {MaxFiles} code files.";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long length = 0;
        foreach (var file in files)
        {
            if (file is null || file.Source is null || string.IsNullOrWhiteSpace(file.Name) || file.Name != file.Name.Trim())
                return "Every code file needs a name, without spaces at either end, and some source (which may be empty).";
            if (file.Name.Length > MaxNameLength)
                return $"Code file names must be at most {MaxNameLength} characters.";
            if (!names.Add(file.Name))
                return $"There is already a code file named '{file.Name}'.";
            length += file.Source.Length;
        }
        return length > MaxTotalLength ? "Shared code can be at most 1 MB in total." : null;
    }
}
