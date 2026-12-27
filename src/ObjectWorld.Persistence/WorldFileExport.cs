using ObjectWorld.Core.Files;

namespace ObjectWorld.Persistence;

/// <summary>What to do when a file to be written is already there.</summary>
public enum ExistingFile
{
    /// <summary>Write under another name: "name (2).txt".</summary>
    KeepBoth,
    Replace,
    Skip,
}

/// <param name="Written">How many files were written.</param>
/// <param name="Problems">Files that couldn't be written, with the reason.</param>
public sealed record FileExportResult(int Written, IReadOnlyList<string> Problems);

/// <summary>Writes a world's files with their real names to a folder on the computer (Spec 41 §3, §8). Names were checked when the tree was made, so none can lead out of that folder.</summary>
public static class WorldFileExport
{
    /// <param name="ids">What to export, with everything in it; null for everything that isn't deleted.</param>
    /// <param name="existing">Asked for each file that is already there, by its full path; folders are joined.</param>
    /// <param name="progress">Told the number of files done so far.</param>
    public static FileExportResult Export(FileTree files, IContentStore contents, IReadOnlyList<FileId>? ids, string folder,
        Func<string, ExistingFile>? existing = null, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var problems = new List<string>();
        var written = 0;
        folder = Path.GetFullPath(folder);
        foreach (var entry in ids is null ? files.Children(null) : ids.Select(id => files.Find(id)).OfType<FileEntry>())
            Write(entry, folder);
        return new FileExportResult(written, problems);

        void Write(FileEntry entry, string into)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = Path.Combine(into, entry.Name);
            try
            {
                if (entry.IsFolder)
                {
                    Directory.CreateDirectory(target);
                    foreach (var child in files.Children(entry.Id).OrderBy(e => e.Name, WorldPath.Comparer))
                        Write(child, target);
                    return;
                }
                Directory.CreateDirectory(into);
                if (Path.Exists(target))
                {
                    var choice = Directory.Exists(target) ? ExistingFile.KeepBoth : existing?.Invoke(target) ?? ExistingFile.KeepBoth;
                    if (choice == ExistingFile.Skip)
                        return;
                    if (choice == ExistingFile.KeepBoth)
                        target = Path.Combine(into, WorldPath.FreeName(entry.Name, n => Path.Exists(Path.Combine(into, n))));
                }
                WriteFile(entry.Content!.Value, target);
                written++;
                progress?.Report(written);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{files.PathOf(entry.Id)}: {ex.Message}");
            }
        }

        // Written beside its place first, so a failure never leaves half a file, nor loses the one it replaces.
        void WriteFile(ContentRef content, string target)
        {
            var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
            try
            {
                using (var from = contents.Open(content))
                using (var to = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    CopyTo(from, to, cancellationToken);
                File.Move(temp, target, overwrite: true);
            }
            finally
            {
                try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    internal static void CopyTo(Stream from, Stream to, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = from.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            to.Write(buffer, 0, read);
        }
    }
}
