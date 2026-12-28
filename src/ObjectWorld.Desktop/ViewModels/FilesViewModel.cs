using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

public enum FileSort
{
    Name,
    Type,
    Size,
    Modified,
}

/// <summary>What the Files pane remembers for a world, in its state (Spec 41 §8).</summary>
public sealed record FilesViewState(string Folder = "/", bool Icons = false, FileSort Sort = FileSort.Name, bool Descending = false, double TreeWidth = 0);

/// <summary>One row of the list.</summary>
public sealed record FileRow(FileEntry Entry, string TypeName, string Where)
{
    public string Name => Entry.Name;
    public string Size => Entry.IsFolder ? "" : WorldFileLimits.Describe(Entry.Size);
    public string Modified => Entry.Modified.ToLocalTime().ToString("g");
    public override string ToString() => $"{Name}, {TypeName}";
}

/// <summary>A folder of the tree; <paramref name="Id"/> is null for the top.</summary>
public sealed record FolderNode(FileId? Id, string Name, IReadOnlyList<FolderNode> Folders)
{
    public override string ToString() => Name;
}

/// <summary>What the files view needs from where it is shown: the pane, or a File browser control.</summary>
/// <param name="Run">Runs a command, with undo where there is any.</param>
/// <param name="Group">Makes the commands until it is disposed one undo step.</param>
/// <param name="Report">Shows a problem.</param>
public sealed record FilesHost(WorldRuntime World, Func<WorldCommand, CommandResult> Run, Func<string, IDisposable?> Group, Action<string> Report);

/// <summary>
/// The world's files as folders, a list and actions (Spec 41 §8). The Files pane and the File browser control share it. The list is
/// made when it is asked for, so many changes in a row cost nothing until something shows them.
/// </summary>
public sealed class FilesViewModel : ObservableObject, IDisposable
{
    private readonly FileTypeCatalog _types;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly List<FileId?> _back = [];
    private readonly List<FileId?> _forward = [];
    private FilesHost _host;
    private IReadOnlyList<FileRow>? _rows;
    private FileId? _folder;
    private (IReadOnlyList<FileId> Ids, bool Cut) _clipboard = ([], false);
    private string _search = "";
    private bool _bin;

    public FilesViewModel(FilesHost host, FileTypeCatalog types, IDialogService dialogs, TimeProvider? time = null)
    {
        _host = host;
        _types = types;
        _dialogs = dialogs;
        _time = time ?? TimeProvider.System;
        _host.World.Changed += OnWorldChanged;
    }

    /// <summary>The highest folder that is shown; null for all of the world's files.</summary>
    public FileId? Root { get; private set; }

    /// <summary>False shows the files only.</summary>
    public bool AllowEdit { get; set; } = true;

    /// <summary>File extensions to show; empty for all. Folders are always shown.</summary>
    public IReadOnlyList<string> Extensions { get; private set; } = [];

    public WorldRuntime World => _host.World;
    public FileTree Files => _host.World.Files;
    public FileTypeCatalog Types => _types;

    /// <summary>Something shown here may be different.</summary>
    public event EventHandler? Changed;

    /// <summary>The user wants to open a file, as the type with this ID when they chose one.</summary>
    public event Action<FileId, string?>? OpenRequested;

    public event EventHandler? SelectionChanged;

    /// <summary>Another world was opened.</summary>
    public void SetHost(FilesHost host, FilesViewState? state = null)
    {
        _host.World.Changed -= OnWorldChanged;
        _host = host;
        _host.World.Changed += OnWorldChanged;
        _back.Clear();
        _forward.Clear();
        _clipboard = ([], false);
        (_search, _bin, Root, Selection) = ("", false, null, []);
        Restore(state ?? new FilesViewState());
    }

    public FilesViewState State => new(PathText, Icons, Sort, Descending, TreeWidth);

