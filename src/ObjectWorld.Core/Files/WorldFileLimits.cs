namespace ObjectWorld.Core.Files;

/// <summary>
/// How much a world's files may hold on this computer (Spec 41 §5): the defaults, and the range each setting allows.
/// A world that is already over a limit still opens; only additions are refused.
/// </summary>
public sealed record WorldFileLimits
{
    private const long MB = 1024 * 1024;
    private const long GB = 1024 * MB;

    public static readonly WorldFileLimits Default = new();

    /// <summary>For reading what is already in the library.</summary>
    public static readonly WorldFileLimits Unlimited = new() { MaxFileBytes = long.MaxValue, MaxWorldBytes = long.MaxValue, MaxEntries = int.MaxValue };

    /// <summary>The largest single file.</summary>
    public long MaxFileBytes { get; init; } = 500 * MB;

    /// <summary>The contents of a world's current files and its recycle bin together, each content counted once.</summary>
    public long MaxWorldBytes { get; init; } = 5 * GB;

    /// <summary>From here on, the status bar and the Files pane warn.</summary>
    public long WarnWorldBytes { get; init; } = 1 * GB;

    /// <summary>Files and folders in a world, the recycle bin included.</summary>
    public int MaxEntries { get; init; } = 20_000;

    /// <summary>The largest file a text or table editor opens for editing; a larger one is shown read-only, up to this size.</summary>
    public long MaxEditorBytes { get; init; } = 2 * MB;

    public static readonly (long Min, long Max) FileBytesRange = (1 * MB, 4 * GB);
    public static readonly (long Min, long Max) WorldBytesRange = (10 * MB, 1024 * GB);
    public static readonly (long Min, long Max) WarnBytesRange = (1 * MB, 1024 * GB);
    public static readonly (int Min, int Max) EntriesRange = (100, 100_000);
    public static readonly (long Min, long Max) EditorBytesRange = (64 * 1024, 20 * MB);

    /// <summary>The same limits with every value inside its allowed range, e.g. after reading a settings file.</summary>
    public WorldFileLimits Clamped() => new()
    {
        MaxFileBytes = Math.Clamp(MaxFileBytes, FileBytesRange.Min, FileBytesRange.Max),
        MaxWorldBytes = Math.Clamp(MaxWorldBytes, WorldBytesRange.Min, WorldBytesRange.Max),
        WarnWorldBytes = Math.Clamp(WarnWorldBytes, WarnBytesRange.Min, WarnBytesRange.Max),
        MaxEntries = Math.Clamp(MaxEntries, EntriesRange.Min, EntriesRange.Max),
        MaxEditorBytes = Math.Clamp(MaxEditorBytes, EditorBytesRange.Min, EditorBytesRange.Max),
    };

    /// <summary>A size in words: "512 bytes", "1.5 MB".</summary>
    public static string Describe(long bytes) =>
        bytes >= GB ? FormattableString.Invariant($"{(double)bytes / GB:0.##} GB")
        : bytes >= MB ? FormattableString.Invariant($"{(double)bytes / MB:0.##} MB")
        : bytes >= 1024 ? FormattableString.Invariant($"{(double)bytes / 1024:0.#} KB")
        : bytes == 1 ? "1 byte" : $"{bytes} bytes";
}
