using Avalonia.Collections;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One file or folder of a mounted folder, in the list.</summary>
public sealed record MountRow(MountEntry Entry, string Where)
{
    public string Name => Entry.Name;
    public string Size => Entry.IsFolder ? "" : WorldFileLimits.Describe(Entry.Size);
    public override string ToString() => Where.Length == 0 ? Name : $"{Name}, in {Where}";
}

/// <summary>
/// Looks in folders of this computer, one at a time (Spec 42): the user's own, or those a world or an app asks for. Whatever it is, it is
/// read through an <see cref="IMountSource"/> after <see cref="MountRules"/> let it, and what goes wrong is said in a dialog, since a world's
/// log can be read by its scripts.
/// </summary>
public abstract class MountBrowser(FilesViewModel world, IDialogService dialogs) : ObservableObject, IDisposable
{
    /// <summary>A larger file isn't read for a viewer. It can still be copied into the world.</summary>
    public const long MaxViewBytes = 64 * 1024 * 1024;

    private CancellationTokenSource _loading = new();
    private IMountSource? _source;
    private string _search = "";

    /// <summary>Marks a drag from here; it says nothing else.</summary>
    public string DragMark { get; } = Guid.NewGuid().ToString("N");

    protected FilesViewModel World { get; } = world;
    protected IDialogService Dialogs { get; } = dialogs;

    /// <summary>ObjectWorld's own folders, which can't be mounted.</summary>
    protected abstract IEnumerable<string> Own();

    /// <summary>The file types a mount lists; empty for all.</summary>
    protected virtual string TypesOf(PersonalMount mount) => "";

    /// <summary>What a mount is read through; null when no folder is chosen for it.</summary>
    protected virtual IMountSource? SourceOf(PersonalMount mount) => mount.Folder.Length == 0 ? null : new GuardedMountSource(mount.Folder, TypesOf(mount), Own);

    /// <summary>The folders there are; one that isn't chosen yet has an empty path.</summary>
    public abstract IReadOnlyList<PersonalMount> Mounts { get; }

    public PersonalMount? Current { get; protected set; }

    /// <summary>The folder shown, from the mounted one; empty for its top.</summary>
    public string Folder { get; private set; } = "";

    public AvaloniaList<MountRow> Rows { get; private set; } = [];
    public IReadOnlyList<MountRow> Selection { get; set; } = [];
    public bool IsLoading { get; private set; }

    /// <summary>Why there is nothing to see, or how much there is.</summary>
    public string Status { get; private set; } = "";

    /// <summary>The last reading of a folder, for tests to wait for.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>Shows a real file or folder in Windows Explorer; null when this host can't.</summary>
    public Action<string>? ShowInExplorer { get; set; }

    /// <summary>A file was read to be looked at: its name and what is in it, and nothing of where it was.</summary>
    public event Action<string, byte[]>? OpenRequested;

    public event EventHandler? Changed;

    /// <summary>The list of folders is different.</summary>
    public event EventHandler? MountsChanged;

    protected void ReportMounts() => MountsChanged?.Invoke(this, EventArgs.Empty);
    protected void ReportChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Asks for a folder and checks it; null when cancelled or refused, which was said.</summary>
    protected Task<string?> PickFolderAsync(string title, string? start) => PickFolderAsync(Dialogs, title, start, Own);

