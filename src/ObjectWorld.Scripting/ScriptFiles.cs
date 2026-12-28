using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;

namespace ObjectWorld.Scripting;

/// <summary>A file or folder of the world, as it was when it was asked for.</summary>
/// <param name="Type">The file type's ID, like <c>markdown</c>; <c>folder</c> for a folder, empty for an unknown type.</param>
public sealed record WorldFile(string Id, string Path, string Name, string Type, long Size, DateTimeOffset Modified, bool ReadOnly) : IFileItem
{
    /// <summary>Kept out of what two files are compared by.</summary>
    private readonly Source _source = new(null);

    internal WorldFile(WorldFileAccess files, string id, string path, string name, string type, long size, DateTimeOffset modified, bool readOnly)
        : this(id, path, name, type, size, modified, readOnly) => _source = new(new WorldFileItem(files, path));

    public bool IsFolder => Type == "folder";
    bool IFileItem.IsMounted => false;
    string IFileItem.Reference => Path;
    IReadOnlyList<IFileItem> IFileItem.List() => _source.Item?.List() ?? [];

    bool IFileItem.TryOpenRead([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Stream? stream)
    {
        stream = null;
        return _source.Item?.TryOpenRead(out stream) ?? false;
    }

    private sealed class Source(IFileItem? item)
    {
        public IFileItem? Item => item;
        public override bool Equals(object? obj) => obj is Source;
        public override int GetHashCode() => 0;
    }

    public override string ToString() => Path;
}

/// <summary>
/// The <c>Files</c> global (Spec 41 §9): the files kept in the world, by path. <c>Files.ReadText("/Notes/todo.md")</c>,
/// <c>Files.WriteText(path, text)</c>, <c>Files.List("/Notes", "*.md", recursive: true)</c>. They are never the files of the computer.
/// Writes need a trusted world; what is deleted goes to the recycle bin. In an app these are the files of the world the app is in, as far as
/// the App object's <c>filesAccess</c> allows; the app's own files are <c>App.Files</c>.
/// </summary>
public sealed class ScriptFiles(Func<WorldFileAccess?> access, Func<bool>? trusted = null)
{
    /// <summary>Files in a place that has none.</summary>
    public static readonly ScriptFiles None = new(() => null);

    private WorldFileAccess Access => access() ?? throw new InvalidOperationException("Files aren't available here.");

    private WorldFileAccess Writing() =>
        trusted is null || trusted() ? Access : throw new InvalidOperationException("Files can only be changed by scripts in a trusted world.");

    // ---- Finding ----

    private static FileEntry? Find(FileTree files, string path)
    {
        WorldPath.Split(path); // says what is wrong with a path that can't be one
        return files.At(path);
    }

    private static FileEntry Need(FileTree files, string path) => Find(files, path) ?? throw new WorldFileException($"There is no '{path}'.");

    private static FileEntry NeedFile(FileTree files, string path) =>
        Need(files, path) is { IsFolder: false } file ? file : throw new WorldFileException($"'{path}' is a folder.");

    private static FileId? NeedFolder(FileTree files, string path) =>
        path == WorldPath.Root ? null : Need(files, path) is { IsFolder: true } folder ? folder.Id : throw new WorldFileException($"'{path}' is not a folder.");

    private static WorldFile View(WorldFileAccess access, FileTree files, FileEntry entry) =>
        new(access, entry.Id.Value.ToString(), files.PathOf(entry.Id), entry.Name, entry.IsFolder ? "folder" : entry.TypeId ?? "", entry.Size, entry.Modified, entry.ReadOnly);

    private static (string Folder, string Name) Parts(string path)
    {
        var names = WorldPath.Split(path);
        if (names.Count == 0)
            throw new WorldFileException("The top folder can't be used here.");
        return (names.Count == 1 ? WorldPath.Root : "/" + string.Join('/', names.Take(names.Count - 1)), names[^1]);
    }

    /// <summary>True when there is a file or folder with this path.</summary>
    public bool Exists([WorldFilePath] string path) => path == WorldPath.Root || Find(Access.Files, path) is not null;

    /// <summary>The file or folder with this path; an error when there is none.</summary>
    public WorldFile Get([WorldFilePath] string path)
    {
        var access = Access;
        var files = access.Files;
        return View(access, files, Need(files, path));
    }

