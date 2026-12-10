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
    public int BehaviorCount => Snapshot.Objects.Values.Sum(o => o.Behaviors.Count);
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
    public const int CurrentVersion = 3;

    public const string FileExtension = ".oworld.json";

    public const long MaxFileBytes = 64L * 1024 * 1024;
    public const int MaxObjects = 100_000;

    /// <summary>JSON nesting allowed: document structure plus <see cref="Core.Values.ValueLimits.MaxDepth"/> value levels, tagged.</summary>
    public const int MaxJsonDepth = 8 + 2 * Core.Values.ValueLimits.MaxDepth;
}
