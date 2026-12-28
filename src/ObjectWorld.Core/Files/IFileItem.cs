using System.Diagnostics.CodeAnalysis;
using ObjectWorld.Core.Mounts;

namespace ObjectWorld.Core.Files;

/// <summary>
/// A file or folder a script has and can hand to a control (Spec 43, SDK 1.15): what <c>Files.Get</c> gives, or an item of a mount. It never
/// says where on the computer it is. Remember it by its <see cref="Reference"/>, and find it again with <see cref="Runtime.WorldRuntime.FindFile"/>.
/// </summary>
public interface IFileItem
{
    string Name { get; }
    bool IsFolder { get; }

    /// <summary>True for a file of a mounted folder. Nothing that is saved with a world may depend on one.</summary>
    bool IsMounted { get; }

    /// <summary>A text that finds it again, in the same world or app only: its path in the world, or a mounted item's reference.</summary>
    string Reference { get; }

    /// <summary>What is directly in a folder, by name; nothing for a file. It can take a moment for a mounted one.</summary>
    /// <exception cref="IOException">The folder isn't available.</exception>
    /// <exception cref="WorldFileException">The folder is gone, or may not be read.</exception>
    IReadOnlyList<IFileItem> List();

    /// <summary>Opens a file to read; dispose the stream. False when it is gone, can't be read, or is a folder.</summary>
    bool TryOpenRead([NotNullWhen(true)] out Stream? stream);
}

/// <summary>A file or folder of the world by its path. What is there is looked up at every call.</summary>
public sealed class WorldFileItem(WorldFileAccess files, string path) : IFileItem
{
    public string Name => WorldPath.Split(path) is { Count: > 0 } names ? names[^1] : WorldPath.Root;
    public bool IsFolder => Find() is { IsFolder: true };
    public bool IsMounted => false;
    public string Reference => path;

    private FileEntry? Find() => files.Files.At(path);

    public IReadOnlyList<IFileItem> List()
    {
        var tree = files.Files;
        var folder = tree.At(path);
        if (path != WorldPath.Root && folder is null)
            throw new WorldFileException($"There is no '{path}'.");
        return folder is { IsFolder: false } ? []
            : [.. tree.Children(folder?.Id).Where(e => e.DeletedAt is null).Select(e => tree.PathOf(e.Id)).Order(WorldPath.Comparer).Select(p => new WorldFileItem(files, p))];
    }

    public bool TryOpenRead([NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        try
        {
            if (Find() is not { IsFolder: false } file)
                return false;
            files.Flush(file.Id);
            if (Find() is not { Content: { } content })
                return false;
            stream = files.Open(content);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldFileException) { return false; }
    }
}
