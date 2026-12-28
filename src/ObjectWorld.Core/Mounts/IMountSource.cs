using System.Diagnostics.CodeAnalysis;

namespace ObjectWorld.Core.Mounts;

/// <param name="Path">From the mounted folder, as <see cref="MountPath"/> has it.</param>
public sealed record MountEntry(string Path, string Name, bool IsFolder, long Size, DateTimeOffset Modified);

/// <summary>
/// A folder seen from a world (Spec 42 §2): list, search, open and watch. There is nothing here that writes, and nothing that says where
/// the folder really is. Any call can fail at any time.
/// </summary>
public interface IMountSource : IDisposable
{
    /// <summary>Whether the folder was there when it was last looked for. Never waits.</summary>
    bool IsAvailable { get; }

    /// <summary>Looks whether the folder is there, in the background: a network drive can take long to answer.</summary>
    Task<bool> CheckAsync(CancellationToken cancellationToken);

    /// <summary>What a folder has, a page at a time, read in the background.</summary>
    /// <exception cref="MountException">The folder isn't there, or can't be read.</exception>
    IAsyncEnumerable<IReadOnlyList<MountEntry>> ListAsync(string folder, CancellationToken cancellationToken);

    /// <summary>Files anywhere in the folder whose name has this text, a page at a time.</summary>
    /// <exception cref="MountException">The folder isn't there, or can't be read.</exception>
    IAsyncEnumerable<IReadOnlyList<MountEntry>> SearchAsync(string text, CancellationToken cancellationToken);

    /// <summary>The file or folder of a path, as it is now; null when there is none.</summary>
    Task<MountEntry?> FindAsync(string path, CancellationToken cancellationToken);

    /// <summary>Opens a file to read. Other programs can still write, rename or delete it.</summary>
    bool TryOpenRead(string path, [NotNullWhen(true)] out Stream? stream);

    /// <summary>Something in the folder changed, or it came or went. Raised on any thread; not every change is noticed.</summary>
    event Action? Changed;
}

/// <summary>A mounted folder couldn't be read. The message never says where it is.</summary>
public sealed class MountException(string message) : IOException(message);
