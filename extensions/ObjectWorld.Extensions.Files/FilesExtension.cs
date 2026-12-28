using System.Diagnostics;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Extensibility.Data;
using static ObjectWorld.Core.Schema.PropertyDefinition;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Files.FilesExtension))]

namespace ObjectWorld.Extensions.Files;

/// <summary>
/// Read-only local files and folders (spec 7). Nothing here writes, deletes or moves anything, and
/// nothing touches the disk until the world is trusted.
/// </summary>
public sealed class FilesExtension : IObjectWorldExtension
{
    public const string Category = "Computer files";

    /// <summary>Runs when a watched file or folder changes; <c>Event.Data</c> is <c>{ path, change }</c>.</summary>
    public const string ChangedSlot = "Changed";

    public static ObjectTypeDefinition File { get; } = new("files.file", "File", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("path", ValueKind.String, WorldValue.Of(""), validator: FilePaths.Validator)
            {
                PathHint = PathHint.File,
                Description = @"A full path, e.g. C:\Data\orders.csv. Variables such as %USERPROFILE% are expanded when it's read.",
            },
            new PropertyDefinition("encoding", ValueKind.String, WorldValue.Of("utf-8"), validator: OneOf("utf-8", "utf-16", "latin1", "ascii"))
            {
                Description = "Used when the file has no byte-order mark.",
            },
            new PropertyDefinition("watch", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Watch the file and run Changed when it changes (trusted worlds only).",
            },
            new PropertyDefinition("format", ValueKind.String, WorldValue.Of("auto"), validator: OneOf("auto", "csv", "json", "text"))
            {
                Description = "How the file is read as a table: csv, json or text (one line per row); auto goes by its extension.",
            },
            new PropertyDefinition("delimiter", ValueKind.String, WorldValue.Of(","), validator: FileTables.ValidateDelimiter)
            {
                Description = "CSV field separator: a character such as , or ;, tab, or auto to pick comma, semicolon or tab.",
            },
            new PropertyDefinition("hasHeader", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "The CSV's first row holds the column names; otherwise they are column1, column2, ….",
            },
            .. DataSources.AutoRefreshProperties,
            new PropertyDefinition("status", ValueKind.String, WorldValue.Of("Not read yet."), persisted: false) { Description = "What happened on the last read, in words; not saved." },
            new PropertyDefinition("exists", ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether the file existed at the last read; not saved." },
            new PropertyDefinition("size", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Size in bytes at the last read; not saved." },
            new PropertyDefinition("modified", ValueKind.DateTime, WorldValue.Null, allowNull: true, persisted: false) { Description = "When the file was last changed, at the last read; not saved." },
        ],
        [ChangedSlot])
    {
        Category = Category,
        Icon = "Document",
        Capabilities = [DataSources.Capability],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(File)
            .WithHandle((world, id) => new FileObject(world, id))
            .WithRuntime(context => new FileRuntime(context))
            .WithAction<FileObject>("refresh", "Refresh", (file, _) => Task.FromResult<object?>(file.Refresh().Message))
            .WithAction<FileObject>("show", "Open in Explorer", (file, _) => Task.FromResult<object?>(file.Runtime.ShowInExplorer()));
        builder.AddType(FolderType.Definition)
            .WithHandle((world, id) => new FolderObject(world, id))
            .WithRuntime(context => new FolderRuntime(context))
            .WithAction<FolderObject>("refresh", "Refresh", async (folder, ct) => (await folder.RunAsync(ct)).ToString())
            .WithAction<FolderObject>("show", "Open in Explorer", (folder, _) => Task.FromResult<object?>(folder.Runtime.ShowInExplorer()));
        builder.AddScriptImport("ObjectWorld.Extensions.Files");
        builder.AddHelpResources(typeof(FilesExtension).Assembly);
    }
}

/// <summary>What the file system last said about a file's path; <see cref="Message"/> is the inspector's status line.</summary>
public sealed record FileStatus(bool Exists, long Size, DateTime? ModifiedUtc, string Message);

/// <summary>A local file, read-only. Every member that touches the disk throws until the world is trusted.</summary>
public sealed class FileObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    internal FileRuntime Runtime => World.GetRuntime<FileRuntime>(Id);

    /// <summary>The path with environment variables expanded.</summary>
    public string Path => FilePaths.Expand(GetString("path"));

    /// <summary>The file's name, e.g. "orders.csv". (<c>Name</c> is the object's own name.)</summary>
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>Including the dot, e.g. ".csv"; empty if none.</summary>
    public string Extension => System.IO.Path.GetExtension(Path);

