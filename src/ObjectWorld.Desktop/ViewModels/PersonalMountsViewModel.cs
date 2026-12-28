using Avalonia.Collections;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Extensibility;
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
/// The user's own folders of this computer, for browsing (Spec 42 §3). It belongs to the app: no world, script, event or control is told
/// of it, and what goes wrong is said in a dialog, since a world's log can be read by its scripts. The only way from here into a world is
/// <see cref="CopyIntoWorldAsync"/>.
/// </summary>
public sealed class PersonalMountsViewModel : ObservableObject, IDisposable
{
    /// <summary>A larger file isn't read for a viewer. It can still be copied into the world.</summary>
    public const long MaxViewBytes = 64 * 1024 * 1024;

    private const int MaxNameLength = 60;
    private readonly UserSettingsStore _settings;
    private readonly FilesViewModel _world;
    private readonly IDialogService _dialogs;
    private readonly Func<IEnumerable<string>> _own;
    private CancellationTokenSource _loading = new();
    private IMountSource? _source;
    private string _search = "";

    /// <param name="own">ObjectWorld's own folders, which can't be mounted.</param>
    public PersonalMountsViewModel(UserSettingsStore settings, FilesViewModel world, IDialogService dialogs, Func<IEnumerable<string>> own) =>
        (_settings, _world, _dialogs, _own) = (settings, world, dialogs, own);

    public IReadOnlyList<PersonalMount> Mounts => _settings.Mounts;
    public PersonalMount? Current { get; private set; }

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

    // ---- The folders ----

    public async Task AddAsync()
    {
        if (await _dialogs.PickFolderPathAsync("Add a folder of this computer", null) is not { } folder)
            return;
        var (refused, warning) = await Task.Run(() => (MountRules.Refuse(folder, _own()),
            MountRules.Warn(folder, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))));
        if (refused is not null)
        {
            await _dialogs.ShowErrorAsync("Add folder", refused);
            return;
        }
        if (warning is not null && !await _dialogs.ConfirmAsync("Add folder", warning, "Add it anyway"))
            return;
        var suggested = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } last ? last : "Drive";
        if (await AskNameAsync("Add folder", suggested, null) is not { } name)
            return;
        var made = new PersonalMount(name, Path.GetFullPath(folder));
        Save([.. Mounts, made]);
        Choose(made);
    }

    public async Task RenameAsync()
    {
        if (Current is not { } old || await AskNameAsync("Rename", old.Name, old) is not { } name || !Mounts.Contains(old))
            return;
        var renamed = old with { Name = name };
        if (Current == old)
            Current = renamed;
        Save([.. Mounts.Select(m => m == old ? renamed : m)]);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task RemoveAsync()
    {
        if (Current is not { } old || !await _dialogs.ConfirmAsync("Remove", $"Take '{old.Name}' off this list? The folder and its files stay as they are.", "Remove"))
            return;
        Save([.. Mounts.Where(m => m != old)]);
        if (Current == old)
            Choose(null);
    }

    private async Task<string?> AskNameAsync(string title, string initial, PersonalMount? itself)
    {
        if ((await _dialogs.PromptTextAsync(title, "Name", initial))?.Trim() is not { } name)
            return null;
        var wrong = name.Length is 0 or > MaxNameLength || name.Any(char.IsControl) ? $"A name has 1 to {MaxNameLength} characters."
            : Mounts.Any(m => m != itself && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) ? $"There is already a folder named '{name}'." : null;
        if (wrong is null)
            return name;
        await _dialogs.ShowErrorAsync(title, wrong);
        return null;
    }

    private void Save(IReadOnlyList<PersonalMount> mounts)
    {
        _settings.SetMounts(mounts);
        MountsChanged?.Invoke(this, EventArgs.Empty);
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
                // Looked at again each time: the folder may be a link to somewhere else by now, and the settings file can be edited.
                if (await Task.Run(() => MountRules.Refuse(mount.Folder, _own()), CancellationToken.None).WaitAsync(cancel) is { } refused)
                    throw new MountException(refused);
                cancel.ThrowIfCancellationRequested();
                _source = new FolderMountSource(mount.Folder);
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
        if (row.Entry.Size > MaxViewBytes)
        {
            await _dialogs.ShowErrorAsync("Open", $"'{row.Name}' is {row.Size}; at most {WorldFileLimits.Describe(MaxViewBytes)} is shown from here. It can be copied into the world.");
            return;
        }
        byte[]? contents = null;
        try
        {
            // A viewer reads on the window's own thread, and this may be a slow drive: so it gets a copy that is already read.
            if (!await _dialogs.RunWithProgressAsync("Opening", async (_, cancel) =>
                contents = await Task.Run(() => ReadAll(source, row.Entry.Path), CancellationToken.None).WaitAsync(cancel)))
                return;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        if (contents is null)
            await _dialogs.ShowErrorAsync("Open", $"'{row.Name}' can't be read. It may be gone, in use, or too large by now.");
        else
            OpenRequested?.Invoke(row.Name, contents);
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

    public bool CanCopyIntoWorld => _source is not null && Selection.Count > 0 && _world.CanEdit;

    /// <summary>Makes files of the world from what is selected; one undo step.</summary>
    /// <param name="into">The folder of the world; the one its pane shows when not given.</param>
    public Task<bool> CopyIntoWorldAsync(FileId? into = null) =>
        CanCopyIntoWorld ? _world.CopyFromMountAsync(_source!, [.. Selection.Select(r => r.Entry)], into) : Task.FromResult(false);

    /// <summary>Asks first: something was dropped where a mounted file can't be used.</summary>
    public async Task OfferCopyAsync()
    {
        if (CanCopyIntoWorld && await _dialogs.ConfirmAsync("Copy into world",
            "A file of this computer can't be used here, because the world wouldn't have it on another one. Copy it into the world's files first?", "Copy into world"))
            await CopyIntoWorldAsync();
    }

    public void ShowSelectedInExplorer()
    {
        if (Current is { } mount)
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

    public void Dispose() => Release();
}