    /// <summary>The files and folders in a folder, by name. The pattern is for names: <c>*</c> and <c>?</c> stand for anything.</summary>
    public IReadOnlyList<WorldFile> List([WorldFilePath] string folder = "/", string pattern = "*", bool recursive = false)
    {
        var access = Access;
        var files = access.Files;
        var root = NeedFolder(files, folder);
        var matches = new Regex("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);
        var found = recursive ? root is { } id ? files.Subtree(id).Skip(1) : files.Children(null).SelectMany(e => files.Subtree(e.Id)) : files.Children(root);
        return [.. found.Where(e => matches.IsMatch(e.Name)).Select(e => View(access, files, e)).OrderBy(f => f.Path, WorldPath.Comparer)];
    }

    /// <summary>Files anywhere whose name matches, e.g. <c>Files.Find("*.csv")</c>.</summary>
    public IReadOnlyList<WorldFile> Find(string pattern) => [.. List("/", pattern, recursive: true).Where(f => !f.IsFolder)];

    // ---- Reading ----

    /// <summary>The contents as a stream; dispose it. Later changes to the file don't affect it.</summary>
    public Stream OpenRead([WorldFilePath] string path)
    {
        var space = Access;
        space.Flush(NeedFile(space.Files, path).Id);
        return space.Open(NeedFile(space.Files, path).Content!.Value);
    }

    public byte[] ReadBytes([WorldFilePath] string path)
    {
        using var stream = OpenRead(path);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>The text of a file in UTF-8 or UTF-16.</summary>
    public string ReadText([WorldFilePath] string path) =>
        TextFormat.TryRead(ReadBytes(path), out var text, out _) ? text : throw new WorldFileException($"'{path}' isn't text in UTF-8 or UTF-16.");

    /// <summary>The rows of a table file (<c>.owtable</c>) as column name → value.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> ReadTable([WorldFilePath] string path)
    {
        var table = Table(path);
        return [.. Enumerable.Range(0, table.Rows.Count).Select(r => ScriptDocs.DocTable.Row(table, r))];
    }

    private DocumentTable Table(string path) => TableFile.Read(ReadBytes(path), out var error) ?? throw new WorldFileException($"'{path}': {error}");

    // ---- Writing ----

    private static void Check(Core.Commands.CommandResult result, string path)
    {
        if (!result.Succeeded)
            throw new WorldFileException($"'{path}': {result.Error}");
    }

    private static DateTimeOffset Now => TimeProvider.System.GetUtcNow();

    /// <summary>Makes the file, or replaces its contents. Its folder must exist.</summary>
    public void WriteBytes([WorldFilePath] string path, byte[] bytes) => Write(path, new MemoryStream(bytes ?? throw new ArgumentNullException(nameof(bytes)), writable: false), default);

    private void Write(string path, Stream contents, CancellationToken cancellationToken)
    {
        var space = Writing();
        var (folder, name) = Parts(path);
        var parent = NeedFolder(space.Files, folder);
        if (space.Files.Child(parent, name) is { IsFolder: true })
            throw new WorldFileException($"'{path}' is a folder.");
        Core.Files.ContentRef stored;
        try { stored = space.Store(contents, cancellationToken); }
        catch (IOException ex) { throw new WorldFileException($"'{path}' couldn't be written: {ex.Message}"); }
        Check(space.Files.Child(parent, name) is { } file
            ? space.Run(new WriteFileCommand(file.Id, stored, Now))
            : space.Run(new CreateFileCommand(parent, name, stored, space.TypeOf(name), Now)), path);
    }

    /// <summary>Makes a text file, or replaces its text. A file that is there keeps its encoding; a new one is UTF-8.</summary>
    public void WriteText([WorldFilePath] string path, string text)
    {
        var space = Writing();
        var format = TextFormat.Utf8;
        if (Find(space.Files, path) is { IsFolder: false, Size: > 0 and <= ContentStoreExtensions.MaxWholeRead } old && TextFormat.TryRead(ReadBytes(path), out _, out var had))
            format = had;
        WriteBytes(path, format.GetBytes(text ?? ""));
    }

    /// <summary>Adds text at the end; makes the file when there is none.</summary>
    public void AppendText([WorldFilePath] string path, string text) => WriteText(path, Exists(path) ? ReadText(path) + text : text);

    /// <summary>
    /// Replaces the rows of a table file: <c>Files.WriteTable("/Orders.owtable", new[] { new { name = "x", qty = 2 } })</c>. A table that is
    /// there keeps its columns; a new one gets them from the first row.
    /// </summary>
    public void WriteTable([WorldFilePath] string path, IEnumerable<object> rows)
    {
        var records = rows.Select(ScriptStateRecords.Fields).ToList();
        var table = Exists(path) ? Table(path) : DocumentTable.Create((records.FirstOrDefault() ?? []).Select(f => new DocumentColumn(f.Key, f.Value switch
        {
            bool => DocumentColumnType.Bool,
            DateOnly or DateTime or DateTimeOffset => DocumentColumnType.Date,
            sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal => DocumentColumnType.Number,
            _ => DocumentColumnType.Text,
        }, DocumentColumn.NoChoices)));
        table.Rows.Clear();
        foreach (var record in records)
            if (table.Add(record) is { } problem)
                throw new WorldFileException($"'{path}': {problem}");
        WriteBytes(path, TableFile.Write(table));
    }

    /// <summary>Makes a folder, and those above it that are missing. One that is there is left as it is.</summary>
    public void CreateFolder([WorldFilePath] string path)
    {
        var space = Writing();
        var at = "";
        foreach (var name in WorldPath.Split(path))
        {
            var parent = NeedFolder(space.Files, at.Length == 0 ? WorldPath.Root : at);
            at = $"{at}/{name}";
            var there = space.Files.Child(parent, name);
            if (there is { IsFolder: false })
                throw new WorldFileException($"'{at}' is a file.");
            if (there is null)
                Check(space.Run(new CreateFolderCommand(parent, name, Now)), at);
        }
    }

    /// <summary>Moves a file or folder to a new path; nothing there may have that path yet.</summary>
    public void Move([WorldFilePath] string from, [WorldFilePath] string to)
    {
        var space = Writing();
        var entry = Need(space.Files, from);
        var (folder, name) = Parts(to);
        Check(space.Run(new MoveFileCommand(entry.Id, NeedFolder(space.Files, folder), Now, name)), from);
        if (!entry.IsFolder && WorldPath.ExtensionOf(entry.Name) != WorldPath.ExtensionOf(name))
            Check(space.Run(new RenameFileCommand(entry.Id, name, space.TypeOf(name), Now)), to);
    }

    /// <summary>Gives a file or folder a new name in the same folder.</summary>
    public void Rename([WorldFilePath] string path, string name)
    {
        var space = Writing();
        var entry = Need(space.Files, path);
        var type = WorldPath.ExtensionOf(entry.Name) == WorldPath.ExtensionOf(name) ? entry.TypeId : space.TypeOf(name);
        Check(space.Run(new RenameFileCommand(entry.Id, name, type, Now)), path);
    }

    /// <summary>Copies a file, or a folder with everything in it.</summary>
    public void Copy([WorldFilePath] string from, [WorldFilePath] string to)
    {
        var space = Writing();
        var (folder, name) = Parts(to);
        Check(space.Run(new CopyFileCommand(Need(space.Files, from).Id, NeedFolder(space.Files, folder), name, Now)), from);
    }

    /// <summary>Moves a file or folder to the recycle bin.</summary>
    public void Delete([WorldFilePath] string path)
    {
        var space = Writing();
        Check(space.Run(new DeleteFileCommand(Need(space.Files, path).Id, Now)), path);
    }

    // ---- In the background ----

    public Task<string> ReadTextAsync([WorldFilePath] string path, CancellationToken cancellationToken = default) => Task.Run(() => ReadText(path), cancellationToken);
    public Task<byte[]> ReadBytesAsync([WorldFilePath] string path, CancellationToken cancellationToken = default) => Task.Run(() => ReadBytes(path), cancellationToken);
    public Task WriteTextAsync([WorldFilePath] string path, string text, CancellationToken cancellationToken = default) => Task.Run(() => WriteText(path, text), cancellationToken);

    public Task WriteBytesAsync([WorldFilePath] string path, byte[] bytes, CancellationToken cancellationToken = default) =>
        Task.Run(() => Write(path, new MemoryStream(bytes, writable: false), cancellationToken), cancellationToken);

    /// <summary>Makes a file, or replaces it, with everything a stream has. Cancelled, the file stays as it was.</summary>
    public Task WriteAsync([WorldFilePath] string path, Stream contents, CancellationToken cancellationToken = default) => Task.Run(() => Write(path, contents, cancellationToken), cancellationToken);
}
