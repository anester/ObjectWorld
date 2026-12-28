using System.Collections.Immutable;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Core.Files;

/// <summary>What an app may do with the files of the world it is in (Spec 41 §9).</summary>
public enum FileAccessLevel
{
    None,
    Read,
    Full,
}

public static class FileAccessLevels
{
    public const string None = "none";
    public const string Read = "read";
    public const string Full = "full";
    public static readonly string[] All = [Full, Read, None];

    /// <summary>Anything unknown gives nothing.</summary>
    public static FileAccessLevel Parse(string? text) => text switch { Full => FileAccessLevel.Full, Read => FileAccessLevel.Read, _ => FileAccessLevel.None };
}

/// <summary>
/// The world's files as scripts, bindings and events reach them. An app's instance is given one for its host world, and this is the one
/// thing of the host it can reach (Spec 12 §6): it holds the host world privately, looks up what is allowed at every call, and offers
/// nothing but files.
/// </summary>
public sealed class WorldFileAccess
{
    private readonly WorldRuntime _world;
    private readonly Func<FileAccessLevel> _level;
    private Action<ImmutableArray<FileChange>, object?>? _changed;

    public WorldFileAccess(WorldRuntime world, Func<FileAccessLevel>? level = null) => (_world, _level) = (world, level ?? (() => FileAccessLevel.Full));

    public FileAccessLevel Level => _level();

    /// <exception cref="WorldFileException">Reading isn't allowed.</exception>
    public FileTree Files
    {
        get
        {
            Need(FileAccessLevel.Read);
            return _world.CaptureSnapshot().Files;
        }
    }

    public WorldFileLimits Limits => _world.FileLimits;

    public Stream Open(ContentRef content)
    {
        Need(FileAccessLevel.Read);
        // Only what a file here has: a hash from somewhere else opens nothing.
        return _world.CaptureSnapshot().Files.Names(content.Hash) ? _world.Contents.Open(content) : throw new WorldFileException("There is no file with these contents.");
    }

    public ContentRef Store(Stream contents, CancellationToken cancellationToken = default)
    {
        Need(FileAccessLevel.Full);
        return _world.Contents.Add(contents, _world.FileLimits.MaxFileBytes, cancellationToken);
    }

    public string? TypeOf(string name) => _world.Types.TypeOfFileName?.Invoke(name);

    /// <summary>Runs a file command, from any thread.</summary>
    public CommandResult Run(FileCommand command)
    {
        Need(FileAccessLevel.Full);
        return _world.Invoke(command);
    }

    /// <summary>Has open editors write what was typed in a file, so a script reads it. From any thread.</summary>
    public void Flush(FileId id) => _world.FlushFilesFromAnyThread(id);

    /// <summary>What changed and what made it (null: the user). An empty list: what is allowed changed, so anything may be different. On the dispatcher.</summary>
    public event Action<ImmutableArray<FileChange>, object?>? Changed
    {
        add
        {
            if (_changed is null)
                _world.Changed += OnWorldChanged;
            _changed += value;
        }
        remove
        {
            _changed -= value;
            if (_changed is null)
                _world.Changed -= OnWorldChanged;
        }
    }

    /// <summary>The host changed what is allowed.</summary>
    public void LevelChanged() => _changed?.Invoke([], null);

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.FilesChanged && Level >= FileAccessLevel.Read)
            _changed?.Invoke(change.Files, WorldRuntime.AmbientOrigin ?? _world.CurrentOrigin);
    }

    private void Need(FileAccessLevel level)
    {
        if (Level < level)
            throw new WorldFileException(level == FileAccessLevel.Full && Level == FileAccessLevel.Read
                ? "This app may read the world's files but not change them (filesAccess is read)."
                : "This app may not use the world's files (filesAccess is none).");
    }
}
