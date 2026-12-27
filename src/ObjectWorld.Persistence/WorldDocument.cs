using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Persistence;

/// <summary>Host data saved alongside the object graph.</summary>
public sealed record WorldMetadata(string WorkspaceText = "")
{
    public static readonly WorldMetadata Empty = new();
}

/// <summary>The result of parsing and validating a world document. Nothing has been executed.</summary>
/// <param name="Registry">Built-in types plus inert placeholders for any unknown type keys.</param>
/// <param name="Warnings">Non-fatal findings, e.g. preserved unknown types or properties.</param>
public sealed record LoadedWorld(
    WorldSnapshot Snapshot,
    TypeRegistry Registry,
    WorldMetadata Metadata,
    int FormatVersion,
    IReadOnlyList<string> Warnings)
{
    /// <summary>File contents the document carried itself (Spec 41 §4); they must be stored before the world is used.</summary>
    public IReadOnlyList<byte[]> InlineContents { get; init; } = [];

    public int BehaviorCount => Snapshot.Objects.Values.Sum(o => o.CodeCount);
}

/// <summary>The document could not be loaded. Nothing was opened and the file was not modified.</summary>
public sealed class WorldLoadException(string message, IReadOnlyList<string>? details = null, Exception? inner = null)
    : Exception(details is { Count: > 0 } ? $"{message}\n- {string.Join("\n- ", details)}" : message, inner)
{
    public string Summary { get; } = message;
    public IReadOnlyList<string> Details { get; } = details ?? [];
}

public static class WorldFormat
{
    public const string FormatName = "objectworld";

    /// <summary>The version this build writes. Older versions are migrated on load; newer ones are rejected.</summary>
    public const int CurrentVersion = 6;

    public const string FileExtension = ".oworld.json";

    /// <summary>An exported world with files (Spec 41 §4): a zip of the world document and the contents.</summary>
    public const string ZipExtension = ".oworld.zip";

    /// <summary>A path with the right one of the two extensions, whichever of them (or another) it had.</summary>
    public static string WithExtension(string path, bool zip) => WithoutExtension(path) + (zip ? ZipExtension : FileExtension);

    public static string WithoutExtension(string path) =>
        path.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase) ? path[..^FileExtension.Length]
        : path.EndsWith(ZipExtension, StringComparison.OrdinalIgnoreCase) ? path[..^ZipExtension.Length]
        : Path.ChangeExtension(path, null);

    public const long MaxFileBytes = 64L * 1024 * 1024;
    public const int MaxObjects = 100_000;

    /// <summary>Files and folders a document may list; the user's own limit (Spec 41 §5) is at most this.</summary>
    public const int MaxFileEntries = 100_000;

    /// <summary>JSON nesting allowed: document structure plus <see cref="Core.Values.ValueLimits.MaxDepth"/> value levels, tagged.</summary>
    public const int MaxJsonDepth = 8 + 2 * Core.Values.ValueLimits.MaxDepth;
}