    /// <summary>Whether the file is there now. (<c>Exists</c> says whether this object is still in the world.)</summary>
    public bool FileExists => Refresh().Exists;
    /// <summary>Size in bytes now, or 0 if the file doesn't exist.</summary>
    public long Size => Refresh().Size;

    /// <summary>When the file was last written (UTC), or null if it doesn't exist.</summary>
    public DateTime? Modified => Refresh().ModifiedUtc;

    /// <summary>Checks the file again and updates its status properties.</summary>
    public FileStatus Refresh() => Runtime.RefreshStatus(throwIfUntrusted: true);

    /// <summary>Reads the whole file as text, decoded by its byte-order mark or the encoding property.</summary>
    public string ReadText() => Runtime.ReadText();
    /// <summary>Reads the file as lines of text.</summary>
    public IReadOnlyList<string> ReadLines() => FileReading.Lines(ReadText());
    /// <summary>Reads the whole file as bytes.</summary>
    public byte[] ReadBytes() => Runtime.ReadBytes();

    /// <summary>Reads the whole file as text without blocking the script thread.</summary>
    public Task<string> ReadTextAsync(CancellationToken cancellationToken = default) => Runtime.ReadTextAsync(cancellationToken);
    /// <summary>Reads the file as lines of text without blocking the script thread.</summary>
    public async Task<IReadOnlyList<string>> ReadLinesAsync(CancellationToken cancellationToken = default) => FileReading.Lines(await ReadTextAsync(cancellationToken));
    /// <summary>Reads the whole file as bytes without blocking the script thread.</summary>
    public Task<byte[]> ReadBytesAsync(CancellationToken cancellationToken = default) => Runtime.ReadBytesAsync(cancellationToken);

    /// <summary>Reads the file as a table (by <c>format</c>) and publishes it, as Refresh does for a bound grid.</summary>
    public Task<DataResult> RunAsync(CancellationToken cancellationToken = default) => Runtime.RunAsync(cancellationToken);

    /// <summary>The last published table, or null before the first run.</summary>
    public DataResult? Result => Runtime.Current;
}

/// <summary>
/// Runtime of a File: checks the path (on Refresh, when the path changes and when the world becomes
/// trusted) and reads it on request. It never touches the disk while the world is untrusted.
/// </summary>
public sealed class FileRuntime : DataSourceRuntime, IRefreshable
{
    private readonly WatchController _watch;

    public FileRuntime(ObjectRuntimeContext context) : base(context)
    {
        _watch = new WatchController(context, WatchTarget, OnWatchedChange, ReportStatus);
        context.Services.TrustChanged += OnTrustChanged;
        _watch.UpdateInBackground();
    }

    /// <summary>Whether a file-system watcher is running for this file; for tests.</summary>
    public bool IsWatching => _watch.IsWatching;

    private (string, string?, bool)? WatchTarget()
    {
        var path = ExpandedPath;
        return Path.IsPathFullyQualified(path) && Path.GetDirectoryName(path) is { } folder && Path.GetFileName(path) is { Length: > 0 } name
            ? (folder, name, false)
            : null;
    }

    // On a timer thread, after the debounce.
    private async void OnWatchedChange(string path, string change)
    {
        try
        {
            if (Current is not null)
                await RunAsync(Context.WorldClosing).ConfigureAwait(false);
            else
                RefreshStatus();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { } // the status line says what went wrong
        catch (OperationCanceledException) { return; }
        if (!Context.World.IsClosed)
            Context.Events.Raise(Context.Id, FilesExtension.ChangedSlot, WorldValue.FromObject(new Dictionary<string, object?> { ["path"] = path, ["change"] = change }));
    }

    private void ReportStatus(string message)
    {
        try
        {
            Context.World.Invoke(new Core.Commands.SetPropertyCommand(Context.Id, "status", WorldValue.Of(message)));
        }
        catch (WorldException) { }
    }

    private ObjectSnapshot Snapshot => Context.World.GetSnapshot(Context.Id);

    internal string ExpandedPath => FilePaths.Expand(Snapshot.GetProperty("path").AsString());

    private void EnsureTrusted()
    {
        if (!Context.Services.IsTrusted)
            throw new InvalidOperationException(FilePaths.NotTrusted);
    }

    /// <summary>The expanded path, checked: trusted, set, and full.</summary>
    private string ReadablePath()
    {
        EnsureTrusted();
        var raw = Snapshot.GetProperty("path").AsString();
        if (raw.Trim().Length == 0)
            throw new InvalidOperationException("This file has no path. Set its 'path' property.");
        var path = FilePaths.Expand(raw);
        if (FilePaths.Validate(path) is { } error || !Path.IsPathFullyQualified(path))
            throw new InvalidOperationException(FilePaths.Validate(path) ?? $"{path} isn't a full path; is an environment variable missing?");
        return path;
    }

    public FileStatus RefreshStatus(bool throwIfUntrusted = false)
    {
        if (!Context.Services.IsTrusted)
        {
            if (throwIfUntrusted)
                throw new InvalidOperationException(FilePaths.NotTrusted);
            return PublishStatus(new FileStatus(false, 0, null, FilePaths.NotTrusted));
        }
        FileStatus status;
        try
        {
            var path = ReadablePath();
            var info = new FileInfo(path);
            status = info.Exists
                ? new FileStatus(true, info.Length, info.LastWriteTimeUtc, $"{FilePaths.Size(info.Length)}, modified {info.LastWriteTimeUtc:yyyy-MM-dd HH:mm} UTC")
                : new FileStatus(false, 0, null, Directory.Exists(path) ? "That's a folder, not a file." : "Not found.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            status = new FileStatus(false, 0, null, ex.Message);
        }
        return PublishStatus(status);
    }

    private FileStatus PublishStatus(FileStatus status)
    {
        if (Context.World.IsClosed)
            return status;
        try
        {
            Context.World.Invoke(new Core.Commands.SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["status"] = WorldValue.Of(status.Message),
                ["exists"] = WorldValue.Of(status.Exists),
                ["size"] = WorldValue.Of(status.Size),
                ["modified"] = status.ModifiedUtc is { } at ? WorldValue.Of(new DateTimeOffset(at, TimeSpan.Zero)) : WorldValue.Null,
            }));
        }
        catch (WorldException) { } // the object was deleted or the world closed meanwhile
        return status;
    }

