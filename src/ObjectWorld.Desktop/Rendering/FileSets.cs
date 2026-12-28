using System.Diagnostics.CodeAnalysis;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>Which files open together in one window (Spec 43 §6), with the user's Open with… choices.</summary>
public sealed class FileSets(FileViewRegistry views, UserSettingsStore? settings)
{
    /// <summary>More files than this aren't handed over at once.</summary>
    public const int MaxFiles = 10_000;

    public IReadOnlyList<FileSetViewDefinition> All => views.SetViews;

    /// <param name="typeId">Null for a file that has none yet, as in a mounted folder: then it goes by the name.</param>
    public FileSetViewDefinition? For(string name, string? typeId = null) =>
        views.SetViewFor(views.OpenAs(name, typeId ?? views.Types.TypeIdFor(name), settings?.OpenWith ?? new Dictionary<string, string>()));
}

/// <summary>Files to show together.</summary>
/// <param name="Source">What they are read through; closed when they aren't shown any more.</param>
public sealed record FileSetRequest(FileSetViewDefinition View, IReadOnlyList<IFileItem> Files, IDisposable? Source = null);

/// <summary>A file of a mounted folder, for a viewer: its name and contents, and nothing of where it is.</summary>
internal sealed class MountedFileItem(IMountSource source, MountEntry entry) : IFileItem
{
    public string Name => entry.Name;
    public bool IsFolder => false;
    public bool IsMounted => true;

    /// <summary>Tells it from the others, and finds nothing in any world.</summary>
    public string Reference { get; } = "opened:" + Guid.NewGuid().ToString("N");

    public IReadOnlyList<IFileItem> List() => [];
    public bool TryOpenRead([NotNullWhen(true)] out Stream? stream) => source.TryOpenRead(entry.Path, out stream);
}