    public void Restore(FilesViewState state)
    {
        (Icons, Sort, Descending, TreeWidth) = (state.Icons, state.Sort, state.Descending, state.TreeWidth);
        _folder = Find(state.Folder) is { IsFolder: true } folder ? folder.Id : Root;
        Refresh();
    }

    /// <summary>Limits the view to a folder and, when any are given, to file extensions.</summary>
    public void Limit(FileId? root, IReadOnlyList<string> extensions)
    {
        if (root == Root && extensions.SequenceEqual(Extensions))
            return;
        (Root, Extensions) = (root, [.. extensions]);
        if (!Inside(_folder))
            _folder = root;
        _back.Clear();
        _forward.Clear();
        Refresh();
    }

    private bool Inside(FileId? id)
    {
        if (Root is null)
            return true;
        for (var up = id; up is { } u; up = Files.Find(u)?.ParentId)
            if (u == Root)
                return true;
        return false;
    }

    private FileEntry? Find(string path)
    {
        try { return path == WorldPath.Root ? null : Files.At(path) is { } found && Inside(found.Id) ? found : null; }
        catch (WorldFileException) { return null; }
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.FilesChanged)
            Refresh();
    }

    private void Refresh()
    {
        _rows = null;
        // The folder shown, or the one it is in, was deleted: go to the nearest that is left.
        while (_folder is { } id && id != Root && (Files.Find(id) is not { } entry || entry.DeletedAt is not null || Files.IsDeleted(id)))
            _folder = Files.Find(id) is { } gone && Inside(gone.ParentId) ? gone.ParentId : Root;
        Selection = [.. Selection.Where(id => Files.Find(id) is not null)];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---- Where ----

    public FileId? Folder => _folder;
    public string PathText => _folder is { } id && Files.Find(id) is not null ? Files.PathOf(id) : WorldPath.Root;
    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;
    public bool CanGoUp => _folder != Root || ShowsRecycleBin;
    public double TreeWidth { get; set; }

    public void GoTo(FileId? folder)
    {
        if (folder == _folder && !_bin && _search.Length == 0)
            return;
        if (!Inside(folder) || folder is { } id && Files.Find(id) is not { IsFolder: true })
            return;
        _back.Add(_folder);
        _forward.Clear();
        Show(folder);
    }

    private void Show(FileId? folder)
    {
        (_folder, _bin, _search, Selection) = (folder, false, "", []);
        Refresh();
    }

    /// <summary>Goes to a path typed in the path bar: a folder, or the folder of a file, which is then selected.</summary>
    public bool GoTo(string path)
    {
        path = path.Trim() is var p && p.StartsWith('/') ? p : "/" + p;
        if (path == WorldPath.Root)
        {
            GoTo(Root);
            return true;
        }
        if (Find(path) is not { } found)
        {
            _host.Report($"There is no '{path}' here.");
            return false;
        }
        GoTo(found.IsFolder ? found.Id : found.ParentId);
        if (!found.IsFolder)
            Select([found.Id]);
        return true;
    }

    public void Back() => Step(_back, _forward);
    public void Forward() => Step(_forward, _back);

    private void Step(List<FileId?> from, List<FileId?> to)
    {
        while (from.Count > 0)
        {
            var next = from[^1];
            from.RemoveAt(from.Count - 1);
            if (next is { } id && (Files.Find(id) is null || Files.IsDeleted(id)))
                continue;
            to.Add(_folder);
            Show(next);
            return;
        }
    }

    public void Up()
    {
        if (_bin)
            Show(_folder);
        else if (_folder is { } id && id != Root)
            GoTo(Files.Find(id)?.ParentId);
    }

    public FolderNode Tree() => Node(Root, Root is { } id && Files.Find(id) is { } entry ? entry.Name : "Files");

    private FolderNode Node(FileId? id, string name) =>
        new(id, name, [.. Files.Children(id).Where(e => e.IsFolder).OrderBy(e => e.Name, WorldPath.Comparer).Select(e => Node(e.Id, e.Name))]);

    // ---- The list ----

    public bool Icons { get; private set; }
    public FileSort Sort { get; private set; }
    public bool Descending { get; private set; }

    public void SetIcons(bool icons)
    {
        Icons = icons;
        Refresh();
    }

    /// <summary>Sorts by a column; the same one again turns the order around.</summary>
    public void SortBy(FileSort sort)
    {
        Descending = sort == Sort && !Descending;
        Sort = sort;
        Refresh();
    }

    /// <summary>Part of a name to look for in this folder and everything in it.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (_search == value)
                return;
            _search = value;
            Refresh();
        }
    }

    public bool ShowsRecycleBin
    {
        get => _bin;
        set
        {
            if (_bin == value)
                return;
            (_bin, _search, Selection) = (value, "", []);
            Refresh();
        }
    }

    public IReadOnlyList<FileRow> Rows => _rows ??= MakeRows();

    private List<FileRow> MakeRows()
    {
        var term = _search.Trim();
        IEnumerable<FileEntry> entries = _bin ? Files.RecycleBin.Where(e => Inside(e.ParentId))
            : term.Length == 0 ? Files.Children(_folder)
            : Below(_folder).Where(e => e.Name.Contains(term, StringComparison.OrdinalIgnoreCase));
        if (Extensions.Count > 0)
            entries = entries.Where(e => e.IsFolder || Extensions.Contains(WorldPath.ExtensionOf(e.Name), StringComparer.OrdinalIgnoreCase));
        var showWhere = _bin || term.Length > 0;
        var rows = entries.Select(e => new FileRow(e, TypeName(e), showWhere ? FolderOf(e) : ""));
        IOrderedEnumerable<FileRow> By<T>(Func<FileRow, T> key, IComparer<T>? comparer = null)
        {
            var folders = rows.OrderByDescending(r => r.Entry.IsFolder);
            return Descending ? folders.ThenByDescending(key, comparer) : folders.ThenBy(key, comparer);
        }
        var sorted = Sort switch
        {
            FileSort.Type => By(r => r.TypeName, StringComparer.CurrentCultureIgnoreCase),
            FileSort.Size => By(r => r.Entry.Size),
            FileSort.Modified => By(r => r.Entry.Modified),
            _ => By(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        return [.. sorted.ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private IEnumerable<FileEntry> Below(FileId? folder) =>
        folder is { } id ? Files.Subtree(id).Skip(1) : Files.Children(null).SelectMany(e => Files.Subtree(e.Id));

    private string FolderOf(FileEntry entry) => entry.ParentId is { } parent && Files.Find(parent) is not null ? Files.PathOf(parent) : WorldPath.Root;

    public string TypeName(FileEntry entry) =>
        entry.IsFolder ? "Folder" : _types.Find(entry.TypeId)?.Name ?? World.Types.FileType(entry.TypeId)?.Name
            ?? (WorldPath.ExtensionOf(entry.Name) is { Length: > 0 } extension ? $"{extension.ToUpperInvariant()} file" : "File");

    // ---- Selection ----

    public IReadOnlyList<FileId> Selection { get; private set; } = [];

    public void Select(IReadOnlyList<FileId> ids)
    {
        if (ids.SequenceEqual(Selection))
            return;
        Selection = [.. ids];
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private FileEntry? Single => Selection is [var id] ? Files.Find(id) : null;

    // ---- Actions ----

    public bool CanEdit => AllowEdit && !_bin;
    public bool CanPaste => CanEdit && _clipboard.Ids.Any(id => Files.Find(id) is not null && !Files.IsDeleted(id));

    private bool Run(WorldCommand command, out FileId? made)
    {
        var result = _host.Run(command);
        made = result.FileId;
        if (!result.Succeeded)
            _host.Report(result.Error ?? "That can't be done.");
        return result.Succeeded;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    private string Free(FileId? folder, string name) => WorldPath.FreeName(name, n => Files.Child(folder, n) is not null);

    public void Open(FileId id, string? asType = null)
    {
        if (Files.Find(id) is not { } entry || Files.IsDeleted(id))
            return;
        if (entry.IsFolder)
            GoTo(id);
        else if ((asType is null ? Sets?.For(entry.Name, entry.TypeId) : Sets?.All.FirstOrDefault(v => v.TypeIds.Contains(asType))) is { } view)
            TogetherRequested?.Invoke(view, [id]);
        else
            OpenRequested?.Invoke(id, asType);
    }

    public void OpenSelection()
    {
        var files = Selection.Select(Files.Find).OfType<FileEntry>().Where(e => !e.IsFolder).ToList();
        foreach (var view in files.Select(e => Sets?.For(e.Name, e.TypeId)).OfType<FileSetViewDefinition>().Distinct().ToList())
            TogetherRequested?.Invoke(view, SelectedFor(view, folders: false));
        foreach (var id in Selection.Where(id => Files.Find(id) is { } e && (e.IsFolder || Sets?.For(e.Name, e.TypeId) is null)).ToList())
            Open(id);
    }

    /// <summary>Which files open together in one window (Spec 43 §6); null where there is no such window.</summary>
    public Rendering.FileSets? Sets { get; set; }

    /// <summary>Files are to be shown together.</summary>
    public event Action<FileSetViewDefinition, IReadOnlyList<FileId>>? TogetherRequested;

    /// <summary>The selected files a view is for, in the order of the list, and those directly in the selected folders, by name.</summary>
    public IReadOnlyList<FileId> SelectedFor(FileSetViewDefinition view, bool folders = true)
    {
        bool Fits(FileEntry entry) => !entry.IsFolder && !Files.IsDeleted(entry.Id) && Sets?.For(entry.Name, entry.TypeId) == view
            && (Extensions.Count == 0 || Extensions.Contains(WorldPath.ExtensionOf(entry.Name), StringComparer.OrdinalIgnoreCase));
        var selected = Selection.ToHashSet();
        return [.. Rows.Select(r => r.Entry).Where(e => selected.Contains(e.Id))
            .SelectMany(e => !e.IsFolder ? [e] : folders ? Files.Children(e.Id).OrderBy(c => c.Name, WorldPath.Comparer) : Enumerable.Empty<FileEntry>())
            .Where(Fits).Take(Rendering.FileSets.MaxFiles).Select(e => e.Id)];
    }

    public void OpenTogether(FileSetViewDefinition view)
    {
        if (SelectedFor(view) is { Count: > 0 } files)
            TogetherRequested?.Invoke(view, files);
    }

    public FileId? NewFolder()
    {
        if (!CanEdit || !Run(new CreateFolderCommand(_folder, Free(_folder, "New folder"), Now), out var made))
            return null;
        Select([made!.Value]);
        return made;
    }

    /// <summary>The types the New menu has.</summary>
    public IEnumerable<FileTypeDefinition> Creatable => _types.All.Where(t => t.Template is not null);

    public FileId? NewFile(FileTypeDefinition type)
    {
        if (!CanEdit || type.Template is not { } template)
            return null;
        try
        {
            var name = Free(_folder, $"New {type.Name.ToLowerInvariant()}.{type.Extensions[0]}");
            if (!Run(new CreateFileCommand(_folder, name, World.Contents.Add(template()), type.Id, Now), out var made))
                return null;
            Select([made!.Value]);
            return made;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The template is an extension's code, and the store may be full.
            _host.Report($"The file can't be made: {ex.Message}");
            return null;
        }
    }

    public async Task<bool> RenameAsync()
    {
        if (!CanEdit || Single is not { } entry)
            return false;
        var name = await _dialogs.PromptTextAsync("Rename", "New name:", entry.Name);
        return name is not null && Files.Find(entry.Id) is { } now && Rename(now, name.Trim());
    }

    public bool Rename(FileEntry entry, string name) =>
        CanEdit && (name == entry.Name || Run(new RenameFileCommand(entry.Id, name, _types.TypeIdAfterRename(entry, name), Now), out _));

    public void Cut() => _clipboard = CanEdit ? (Selection, true) : _clipboard;
    public void Copy() => _clipboard = (Selection, false);

    public bool Paste()
    {
        if (!CanPaste)
            return false;
        var done = _clipboard.Cut ? MoveTo(_clipboard.Ids, _folder) : CopyTo(_clipboard.Ids, _folder);
        if (done && _clipboard.Cut)
            _clipboard = ([], false);
        return done;
    }

    public bool Duplicate() => CopyTo(Selection, _folder);

    /// <summary>Moves entries to a folder; a name that is taken there gets a number. What is already there stays.</summary>
    public bool MoveTo(IReadOnlyList<FileId> ids, FileId? folder) =>
        ForEach($"Move {Count(ids)}", ids, entry => entry.ParentId == folder || Run(new MoveFileCommand(entry.Id, folder, Now, Free(folder, entry.Name)), out _));

    /// <summary>Copies entries to a folder; copies made in the folder shown become the selection, not the originals.</summary>
    public bool CopyTo(IReadOnlyList<FileId> ids, FileId? folder)
    {
        var copies = new List<FileId>();
        var done = ForEach($"Copy {Count(ids)}", ids, entry =>
        {
            if (!Run(new CopyFileCommand(entry.Id, folder, Free(folder, entry.Name), Now), out var made))
                return false;
            copies.Add(made!.Value);
            return true;
        });
        if (folder == _folder && copies.Count > 0)
            Select(copies);
        return done;
    }

    public bool Delete()
    {
        if (_bin || Selection.Count == 0)
            return false;
        var ids = Selection;
        return ForEach($"Delete {Count(ids)}", ids, entry => Run(new DeleteFileCommand(entry.Id, Now), out _));
    }

    private static string Count(IReadOnlyList<FileId> ids) => ids.Count == 1 ? "a file or folder" : $"{ids.Count} files and folders";

    /// <summary>One undo step for all; entries inside another one of them go with it. Stops at the first refusal.</summary>
    private bool ForEach(string description, IReadOnlyList<FileId> ids, Func<FileEntry, bool> act)
    {
        if (!AllowEdit || _bin)
            return false;
        var set = ids.ToHashSet();
        using var group = _host.Group(description);
        foreach (var id in ids)
        {
            if (Files.Find(id) is not { } entry || Files.IsDeleted(id) || Within(entry.ParentId, set))
                continue;
            if (!act(entry))
                return false;
        }
        return true;
    }

    private bool Within(FileId? id, HashSet<FileId> set)
    {
        for (; id is { } i; id = Files.Find(i)?.ParentId)
            if (set.Contains(i))
                return true;
        return false;
    }

    public bool RestoreSelection()
    {
        if (!AllowEdit || !_bin)
            return false;
        using var group = _host.Group("Restore from the recycle bin");
        foreach (var entry in Selection.Select(Files.Find).OfType<FileEntry>().ToList())
        {
            // Its folder may be gone or deleted too, and its name taken; the command answers the first, a free name the second.
            var name = Files.Child(entry.ParentId, entry.Name) is null ? null : Free(entry.ParentId, entry.Name);
            if (!Run(new RestoreFileCommand(entry.Id, Now, name), out _))
                return false;
        }
        return true;
    }

    /// <summary>Removes what is selected in the recycle bin for good, or everything in it.</summary>
    public async Task<bool> PurgeAsync(bool all)
    {
        IReadOnlyList<FileId> ids = all ? [.. Files.RecycleBin.Where(e => Inside(e.ParentId)).Select(e => e.Id)] : Selection;
        if (!AllowEdit || !_bin || ids.Count == 0 ||
            !await _dialogs.ConfirmAsync("Recycle bin", $"Remove {Count(ids)} for good? Undo works until you close the world.", "Remove"))
            return false;
        return Run(new PurgeFilesCommand(ids, Now), out _);
    }

    public bool SetReadOnly(FileId id, bool readOnly) => CanEdit && Run(new SetFileReadOnlyCommand(id, readOnly, Now), out _);

    /// <summary>The lines of Properties.</summary>
    public string Describe(FileId id)
    {
        if (Files.Find(id) is not { } entry)
            return "";
        var lines = new List<string> { $"Path: {Files.PathOf(id)}", $"Type: {TypeName(entry)}" };
        if (entry.IsFolder)
        {
            var inside = Files.Subtree(id).Skip(1).ToList();
            lines.Add($"Holds: {inside.Count(e => !e.IsFolder):N0} files, {inside.Count(e => e.IsFolder):N0} folders, {WorldFileLimits.Describe(inside.Sum(e => e.Size))}");
        }
        else
            lines.Add($"Size: {WorldFileLimits.Describe(entry.Size)} ({entry.Size:N0} bytes)");
        lines.Add($"Created: {entry.Created.ToLocalTime():g}");
        lines.Add($"Modified: {entry.Modified.ToLocalTime():g}");
        if (entry.ReadOnly)
            lines.Add("Read-only");
        return string.Join("\n", lines);
    }

    // ---- Another program and export ----

    /// <summary>Edit in another program; null where there is none (the File browser control, tests).</summary>
    public ExternalEdits? External { get; set; }

    /// <summary>Whether the open world came from somewhere else.</summary>
    public Func<bool> IsImported { get; set; } = () => false;

    public bool CanEditOutside => CanEdit && External is not null && Single is { IsFolder: false, ReadOnly: false } entry && !ExternalEdits.IsRefused(entry.Name);
    public bool IsEditedOutside => Single is { } entry && External?.IsEditing(World, entry.Id) == true;

    public async Task EditOutsideAsync()
    {
        if (External is { } external && CanEdit && Single is { IsFolder: false } entry &&
            await external.StartAsync(World, entry.Id, _host.Run, _host.Report, IsImported()) is { } problem)
            _host.Report(problem);
    }

    public Task FinishOutsideAsync() => External is { } external && Single is { } entry ? external.FinishAsync(World, entry.Id) : Task.CompletedTask;

    /// <summary>Writes the selection, or everything in the folder shown, to a folder the user picks. Asks once about files that are there.</summary>
    public async Task ExportAsync()
    {
        World.FlushFiles();
        IReadOnlyList<FileId> ids = Selection.Count > 0 ? Selection : [.. Files.Children(_folder).Select(e => e.Id)];
        if (_bin || ids.Count == 0 || await _dialogs.PickFolderPathAsync("Export to a folder", null) is not { } target)
            return;
        var (tree, contents) = (Files, World.Contents);
        var there = await Task.Run(() => ids.SelectMany(id =>
        {
            var parent = tree.Find(id)?.ParentId is { } p ? tree.PathOf(p).TrimEnd('/') : "";
            return tree.Subtree(id).Where(e => !e.IsFolder).Select(e => tree.PathOf(e.Id)[(parent.Length + 1)..]);
        }).Count(path => File.Exists(Path.Combine(target, path))));
        var existing = ExistingFile.KeepBoth;
        if (there > 0)
        {
            const string Both = "Keep both", Replace = "Replace them", Skip = "Leave them out";
            var answer = await _dialogs.ChooseAsync("Export", $"{there:N0} of the files are already in {target}.", [Both, Replace, Skip]);
            if (answer is null)
                return;
            existing = answer == Replace ? ExistingFile.Replace : answer == Skip ? ExistingFile.Skip : ExistingFile.KeepBoth;
        }
        FileExportResult? result = null;
        var total = Math.Max(1, ids.Sum(id => tree.Subtree(id).Count(e => !e.IsFolder)));
        try
        {
            await _dialogs.RunWithProgressAsync("Exporting files", (progress, cancel) => Task.Run(() =>
                result = WorldFileExport.Export(tree, contents, ids, target, _ => existing, new Counter(n => progress.Report((double)n / total)), cancel), cancel));
        }
        catch (OperationCanceledException) { }
        if (result is { Problems.Count: > 0 })
            await _dialogs.ShowErrorAsync("Export", $"{result.Written:N0} files were written. These weren't:\n" + string.Join("\n", result.Problems.Take(20)));
    }

    // ---- Import ----

    public async Task ImportFilesAsync()
    {
        if (await _dialogs.PickFilePathAsync("Import a file", null, null) is { } path)
            await ImportAsync([path]);
    }

    public async Task ImportFolderAsync()
    {
        if (await _dialogs.PickFolderPathAsync("Import a folder", null) is { } path)
            await ImportAsync([path]);
    }

    /// <summary>Copies files and folders of the computer into a folder here. Cancelled or refused, nothing is added.</summary>
    public Task<bool> ImportAsync(IReadOnlyList<string> paths, FileId? into = null) =>
        paths.Count == 0 ? Task.FromResult(false) : ImportAsync(into, (folder, tree, contents, limits, now, read, cancel) =>
            Task.FromResult(WorldFileImport.Read(paths, folder, tree, contents, limits, _types.TypeIdFor, now, read, cancel)));

    /// <summary>Copies files and folders of a mounted folder into a folder here (Spec 42 §3), reading them only through the mount.</summary>
    public Task<bool> CopyFromMountAsync(IMountSource source, IReadOnlyList<MountEntry> from, FileId? into = null) =>
        from.Count == 0 ? Task.FromResult(false) : ImportAsync(into, (folder, tree, contents, limits, now, read, cancel) =>
            WorldFileImport.ReadMountAsync(source, from, folder, tree, contents, limits, _types.TypeIdFor, now, read, cancel));

    private async Task<bool> ImportAsync(FileId? into, Func<FileId?, FileTree, IContentStore, WorldFileLimits, DateTimeOffset, IProgress<int>, CancellationToken, Task<FileImportPlan>> plans)
    {
        if (!CanEdit)
            return false;
        var folder = into ?? _folder;
        var (host, tree, contents, limits, now) = (_host, Files, World.Contents, World.FileLimits, Now);
        FileImportPlan? plan = null;
        try
        {
            var finished = await _dialogs.RunWithProgressAsync("Importing files", (progress, cancel) => Task.Run(async () =>
            {
                var read = new Counter(n => progress.Report(1 - 1 / (1 + n / 50.0)));
                plan = await plans(folder, tree, contents, limits, now, read, cancel);
            }, cancel));
            if (!finished || plan is null)
                return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldFileException)
        {
            host.Report($"Nothing was imported: {ex.Message}");
            return false;
        }
        if (host != _host || World.IsClosed)
            return false; // another world was opened meanwhile
        // Names were free when the import began; something may have taken one since.
        var entries = plan.Entries.Select(e => e.ParentId == folder ? e with { Name = Free(folder, e.Name) } : e).ToList();
        if (entries.Count > 0 && !Run(new SetFileEntriesCommand(entries, [], Now), out _))
            return false;
        Select([.. entries.Where(e => e.ParentId == folder).Select(e => e.Id)]);
        if (plan.Skipped.Count > 0)
            await _dialogs.ShowErrorAsync("Import", $"{plan.Files:N0} files were imported. {plan.Skipped.Count:N0} were skipped:\n" +
                string.Join("\n", plan.Skipped.Take(20)) + (plan.Skipped.Count > 20 ? $"\n… and {plan.Skipped.Count - 20:N0} more" : ""));
        return true;
    }

    // Progress<T> would post every file to the UI thread, one by one and out of order.
    private sealed class Counter(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    public void Dispose() => _host.World.Changed -= OnWorldChanged;
}
