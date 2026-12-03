using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Persistence;

public enum SaveOutcome
{
    Saved,

    /// <summary>A newer snapshot of the same world was already written to this path; this one was dropped.</summary>
    Superseded,
}

/// <summary>
/// Reads and writes world documents on the local file system.
/// Saves are serialized and atomic where the platform allows: the document is written to a temporary
/// file in the destination directory, flushed, then swapped in with a rename, and the previous file is
/// kept as a <c>.bak</c> backup. No claim of power-loss durability is made beyond what the file system
/// provides for a flushed write plus rename.
/// </summary>
/// <param name="registryFactory">Type registry for loaded worlds (built-ins plus extensions); built-ins only by default.</param>
public sealed class WorldFileStore(TimeProvider? time = null, Func<Core.Schema.TypeRegistry>? registryFactory = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly Dictionary<string, (Guid WorldId, long Revision)> _lastSaved = new(StringComparer.OrdinalIgnoreCase);

    public static string BackupPathFor(string path) => path + ".bak";

    /// <summary>
    /// Serializes and writes a snapshot off the calling thread. Capture the snapshot on the world
    /// dispatcher first (<see cref="WorldRuntime.CaptureSnapshot"/>); it is immutable, so writing it
    /// later is safe even if the world keeps changing.
    /// </summary>
    /// <exception cref="IOException">The write failed; the existing file, if any, is untouched.</exception>
    public async Task<SaveOutcome> SaveAsync(string path, WorldSnapshot snapshot, WorldMetadata metadata, CancellationToken cancellationToken = default, Core.Schema.TypeRegistry? registry = null)
    {
        path = Path.GetFullPath(path);
        await _saveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // An older snapshot must never overwrite a newer one of the same world.
            if (_lastSaved.TryGetValue(path, out var last) && last.WorldId == snapshot.WorldId && last.Revision > snapshot.Revision)
                return SaveOutcome.Superseded;

            var bytes = await Task.Run(() => WorldDocumentSerializer.Serialize(snapshot, metadata, _time.GetUtcNow(), registry), cancellationToken)
                .ConfigureAwait(false);
            await Task.Run(() => WriteAtomically(path, bytes), cancellationToken).ConfigureAwait(false);
            _lastSaved[path] = (snapshot.WorldId, snapshot.Revision);
            return SaveOutcome.Saved;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private static void WriteAtomically(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path) ?? throw new IOException($"Invalid path '{path}'.");
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temp, path, BackupPathFor(path), ignoreMetadataErrors: true);
            else
                File.Move(temp, path);
        }
        finally
        {
            try { File.Delete(temp); } catch { /* best effort; usually already moved */ }
        }
    }

    /// <summary>Reads and validates a document without executing anything.</summary>
    /// <exception cref="WorldLoadException">The file is missing, too large, malformed or unsupported.</exception>
    public async Task<LoadedWorld> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                throw new WorldLoadException($"File not found: {path}");
            if (info.Length > WorldFormat.MaxFileBytes)
                throw new WorldLoadException($"The file is larger than {WorldFormat.MaxFileBytes / (1024 * 1024)} MB.");
            bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WorldLoadException($"Could not read {path}: {ex.Message}", inner: ex);
        }

        return await Task.Run(() => WorldDocumentSerializer.Deserialize(bytes, registryFactory), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Forgets save ordering for a path, e.g. after a different world is opened from it.</summary>
    public void ResetSaveOrdering(string path) => _lastSaved.Remove(Path.GetFullPath(path));
}
