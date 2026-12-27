using ObjectWorld.Core.Commands;

namespace ObjectWorld.Core.Files;

/// <summary>
/// A change to a world's files (Spec 41 §2), applied like every other world command: whole or not at all.
/// Contents are stored first (<see cref="IContentStore.Add"/>); a command only names them.
/// </summary>
/// <param name="At">The time to record as created, modified or deleted.</param>
public abstract record FileCommand(DateTimeOffset At) : WorldCommand;

public sealed record CreateFolderCommand(FileId? ParentId, string Name, DateTimeOffset At, FileId? Id = null) : FileCommand(At);

public sealed record CreateFileCommand(FileId? ParentId, string Name, ContentRef Content, string? TypeId, DateTimeOffset At, FileId? Id = null) : FileCommand(At);

/// <summary>Gives a file new contents.</summary>
public sealed record WriteFileCommand(FileId Id, ContentRef Content, DateTimeOffset At) : FileCommand(At);

/// <param name="TypeId">The type the new name gives; for a folder it is ignored.</param>
public sealed record RenameFileCommand(FileId Id, string Name, string? TypeId, DateTimeOffset At) : FileCommand(At);

/// <param name="Name">A new name at the same time; the old one is kept when null.</param>
public sealed record MoveFileCommand(FileId Id, FileId? ParentId, DateTimeOffset At, string? Name = null) : FileCommand(At);

/// <summary>Copies a file, or a folder with everything in it. The copies have new IDs.</summary>
public sealed record CopyFileCommand(FileId Id, FileId? ParentId, string Name, DateTimeOffset At, FileId? NewId = null) : FileCommand(At);

/// <summary>Moves a file or folder to the recycle bin.</summary>
public sealed record DeleteFileCommand(FileId Id, DateTimeOffset At) : FileCommand(At);

/// <summary>Brings something back from the recycle bin, to its old folder, or to the top when that is gone.</summary>
/// <param name="Name">Another name, when the old one is taken by now.</param>
public sealed record RestoreFileCommand(FileId Id, DateTimeOffset At, string? Name = null) : FileCommand(At);

/// <summary>Removes entries, with everything in them, for good. Their contents go when nothing names them any more.</summary>
public sealed record PurgeFilesCommand(IReadOnlyList<FileId> Ids, DateTimeOffset At) : FileCommand(At);

public sealed record SetFileReadOnlyCommand(FileId Id, bool ReadOnly, DateTimeOffset At) : FileCommand(At);

/// <summary>
/// Puts entries exactly as given and removes others, e.g. to undo and redo any other file command, or to import many at once.
/// </summary>
public sealed record SetFileEntriesCommand(IReadOnlyList<FileEntry> Put, IReadOnlyList<FileId> Remove, DateTimeOffset At) : FileCommand(At);

public enum FileChangeKind
{
    Created,
    Written,
    Renamed,
    Moved,
    Deleted,
    Restored,

    /// <summary>Removed for good.</summary>
    Purged,

    /// <summary>Only its details changed, e.g. read-only.</summary>
    DetailsChanged,
}

/// <summary>What happened to one file or folder. For a folder, what is inside it isn't listed as well.</summary>
/// <param name="Path">Where it is now, or was before it was deleted.</param>
/// <param name="OldPath">Where it was, when renamed or moved.</param>
public sealed record FileChange(FileId Id, FileChangeKind Kind, string Path, bool IsFolder, string? OldPath = null);
