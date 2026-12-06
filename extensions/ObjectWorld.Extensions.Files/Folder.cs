using System.Diagnostics;
using System.Text;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using static ObjectWorld.Core.Schema.PropertyDefinition;

namespace ObjectWorld.Extensions.Files;

public static class FolderType
{
    public static ObjectTypeDefinition Definition { get; } = new("files.folder", "Folder", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("path", ValueKind.String, WorldValue.Of(""), validator: FilePaths.Validator)
            {
                PathHint = PathHint.Folder,
                Description = @"A full path, e.g. %USERPROFILE%\Pictures. Variables are expanded when it's listed.",
            },
            new PropertyDefinition("pattern", ValueKind.String, WorldValue.Of("*"), validator: MaxLength(500))
            {
                Description = "Which files to list; several patterns separated by ;, e.g. *.png;*.jpg.",
            },
            new PropertyDefinition("recursive", ValueKind.Bool, WorldValue.Of(false)) { Description = "Include files in subfolders." },
            new PropertyDefinition("includeFolders", ValueKind.Bool, WorldValue.Of(false)) { Description = "List folders as rows too." },
            new PropertyDefinition("maxItems", ValueKind.Int, WorldValue.Of((long)FolderListing.DefaultMaxItems), validator: Range(1, FolderListing.MaxItemsLimit))
            {
                Description = "The listing stops here and says so.",
            },
            new PropertyDefinition("watch", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Watch the folder, list it again and run Changed when something changes (trusted worlds only).",
            },
            .. DataSources.AutoRefreshProperties,
            new PropertyDefinition("status", ValueKind.String, WorldValue.Of("Not listed yet."), persisted: false) { Description = "What happened on the last listing, in words; not saved." },
            new PropertyDefinition("exists", ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether the folder existed at the last listing; not saved." },
            new PropertyDefinition("itemCount", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Files in the last listing; not saved." },
        ],
        [FilesExtension.ChangedSlot])
    {
        Category = FilesExtension.Category,
        Icon = "FolderOpen",
        Capabilities = [DataSources.Capability],
    };
}

/// <summary>
/// A file reached through a folder (<see cref="FolderObject.File"/>): the same read methods as
/// <see cref="FileObject"/>, and the same trust check before touching the disk.
/// </summary>
public sealed class FolderFile
{
    private readonly Func<bool> _trusted;
    private readonly Encoding _encoding;

    internal FolderFile(string path, Func<bool> trusted, Encoding encoding)
    {
        Path = path;
        _trusted = trusted;
        _encoding = encoding;
    }

    public string Path { get; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Extension => System.IO.Path.GetExtension(Path);

    private string Checked()
    {
        if (!_trusted())
            throw new InvalidOperationException(FilePaths.NotTrusted);
        return Path;
    }

    public bool FileExists => System.IO.File.Exists(Checked());
    public long Size => new FileInfo(Checked()).Length;
    public DateTime? Modified => System.IO.File.Exists(Checked()) ? System.IO.File.GetLastWriteTimeUtc(Path) : null;

    public byte[] ReadBytes() => FileReading.ReadBytes(Checked());
    public string ReadText() => FileReading.Decode(ReadBytes(), _encoding);
    public IReadOnlyList<string> ReadLines() => FileReading.Lines(ReadText());

    public Task<byte[]> ReadBytesAsync(CancellationToken cancellationToken = default) => FileReading.ReadBytesAsync(Checked(), cancellationToken);
    public async Task<string> ReadTextAsync(CancellationToken cancellationToken = default) => FileReading.Decode(await ReadBytesAsync(cancellationToken), _encoding);
    public async Task<IReadOnlyList<string>> ReadLinesAsync(CancellationToken cancellationToken = default) => FileReading.Lines(await ReadTextAsync(cancellationToken));

    public override string ToString() => Path;
}

/// <summary>A local folder, read-only. Every member that touches the disk throws until the world is trusted.</summary>
public sealed class FolderObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    internal FolderRuntime Runtime => World.GetRuntime<FolderRuntime>(Id);

    /// <summary>The path with environment variables expanded.</summary>
    public string Path => FilePaths.Expand(GetString("path"));

    /// <summary>Whether the folder is there now. (<c>Exists</c> says whether this object is still in the world.)</summary>
    public bool FolderExists => Directory.Exists(Runtime.ReadablePath());

    /// <summary>Files matching <paramref name="pattern"/> (default: the object's own), up to its maxItems.</summary>
    public IReadOnlyList<FileEntry> Files(string? pattern = null, bool? recursive = null) =>
        Runtime.List(pattern ?? GetString("pattern"), recursive ?? GetBool("recursive"), includeFolders: false).Entries;

    /// <summary>The folder's immediate subfolders.</summary>
    public IReadOnlyList<FileEntry> Folders() =>
        [.. Runtime.List("*", recursive: false, includeFolders: true).Entries.Where(e => e.IsFolder)];

    /// <summary>A file in this folder (or below it) by relative name; reads it as UTF-8 unless it has a byte-order mark.</summary>
    public FolderFile File(string name) => Runtime.FileIn(name);

    /// <summary>Lists the folder and publishes the table, as the Refresh action does.</summary>
    public Task<DataResult> RunAsync(CancellationToken cancellationToken = default) => Runtime.RunAsync(cancellationToken);