    private System.Text.Encoding Encoding => FilePaths.EncodingFor(Snapshot.GetProperty("encoding").AsString());

    public byte[] ReadBytes() => FileReading.ReadBytes(ReadablePath());

    public Task<byte[]> ReadBytesAsync(CancellationToken cancellationToken) =>
        FileReading.ReadBytesAsync(ReadablePath(), CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing).Token);

    public string ReadText() => FileReading.Decode(ReadBytes(), Encoding);

    public async Task<string> ReadTextAsync(CancellationToken cancellationToken) =>
        FileReading.Decode(await ReadBytesAsync(cancellationToken).ConfigureAwait(false), Encoding);

    /// <summary>The inspector's Open in Explorer: only ever from the user's click, never from a script.</summary>
    internal string ShowInExplorer()
    {
        var path = ReadablePath();
        if (System.IO.File.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false });
        else
            return $"{path} doesn't exist, and neither does its folder.";
        return $"Showing {path} in Explorer.";
    }

    Task IRefreshable.RefreshAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    /// <summary>Reads the file, turns it into a table by its format, publishes it and updates the status.</summary>
    public async Task<DataResult> RunAsync(CancellationToken cancellationToken)
    {
        var snapshot = Snapshot;
        try
        {
            var path = ReadablePath();
            var text = await ReadTextAsync(cancellationToken).ConfigureAwait(false);
            var format = FileTables.ResolveFormat(snapshot.GetProperty("format").AsString(), path);
            var delimiter = snapshot.GetProperty("delimiter").AsString();
            if (format == "csv" && delimiter == "," && Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase))
                delimiter = "tab";
            var table = await Task.Run(() => FileTables.ToTable(text, format, delimiter, snapshot.GetProperty("hasHeader").AsBool(), Context.Services.Time.GetUtcNow()), cancellationToken)
                .ConfigureAwait(false);
            Publish(table);
            var status = RefreshStatus();
            var rows = $"{table.RowCount:N0} row{(table.RowCount == 1 ? "" : "s")} ({format})";
            PublishStatus(status with { Message = table.Truncated ? $"{rows}; stopped at {FileTables.MaxRows:N0}. {status.Message}" : $"{rows}. {status.Message}" });
            return table;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !Context.World.IsClosed)
        {
            var status = RefreshStatus(); // untrusted: says so without touching the disk
            if (status.Exists)
                PublishStatus(status with { Message = $"Could not read it as a table: {ex.Message}" });
            throw;
        }
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Contains("path"))
            RefreshInBackground();
        if (keys.Contains("path") || keys.Contains("watch"))
            _watch.UpdateInBackground();
    }

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        RefreshInBackground();
        _watch.UpdateInBackground();
    }

    // Off the world dispatcher: a slow network path must not stall the UI.
    private void RefreshInBackground() => _ = Task.Run(() =>
    {
        try
        {
            if (!Context.World.IsClosed)
                RefreshStatus();
        }
        catch (Exception ex) when (ex is WorldException or ObjectDisposedException) { }
    });

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        _watch.Dispose();
        return ValueTask.CompletedTask;
    }
}