    /// <param name="own">ObjectWorld's own folders, which can't be mounted.</param>
    internal static async Task<string?> PickFolderAsync(IDialogService dialogs, string title, string? start, Func<IEnumerable<string>> own)
    {
        if (await dialogs.PickFolderPathAsync(title, start) is not { } folder)
            return null;
        var (refused, warning) = await Task.Run(() => (MountRules.Refuse(folder, own()),
            MountRules.Warn(folder, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))));
        if (refused is not null)
        {
            await dialogs.ShowErrorAsync(title, refused);
            return null;
        }
        return warning is null || await dialogs.ConfirmAsync(title, warning, "Use it anyway") ? Path.GetFullPath(folder) : null;
    }

    // ---- Looking ----

    public void Choose(PersonalMount? mount)
    {
        if (mount == Current && mount is not null)
            return;
        Release();
        (Current, Folder, _search) = (mount, "", "");
        Refresh();
    }

    public bool CanGoUp => Folder.Length > 0 || _search.Length > 0;

    public void Up()
    {
        if (_search.Length > 0)
            Search = "";
        else if (Folder.Length > 0)
            GoTo(ParentOf(Folder));
    }

    public void GoTo(string folder)
    {
        (Folder, _search) = (folder, "");
        Refresh();
    }

    /// <summary>Part of a file's name, looked for in all of the mounted folder.</summary>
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

    public void Cancel() => _loading.Cancel();

    public void Refresh()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        Loading = LoadAsync(_loading.Token);
    }

    private async Task LoadAsync(CancellationToken cancel)
    {
        var rows = new AvaloniaList<MountRow>();
        (Rows, Selection, IsLoading, Status) = (rows, [], Current is not null, Current is null ? "" : "Reading…");
        Changed?.Invoke(this, EventArgs.Empty);
        if (Current is not { } mount)
            return;
        var (folder, term) = (Folder, _search.Trim());
        string status;
        try
        {
            if (_source is null)
            {
                _source = SourceOf(mount) ?? throw new MountException("No folder is chosen for it on this computer yet.");
                _source.Changed += OnSourceChanged;
            }
            var pages = term.Length > 0 ? _source.SearchAsync(term, cancel) : _source.ListAsync(folder, cancel);
            await foreach (var page in pages)
            {
                if (cancel.IsCancellationRequested)
                    break;
                rows.AddRange(page.Select(e => new MountRow(e, term.Length > 0 ? ParentOf(e.Path) : "")));
                Status = $"Reading… {rows.Count:N0}";
                Changed?.Invoke(this, EventArgs.Empty);
            }
            status = rows.Count == 1 ? "1 item" : $"{rows.Count:N0} items";
        }
        catch (OperationCanceledException) { status = ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status = ex.Message; }
        if (!ReferenceEquals(Rows, rows))
            return; // something else is shown by now
        if (cancel.IsCancellationRequested)
            status = $"Stopped at {rows.Count:N0}";
        Rows = [.. rows.OrderByDescending(r => r.Entry.IsFolder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
        (IsLoading, Status) = (false, status);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSourceChanged() => Dispatcher.UIThread.Post(() =>
    {
        // Not while it is being read: a folder that changes all the time would never be shown.
        if (_source is not null && !IsLoading)
            Refresh();
    });

    private static string ParentOf(string path) => path.LastIndexOf('/') is >= 0 and var at ? path[..at] : "";

    // ---- Doing something with them ----

    public async Task OpenAsync()
    {
        if (_source is not { } source || Selection is not [var row])
            return;
        if (row.Entry.IsFolder)
        {
            GoTo(row.Entry.Path);
            return;
        }
        if (Sets?.For(row.Name) is { } view)
        {
            await OpenTogetherAsync(view);
            return;
        }
        if (row.Entry.Size > MaxViewBytes)
        {
            await Dialogs.ShowErrorAsync("Open", $"'{row.Name}' is {row.Size}; at most {WorldFileLimits.Describe(MaxViewBytes)} is shown from here. It can be copied into the world.");
            return;
        }
        byte[]? contents = null;
        try
        {
            // A viewer reads on the window's own thread, and this may be a slow drive: so it gets a copy that is already read.
            if (!await Dialogs.RunWithProgressAsync("Opening", async (_, cancel) =>
                contents = await Task.Run(() => ReadAll(source, row.Entry.Path), CancellationToken.None).WaitAsync(cancel)))
                return;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (contents is null)
            await Dialogs.ShowErrorAsync("Open", $"'{row.Name}' can't be read. It may be gone, in use, or too large by now.");
        else
            OpenRequested?.Invoke(row.Name, contents);
    }

    /// <summary>Which files open together in one window (Spec 43 §6); null where there is no such window.</summary>
    public FileSets? Sets { get; set; }

    /// <summary>Files are to be shown together. Whoever takes this disposes the request's source.</summary>
    public event Action<FileSetRequest>? TogetherRequested;

    /// <summary>Whether something selected may be for this view; what is in a folder isn't known yet.</summary>
    public bool CanOpenTogether(FileSetViewDefinition view) => Selection.Any(r => r.Entry.IsFolder || Sets?.For(r.Name) == view);

    /// <summary>Shows the selected files a view is for, and those directly in the selected folders, by name.</summary>
    public async Task OpenTogetherAsync(FileSetViewDefinition view)
    {
        if (Current is not { } mount || !CanOpenTogether(view))
            return;
        var chosen = Rows.Where(Selection.Contains).Select(r => r.Entry).ToList();
        // A source of its own: the files are read long after another folder is shown here.
        var source = SourceOf(mount);
        if (source is null)
            return;
        var files = new List<MountEntry>();
        var done = !chosen.Any(e => e.IsFolder);
        try
        {
            if (done)
                files.AddRange(chosen);
            else
                done = await Dialogs.RunWithProgressAsync(view.Action, async (_, cancel) =>
                {
                    foreach (var entry in chosen)
                    {
                        if (!entry.IsFolder)
                        {
                            files.Add(entry);
                            continue;
                        }
                        var inside = new List<MountEntry>();
                        await foreach (var page in source.ListAsync(entry.Path, cancel))
                            inside.AddRange(page.Where(e => !e.IsFolder && Sets?.For(e.Name) == view));
                        files.AddRange(inside.OrderBy(e => e.Name, WorldPath.Comparer));
                    }
                });
            files.RemoveAll(e => Sets?.For(e.Name) != view);
            if (done && files.Count == 0)
                await Dialogs.ShowErrorAsync(view.Action, "There is no file for this in what you selected.");
        }
        catch (OperationCanceledException) { done = false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            done = false;
            await Dialogs.ShowErrorAsync(view.Action, ex is MountException ? ex.Message : "The folder can't be read. It may be gone or in use.");
        }
        if (done && files.Count > 0 && TogetherRequested is { } show)
            show(new FileSetRequest(view, [.. files.Take(FileSets.MaxFiles).Select(e => new MountedFileItem(source, e))], source));
        else
            source.Dispose();
    }

    private static byte[]? ReadAll(IMountSource source, string path)
    {
        if (!source.TryOpenRead(path, out var stream))
            return null;
        using (stream)
        {
            var bytes = new MemoryStream();
            var buffer = new byte[81920];
            while (stream.Read(buffer) is > 0 and var read)
            {
                if (bytes.Length + read > MaxViewBytes)
                    return null; // it grew
                bytes.Write(buffer, 0, read);
            }
            return bytes.ToArray();
        }
    }

    public bool CanCopyIntoWorld => _source is not null && Selection.Count > 0 && World.CanEdit;

    /// <summary>Makes files of the world from what is selected; one undo step.</summary>
    /// <param name="into">The folder of the world; the one its pane shows when not given.</param>
    public Task<bool> CopyIntoWorldAsync(FileId? into = null) =>
        CanCopyIntoWorld ? World.CopyFromMountAsync(_source!, [.. Selection.Select(r => r.Entry)], into) : Task.FromResult(false);

    /// <summary>Asks first: something was dropped where a mounted file can't be used.</summary>
    public async Task OfferCopyAsync()
    {
        if (CanCopyIntoWorld && await Dialogs.ConfirmAsync("Copy into world",
            "A file of this computer can't be used here, because the world wouldn't have it on another one. Copy it into the world's files first?", "Copy into world"))
            await CopyIntoWorldAsync();
    }

    public bool HasFolder => Current is { Folder.Length: > 0 };

    public void ShowSelectedInExplorer()
    {
        if (Current is { Folder.Length: > 0 } mount)
            ShowInExplorer?.Invoke(Path.GetFullPath(Path.Join(mount.Folder, Selection is [var row] ? row.Entry.Path : Folder)));
    }

    private void Release()
    {
        _loading.Cancel();
        if (_source is null)
            return;
        _source.Changed -= OnSourceChanged;
        _source.Dispose();
        _source = null;
    }

    public virtual void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }
}