    /// <summary>The last published listing, or null before the first run.</summary>
    public DataResult? Result => Runtime.Current;
}

/// <summary>Runtime of a Folder: lists it on request (or on auto-refresh) and publishes the listing as a table.</summary>
public sealed class FolderRuntime : DataSourceRuntime, IRefreshable
{
    private readonly WatchController _watch;

    public FolderRuntime(ObjectRuntimeContext context) : base(context)
    {
        _watch = new WatchController(context, WatchTarget, OnWatchedChange, message => SetStatusText(message));
        context.Services.TrustChanged += OnTrustChanged;
        _watch.UpdateInBackground();
    }

    /// <summary>Whether a file-system watcher is running for this folder; for tests.</summary>
    public bool IsWatching => _watch.IsWatching;

    private (string, string?, bool)? WatchTarget()
    {
        var snapshot = Snapshot;
        var path = FilePaths.Expand(snapshot.GetProperty("path").AsString());
        return System.IO.Path.IsPathFullyQualified(path) ? (path, null, snapshot.GetProperty("recursive").AsBool()) : null;
    }

    // On a timer thread, after the debounce: list again (re-publish), then run Changed.
    private async void OnWatchedChange(string path, string change)
    {
        try
        {
            await RunAsync(Context.WorldClosing).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception) { } // the status line says what went wrong
        if (!Context.World.IsClosed)
            Context.Events.Raise(Context.Id, FilesExtension.ChangedSlot, WorldValue.FromObject(new Dictionary<string, object?> { ["path"] = path, ["change"] = change }));
    }

    private void OnTrustChanged(object? sender, EventArgs e) => _watch.UpdateInBackground();

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Contains("path") || keys.Contains("watch") || keys.Contains("recursive"))
            _watch.UpdateInBackground();
    }

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        _watch.Dispose();
        return ValueTask.CompletedTask;
    }

    private void SetStatusText(string message)
    {
        try
        {
            Context.World.Invoke(new SetPropertyCommand(Context.Id, "status", WorldValue.Of(message)));
        }
        catch (WorldException) { }
    }

    private ObjectSnapshot Snapshot => Context.World.GetSnapshot(Context.Id);

    internal string ReadablePath()
    {
        if (!Context.Services.IsTrusted)
            throw new InvalidOperationException(FilePaths.NotTrusted);
        var raw = Snapshot.GetProperty("path").AsString();
        if (raw.Trim().Length == 0)
            throw new InvalidOperationException("This folder has no path. Set its 'path' property.");
        var path = FilePaths.Expand(raw);
        if (!System.IO.Path.IsPathFullyQualified(path))
            throw new InvalidOperationException(FilePaths.Validate(path) ?? $"{path} isn't a full path; is an environment variable missing?");
        return path;
    }

    internal FolderListingResult List(string pattern, bool recursive, bool includeFolders)
    {
        var path = ReadablePath();
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"{path} doesn't exist.");
        return FolderListing.List(path, pattern, recursive, includeFolders, (int)Snapshot.GetProperty("maxItems").AsInt(), Context.WorldClosing);
    }

    internal FolderFile FileIn(string name)
    {
        var root = ReadablePath();
        if (string.IsNullOrWhiteSpace(name) || System.IO.Path.IsPathRooted(name))
            throw new ArgumentException("Give a file name relative to the folder, e.g. \"photo.jpg\" or \"2026\\photo.jpg\".", nameof(name));
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, name));
        var prefix = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root)) + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{name} is outside the folder.", nameof(name));
        return new FolderFile(full, () => Context.Services.IsTrusted, new UTF8Encoding(false));
    }

    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    public async Task<DataResult> RunAsync(CancellationToken cancellationToken)
    {
        var snapshot = Snapshot;
        try
        {
            var result = await Task.Run(() =>
            {
                var listing = List(snapshot.GetProperty("pattern").AsString(), snapshot.GetProperty("recursive").AsBool(), snapshot.GetProperty("includeFolders").AsBool());
                return FolderListing.ToTable(listing, Context.Services.Time.GetUtcNow());
            }, cancellationToken).ConfigureAwait(false);
            Publish(result);
            var count = $"{result.RowCount:N0} item{(result.RowCount == 1 ? "" : "s")}";
            SetStatus(result.Truncated ? $"{count}; stopped at maxItems." : $"{count}.", exists: true, result.RowCount);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.World.IsClosed)
        {
            var trusted = Context.Services.IsTrusted;
            SetStatus(ex is DirectoryNotFoundException ? "Not found." : ex.Message, exists: false, 0);
            if (trusted && ex is DirectoryNotFoundException)
                Publish(FolderListing.ToTable(new FolderListingResult([], false), Context.Services.Time.GetUtcNow()));
            throw;
        }
    }

    private void SetStatus(string status, bool exists, int count)
    {
        try
        {
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["status"] = WorldValue.Of(status),
                ["exists"] = WorldValue.Of(exists),
                ["itemCount"] = WorldValue.Of((long)count),
            }));
        }
        catch (WorldException) { }
    }

    /// <summary>The inspector's Open in Explorer: only ever from the user's click, never from a script.</summary>
    internal string ShowInExplorer()
    {
        var path = ReadablePath();
        if (!Directory.Exists(path))
            return $"{path} doesn't exist.";
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
        return $"Showing {path} in Explorer.";
    }
}
