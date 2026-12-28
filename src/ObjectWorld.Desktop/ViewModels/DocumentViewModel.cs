using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

public sealed record DocumentOptions
{
    /// <summary>Quiet time after the last change before the world is written (spec 1b §3).</summary>
    public TimeSpan AutosaveDelay { get; init; } = TimeSpan.FromSeconds(3);
}

public enum SaveState
{
    Saved,

    /// <summary>Changes are waiting for the autosave countdown.</summary>
    Pending,

    /// <summary>The last save failed; changes are kept in memory and retried on the next change or Save now.</summary>
    Failed,
}

/// <summary>A built-in sample world the library can hold a copy of.</summary>
/// <param name="RequiredTypes">Extension types the sample uses; it is offered only when they are loaded.</param>
public sealed record SampleWorld(string Key, string Title, Func<WorldEnvironment, WorldRuntime> Create, string Workspace, IReadOnlyList<string>? RequiredTypes = null);

/// <summary>
/// The open world as a member of the <see cref="WorldLibrary"/> (spec 1b): new, open, samples,
/// import, export, duplicate, rename, earlier versions. Worlds save themselves a few seconds after
/// each change and whenever you leave them; there are no unsaved-changes prompts. Trust comes from
/// the library and is stored there when you trust a world. Loading never executes authored source.
/// </summary>
public sealed class DocumentViewModel : ObservableObject, IDisposable
{
    private const string Category = "document";

    public static IReadOnlyList<SampleWorld> Samples { get; } =
    [
        new("counter", "Counter sample", Desktop.Samples.SampleWorlds.CreateCounterWorld, Desktop.Samples.SampleWorlds.CounterWorkspace),
        new(Desktop.Samples.PhotoFolderSample.Key, Desktop.Samples.PhotoFolderSample.Title, Desktop.Samples.PhotoFolderSample.Create,
            Desktop.Samples.PhotoFolderSample.Workspace, Desktop.Samples.PhotoFolderSample.RequiredTypes),
        new(Desktop.Samples.MiniAppsSample.Key, Desktop.Samples.MiniAppsSample.Title, Desktop.Samples.MiniAppsSample.Create, ""),
        new(Desktop.Samples.SharedCodeSample.Key, Desktop.Samples.SharedCodeSample.Title, Desktop.Samples.SharedCodeSample.Create, ""),
        new(Desktop.Samples.MessageBusSample.Key, Desktop.Samples.MessageBusSample.Title, Desktop.Samples.MessageBusSample.Create, ""),
        new(Desktop.Samples.FilesSample.Key, Desktop.Samples.FilesSample.Title, Desktop.Samples.FilesSample.Create, ""),
        new(Desktop.Samples.MountsSample.Key, Desktop.Samples.MountsSample.Title, Desktop.Samples.MountsSample.Create, ""),
        new(Desktop.Samples.MusicSample.Key, Desktop.Samples.MusicSample.Title, Desktop.Samples.MusicSample.Create, "", Desktop.Samples.MusicSample.RequiredTypes),
        new(Desktop.Samples.DocsBrowserSample.Key, Desktop.Samples.DocsBrowserSample.Title, Desktop.Samples.DocsBrowserSample.Create,
            Desktop.Samples.DocsBrowserSample.Workspace, Desktop.Samples.DocsBrowserSample.RequiredTypes),
        new(Desktop.Samples.DataPageSample.Key, Desktop.Samples.DataPageSample.Title, Desktop.Samples.DataPageSample.Create,
            Desktop.Samples.DataPageSample.Workspace, Desktop.Samples.DataPageSample.RequiredTypes),
    ];

    /// <summary>The samples whose extension types are loaded in this session.</summary>
    public IReadOnlyList<SampleWorld> AvailableSamples
    {
        get
        {
            var types = _environment.Catalog.CreateTypeRegistry();
            return [.. Samples.Where(s => (s.RequiredTypes ?? []).All(t => types.TryGet(t, out _)))];
        }
    }

    private readonly ShellViewModel _shell;
    private readonly WorldEnvironment _environment;
    private readonly ScriptingViewModel _scripting;
    private readonly IDialogService _dialogs;

    /// <summary>The prompts this document uses.</summary>
    public IDialogService Dialogs => _dialogs;
    private readonly DocumentOptions _options;
    private readonly ITimer _autosaveTimer;
    private long _savedRevision;
    private string _savedWorkspace = "";
    private SaveState _state = SaveState.Saved;
    private Guid? _openedId;
    private string? _saveError;

    public DocumentViewModel(
        ShellViewModel shell,
        ScriptingViewModel scripting,
        WorldLibrary library,
        IDialogService dialogs,
        DocumentOptions? options = null,
        TimeProvider? time = null,
        WorldEnvironment? environment = null)
    {
        _shell = shell;
        _environment = environment ?? WorldEnvironment.BuiltIn(shell.Dispatcher);
        _scripting = scripting;
        Library = library;
        // The world that is open owns its state file: it writes what is pending before a copy, and lets go before a delete.
        library.StateAboutToBeCopied = id =>
        {
            if (id == _shell.DocumentWorld.WorldId)
                _scripting.State.Checkpoint();
        };
        library.StateAboutToBeDeleted = id =>
        {
            if (id == _shell.DocumentWorld.WorldId)
                _scripting.State.Close();
        };
        _dialogs = dialogs;
        shell.MountAsker = dialogs.AskRequiredMountsAsync;
        _options = options ?? new DocumentOptions();
        _autosaveTimer = (time ?? TimeProvider.System).CreateTimer(_ => _shell.Dispatcher.Post(() => SaveNow()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        MarkSaved();
        shell.ContentsOf = id => Library.Find(id) is null ? null : Library.Contents(id);
        shell.WorldFolderProvider = () => CurrentId is { } id ? Path.GetDirectoryName(Library.PathOf(id)) : null;
        shell.DocumentChanged += (_, change) => OnContentChanged(change);
        shell.WorldReplaced += (_, _) => RaiseTitle();
        scripting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScriptingViewModel.WorkspaceText))
                OnContentChanged(null);
            else if (e.PropertyName == nameof(ScriptingViewModel.IsTrusted) && _scripting.IsTrusted)
                RememberTrust();
        };
    }

    public WorldLibrary Library { get; }

    /// <summary>The open world as it is now.</summary>
    public WorldSnapshot Snapshot => _shell.DocumentWorld.CaptureSnapshot();

    /// <summary>The open world's library ID, or null before a library world is open.</summary>
    public Guid? CurrentId => _openedId is { } id && id == _shell.DocumentWorld.WorldId && Library.Find(id) is { InTrash: false } ? id : null;

    public string Title => _shell.DocumentWorld.IsClosed ? "" : WorldLibrary.TitleOf(_shell.DocumentWorld.CaptureSnapshot());

    public string WindowTitle => NamedBy is { } named ? $"{Title} [{named.Name}] — ObjectWorld" : $"{Title} — ObjectWorld";

    /// <summary>What names the window besides the world, e.g. its cluster, and the colour of its band (Spec 18 §1).</summary>
    public (string Name, string Color)? NamedBy
    {
        get
        {
            var world = _shell.DocumentWorld;
            if (world.IsClosed)
                return null;
            foreach (var obj in world.CaptureSnapshot().Objects.Values)
            {
                if (!world.Types.TryGet(obj.TypeKey, out var type) || !type.NamesWindow)
                    continue;
                string Text(string key) => obj.Properties.TryGetValue(key, out var v) && v is StringValue s ? s.Value.Trim() : "";
                var name = Text("title") is { Length: > 0 } title ? title : Text("context") is { Length: > 0 } context ? context : obj.Name ?? type.DisplayName;
                return (name, Text("color"));
            }
            return null;
        }
    }

    private (string Name, string Color)? _namedBy;

    /// <summary>True while changes are not yet written to the library.</summary>
    public bool IsDirty => _shell.DocumentWorld.PersistentRevision != _savedRevision || _scripting.DocumentWorkspaceText != _savedWorkspace;

    public SaveState State
    {
        get => _state;
        private set
        {
            if (SetField(ref _state, value))
                OnPropertyChanged(nameof(SaveStatus));
        }
    }

    /// <summary>"Saved", "Saving…" or "Not saved: …", for the status bar.</summary>
    public string SaveStatus => _state switch
    {
        SaveState.Saved => "Saved",
        SaveState.Pending => "Saving…",
        _ => $"Not saved: {_saveError}",
    };

    /// <summary>The last worlds opened, newest first, without the current one.</summary>
    public IReadOnlyList<LibraryEntry> RecentWorlds(int count = 10) =>
        [.. Library.Worlds.Where(w => w.Id != CurrentId).Take(count)];

    // ---------------- Opening ----------------

    /// <summary>What came of opening a world. Cancelled is only for its required folders: the user was asked, and said no.</summary>
    private enum Opening
    {
        Opened,
        Failed,
        Cancelled,
    }

    // Counts what was opened or began to: while folders are looked at, the user may open something else, which then wins.
    private int _openings;

    /// <summary>
    /// The one gate for required mounts (Spec 42 §5). Everything that shows a saved world passes it first, while the world shown until then
    /// is untouched and nothing of the new one is loaded or run.
    /// </summary>
    private async Task<bool> MayShowAsync(Guid id, WorldSnapshot world)
    {
        var turn = ++_openings;
        return await _shell.RequireMountsAsync(id, world, () => turn == _openings) && turn == _openings;
    }

    /// <summary>Shows the library; set by the window. Used when the user cancels the world that opens at startup.</summary>
    public Func<Task>? LibraryShower { get; set; }

    private async Task<bool> StartWithLibraryAsync()
    {
        if (CurrentId is null && LibraryShower is { } show)
            await show();
        return CurrentId is not null || New();
    }

    /// <summary>
    /// At startup: imports <paramref name="importPath"/> if given (a file passed on the command line),
    /// else reopens the most recent world, else creates one.
    /// </summary>
    public async Task<bool> StartAsync(string? importPath = null)
    {
        if (Library.IndexWarning is { } warning)
            _shell.World.Diagnostics.Log(DiagnosticSeverity.Warning, Category, warning, _shell.World.WorldId);
        var opening = importPath is null ? Opening.Failed : await TryImportAsync(importPath);
        foreach (var recent in Library.Worlds)
        {
            if (opening != Opening.Failed)
                break;
            opening = await TryOpenAsync(recent.Id);
        }
        return opening switch
        {
            Opening.Opened => true,
            Opening.Cancelled => await StartWithLibraryAsync(),
            _ => New(),
        };
    }

    /// <summary>
    /// At startup with <c>--run</c>. When the world can't be found the editor starts as usual, with the error in the status bar; when its
    /// folders aren't given, with the library.
    /// </summary>
    /// <returns>Whether the world is open.</returns>
    public async Task<bool> StartRunAsync(string target)
    {
        var opening = await TryOpenRunTargetAsync(target);
        if (opening == Opening.Opened)
            return true;
        if (opening == Opening.Cancelled)
        {
            await StartWithLibraryAsync();
            return false;
        }
        var error = _shell.StatusMessage;
        await StartAsync();
        if (!string.IsNullOrEmpty(error))
            _shell.ShowStatus(error, isError: true);
        return false;
    }

    /// <summary>
    /// Opens the world <c>--run</c> names (Spec 3): a library world's ID or title (the most recently
    /// used one when titles repeat), or else a world file, which is imported first.
    /// </summary>
    private async Task<Opening> TryOpenRunTargetAsync(string target)
    {
        if (Guid.TryParse(target, out var id) && Library.Find(id) is { InTrash: false })
            return await TryOpenAsync(id);
        if (Library.Worlds.FirstOrDefault(w => string.Equals(w.Title, target.Trim(), StringComparison.CurrentCultureIgnoreCase)) is { } byTitle)
            return await TryOpenAsync(byTitle.Id);
        if (File.Exists(target))
            return await TryImportAsync(target);
        _shell.ReportError($"No world titled '{target}' in your library, and no such file.");
        return Opening.Failed;
    }

    /// <summary>
    /// Run mode's Reload: drops in-memory changes and re-reads the world's file. Trust stays when the
    /// contents are unchanged, since trust is remembered per contents, and is asked for again when
    /// they changed.
    /// </summary>
    public async Task<bool> ReloadAsync()
    {
        if (CurrentId is not { } id)
            return false;
        LoadedWorld loaded;
        WorldRuntime runtime;
        try
        {
            if (!await MayShowAsync(id, Library.Peek(id).Snapshot) || CurrentId != id)
                return false;
            loaded = Library.Open(id);
            runtime = _environment.Restore(loaded);
        }
        catch (Exception ex) when (ex is WorldLoadException or InvalidWorldException or IOException)
        {
            _shell.ReportError($"Could not reload '{Title}': {FirstLine(ex.Message)}");
            return false;
        }
        Show(id, runtime, Library.IsTrusted(id, loaded.Snapshot), loaded.Metadata.WorkspaceText);
        return true;
    }

    /// <summary>Creates "Untitled world" (or "… 2") in the library, trusted, and opens it.</summary>
    public bool New()
    {
        Leave();
        var world = _environment.CreateWorld();
        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(Library.NextUntitledTitle())));
        Library.Add(world.CaptureSnapshot(), WorldMetadata.Empty, "created", trusted: true, world.Types);
        Show(world.WorldId, world, trusted: true, workspace: "");
        return true;
    }

    /// <summary>Opens a library world; the current one is saved first. On failure the current world stays.</summary>
    /// <returns>False also when the user cancelled choosing its required folders.</returns>
    public async Task<bool> OpenAsync(Guid id) => await TryOpenAsync(id) == Opening.Opened;

    private async Task<Opening> TryOpenAsync(Guid id)
    {
        if (id == CurrentId)
            return Opening.Opened;
        LoadedWorld read;
        try
        {
            read = Library.Peek(id);
            if (ShellViewModel.HasRequiredMounts(read.Snapshot))
            {
                if (!await MayShowAsync(id, read.Snapshot))
                    return Opening.Cancelled;
                read = Library.Peek(id); // the user may have taken a while
            }
        }
        catch (WorldLoadException ex)
        {
            ReportCannotOpen(id, ex);
            return Opening.Failed;
        }
        return Open(id, read) ? Opening.Opened : Opening.Failed;
    }

    private void ReportCannotOpen(Guid id, Exception ex)
    {
        _shell.ReportError($"Could not open '{Library.Find(id)?.Title ?? id.ToString()}': {FirstLine(ex.Message)}");
        _ = _dialogs.ShowErrorAsync("Could not open world", ex.Message);
    }

    /// <summary>Shows a world of the library that passed <see cref="MayShowAsync"/>, or requires no mounts.</summary>
    private bool Open(Guid id, LoadedWorld read)
    {
        LoadedWorld loaded;
        WorldRuntime runtime;
        try
        {
            loaded = Library.Open(id, read);
            runtime = _environment.Restore(loaded);
        }
        catch (Exception ex) when (ex is WorldLoadException or InvalidWorldException)
        {
            ReportCannotOpen(id, ex);
            return false;
        }
        Leave();
        var trusted = Library.IsTrusted(id, loaded.Snapshot);
        Show(id, runtime, trusted, loaded.Metadata.WorkspaceText);
        foreach (var warning in loaded.Warnings)
            runtime.Diagnostics.Log(DiagnosticSeverity.Warning, Category, warning, runtime.WorldId);
        if (Library.TrustLostReason(id, loaded.Snapshot) is { } reason)
            _shell.ShowStatus($"'{Title}' is untrusted again: {reason} Review it, then trust it.", isError: true);
        return true;
    }

    /// <summary>
    /// Opens the library's copy of a sample, creating it the first time. A copy you renamed is left
    /// alone and a fresh one is made.
    /// </summary>
    public Task<bool> OpenSampleAsync(string key = "counter") =>
        OpenSampleAsync(Samples.FirstOrDefault(s => s.Key == key) ?? throw new ArgumentException($"No sample '{key}'.", nameof(key)));

    public async Task<bool> OpenSampleAsync(SampleWorld sample)
    {
        var key = sample.Key;
        if (Library.FindSample(key) is { } existing && existing.Title == sample.Title)
        {
            if (existing.InTrash)
                Library.Restore(existing.Id);
            return await OpenAsync(existing.Id);
        }
        var world = sample.Create(_environment);
        var contents = world.Contents;
        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(sample.Title)));
        var snapshot = world.CaptureSnapshot();
        if (Library.Find(snapshot.WorldId) is not null)
        {
            // The sample's fixed ID is taken by the renamed copy: this copy gets its own.
            world = _environment.Restore(new LoadedWorld(snapshot with { WorldId = Guid.NewGuid() }, world.Types, WorldMetadata.Empty, WorldFormat.CurrentVersion, []));
            snapshot = world.CaptureSnapshot();
        }
        if (!await MayShowAsync(snapshot.WorldId, snapshot))
            return false;
        Leave();
        Library.Add(snapshot, new WorldMetadata(sample.Workspace), $"sample:{key}", trusted: true, world.Types, contents);
        Show(snapshot.WorldId, world, trusted: true, sample.Workspace);
        return true;
    }

    /// <summary>Copies a world file into the library, untrusted, and opens it. It stays in the library when its required folders aren't given.</summary>
    /// <param name="path">File to import; prompts when null.</param>
    public async Task<bool> ImportAsync(string? path = null)
    {
        path ??= await _dialogs.PickOpenPathAsync("Import world", null);
        return path is not null && await TryImportAsync(path) == Opening.Opened;
    }

    private async Task<Opening> TryImportAsync(string path)
    {
        LibraryEntry entry;
        try
        {
            PreparedImport? prepared = null;
            if (!path.EndsWith(WorldFormat.ZipExtension, StringComparison.OrdinalIgnoreCase))
                entry = Library.Import(path);
            else if (await _dialogs.RunWithProgressAsync("Import world", (progress, cancel) => Task.Run(() => prepared = Library.PrepareImport(path, progress, cancel), cancel)))
                entry = Library.FinishImport(prepared!);
            else
                return Opening.Failed;
        }
        catch (Exception ex) when (ex is WorldLoadException or IOException or UnauthorizedAccessException)
        {
            _shell.ReportError($"Could not import {Path.GetFileName(path)}: {FirstLine(ex.Message)}");
            await _dialogs.ShowErrorAsync("Could not import world", ex.Message);
            return Opening.Failed;
        }
        var opened = await TryOpenAsync(entry.Id);
        if (opened == Opening.Cancelled)
            _shell.ShowStatus($"'{entry.Title}' is in your library now, but isn't open: it needs its folders first.");
        if (opened == Opening.Opened)
        {
            _shell.World.Diagnostics.Log(DiagnosticSeverity.Info, Category,
                $"Imported {Path.GetFileName(path)} as '{entry.Title}'. Its behaviors will not run until you trust it.", _shell.World.WorldId);
            await OfferStateAsync(path);
        }
        return opened;
    }

    /// <summary>The state file written beside a world file by Export world with state: same base name, <c>.oworld-state</c>.</summary>
    public static string StateFileBeside(string worldFile)
    {
        return WorldFormat.WithoutExtension(worldFile) + StateFileExtension;
    }

    /// <summary>After an import: a state file beside the world file is offered, and attached to the new world (whatever its ID) when accepted (Spec 32 §3). Checked like any state; it never runs anything.</summary>
    private async Task OfferStateAsync(string worldFile)
    {
        var stateFile = StateFileBeside(worldFile);
        if (!File.Exists(stateFile))
            return;
        try
        {
            var info = _scripting.State.Inspect(stateFile);
            if (!await _dialogs.ConfirmAsync("Import state", $"Import its state too?\n{Path.GetFileName(stateFile)}: {Size(info.Bytes)}, {info.Keys} keys, {info.Tables.Count} tables.", "Import state"))
                return;
            _scripting.State.ImportFrom(stateFile);
            _shell.ShowStatus("Imported the world's state too.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectWorld.Core.WorldException)
        {
            _shell.ReportError($"Could not import the state: {FirstLine(ex.Message)}");
            await _dialogs.ShowErrorAsync("Could not import state", ex.Message);
        }
    }

    /// <summary>
    /// Writes a library world to a file you pick: a world file, or a zip when it has files (Spec 41 §4). The path, or null
    /// when that was cancelled.
    /// </summary>
    public async Task<string?> ExportWorldAsync(Guid id, string title)
    {
        if (!await ConfirmExportAsync(id))
            return null;
        var zip = Library.ExportsAsZip(id);
        if (await _dialogs.PickSavePathAsync(WorldLibrary.ExportFileName(title, zip), null) is not { } picked)
            return null;
        var path = WorldFormat.WithExtension(picked, zip);
        if (!zip)
            Library.Export(id, path);
        else if (!await _dialogs.RunWithProgressAsync("Export world", (progress, cancel) => Task.Run(() => Library.Export(id, path, progress, cancel), cancel)))
            return null;
        return path;
    }

    /// <summary>Saves, then writes a copy of the current world to a file you choose.</summary>
    public async Task<bool> ExportAsync()
    {
        if (CurrentId is not { } id || !SaveNow())
            return false;
        string? path;
        try
        {
            path = await ExportWorldAsync(id, Title);
            if (path is null)
                return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ReportError($"Export failed: {ex.Message}");
            return false;
        }
        // Spec 32 §3: "Include state" is asked only when the world has some. Simplest form: a question after the file is chosen.
        var state = _scripting.State.Info();
        if (state.Exists && (state.Keys > 0 || state.Tables.Count > 0) &&
            await _dialogs.ConfirmAsync("Export world", $"Include its state ({Size(state.Bytes)}) too?\nIt is written beside the world file, with the same name.", "Include state"))
        {
            try
            {
                _scripting.State.ExportTo(StateFileBeside(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectWorld.Core.WorldException)
            {
                _shell.ReportError($"Exporting the state failed: {FirstLine(ex.Message)}");
                return false;
            }
            _shell.ShowStatus($"Exported '{Title}' with its state to {path}.");
            return true;
        }
        _shell.ShowStatus($"Exported '{Title}' to {path}.");
        return true;
    }

    /// <summary>Says once what whoever gets the world should know of it. A world that can't be read here says nothing, and the export itself what is wrong.</summary>
    private async Task<bool> ConfirmExportAsync(Guid id)
    {
        LoadedWorld world;
        try { world = Library.Peek(id); }
        catch (Exception ex) when (ex is WorldLoadException or IOException or UnauthorizedAccessException) { return true; }
        var notes = new List<string>();
        if (NamesTables(world.Snapshot))
            notes.Add("This world has a data map or database queries. They contain the names of tables and columns, but no rows and no secrets.\nCheck that whoever gets the file may know them.");
        if (ComputerDependence.Of(world.Snapshot.Objects.Values, world.Registry).Describe() is { } depends)
            notes.Add(depends);
        return notes.Count == 0 || await _dialogs.ConfirmAsync("Export world", string.Join("\n\n", notes), "Export");
    }

    /// <summary>Whether a world, or an app in it, says what tables a database has (Spec 44 §6).</summary>
    private static bool NamesTables(WorldSnapshot world) =>
        world.Files.Entries.Values.Any(f => f.TypeId == ObjectWorld.Extensibility.Sql.DataMap.TypeId)
        || world.Objects.Values.Any(o => (o.Properties.TryGetValue("sql", out var sql) && sql is StringValue { Value.Length: > 0 }) || (o.App is { } app && NamesTables(app.World)));

    public const string StateFileExtension = ".oworld-state";

    private static string Size(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    /// <summary>The State page's text (Spec 29 §6): size, keys and each table's rows.</summary>
    public string StateSummary()
    {
        var info = _scripting.State.Info();
        if (!info.Exists)
            return "This world has no state yet. Scripts make some with the State object.";
        var lines = new List<string> { $"Size: {Size(info.Bytes)} of {Size(info.MaxBytes)}", $"Keys: {info.Keys}" };
        lines.AddRange(info.Tables.Select(t => $"Table {t.Name}: {t.Rows} rows"));
        return string.Join("\n", lines);
    }

    /// <summary>Shows the state folder with the state file selected; replaced in tests.</summary>
    public Action<string> OpenStateFolder { get; set; } = path =>
    {
        try
        {
            if (OperatingSystem.IsWindows())
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { File.Exists(path) ? "/select," + path : Path.GetDirectoryName(path) ?? path } });
            else if (Path.GetDirectoryName(path) is { } folder)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { folder } });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    };

    /// <summary>
    /// World → World state…: the size and each table's rows, with Clear all, Clear table (each confirmed) and
    /// Open folder (Spec 32 §4). True when something was cleared.
    /// </summary>
    public async Task<bool> ShowStateAsync()
    {
        var info = _scripting.State.Info();
        if (!info.Exists)
        {
            await _dialogs.ShowErrorAsync("World state", StateSummary());
            return false;
        }
        var choices = new List<string> { "Clear all" };
        choices.AddRange(info.Tables.Select(t => $"Clear table {t.Name}"));
        if (_scripting.StatePath is not null)
            choices.Add("Open folder");
        var choice = await _dialogs.ChooseAsync("World state", StateSummary(), choices);
        if (choice == "Open folder" && _scripting.StatePath is { } path)
        {
            OpenStateFolder(path);
            return false;
        }
        if (choice == "Clear all")
        {
            if (!await _dialogs.ConfirmAsync("World state", "Clear all of the world's state? This cannot be undone.", "Clear all"))
                return false;
            _scripting.State.ClearAll();
            _shell.ShowStatus("Cleared the world's state.");
            return true;
        }
        if (choice is not null && choice.StartsWith("Clear table ", StringComparison.Ordinal))
        {
            var table = choice["Clear table ".Length..];
            if (!await _dialogs.ConfirmAsync("World state", $"Clear the table '{table}'? Its rows are removed and this cannot be undone.", "Clear table"))
                return false;
            _scripting.State.ClearTable(table);
            _shell.ShowStatus($"Cleared the table '{table}'.");
            return true;
        }
        return false;
    }

    /// <summary>Writes the world's state to a file you choose (<c>.oworld-state</c>).</summary>
    public async Task<bool> ExportStateAsync(string? path = null)
    {
        if (CurrentId is null)
            return false;
        path ??= await _dialogs.PickSavePathAsync(Path.ChangeExtension(WorldLibrary.ExportFileName(Title), null) + StateFileExtension, null);
        if (path is null)
            return false;
        if (!path.EndsWith(StateFileExtension, StringComparison.OrdinalIgnoreCase))
            path = Path.ChangeExtension(path, null) + StateFileExtension;
        try
        {
            _scripting.State.ExportTo(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectWorld.Core.WorldException)
        {
            _shell.ReportError($"Exporting state failed: {FirstLine(ex.Message)}");
            return false;
        }
        _shell.ShowStatus($"Exported the state of '{Title}' to {path}.");
        return true;
    }

    /// <summary>Replaces the world's state with a state file, after showing its size and date.</summary>
    public async Task<bool> ImportStateAsync(string? path = null)
    {
        if (CurrentId is null)
            return false;
        path ??= await _dialogs.PickOpenPathAsync("Import state", null);
        if (path is null)
            return false;
        try
        {
            var info = _scripting.State.Inspect(path);
            var when = File.GetLastWriteTime(path);
            if (!await _dialogs.ConfirmAsync("Import state",
                    $"Replace this world's state with {Path.GetFileName(path)}?\nSize: {Size(info.Bytes)}, exported {when:g}. {info.Keys} keys, {info.Tables.Count} tables.", "Replace"))
                return false;
            _scripting.State.ImportFrom(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectWorld.Core.WorldException)
        {
            _shell.ReportError($"Could not import state: {FirstLine(ex.Message)}");
            await _dialogs.ShowErrorAsync("Could not import state", ex.Message);
            return false;
        }
        _shell.ShowStatus("Replaced the world's state.");
        return true;
    }

    /// <summary>Saves, then opens a copy titled "&lt;title&gt; copy".</summary>
    public async Task<bool> DuplicateAsync()
    {
        if (CurrentId is not { } id || !SaveNow())
            return false;
        return await DuplicateAsync(id) is { } copy && await OpenAsync(copy.Id);
    }

    /// <summary>
    /// Copies a library world as it was last saved, with its file contents (Spec 41 §3), showing progress when there are any.
    /// Null when that was cancelled or failed, which leaves nothing behind.
    /// </summary>
    public async Task<LibraryEntry?> DuplicateAsync(Guid id)
    {
        try
        {
            if (Library.StoredBytes(id) == 0)
                return Library.Duplicate(id);
            PreparedDuplicate? prepared = null;
            return await _dialogs.RunWithProgressAsync("Duplicate world", (progress, cancel) => Task.Run(() => prepared = Library.PrepareDuplicate(id, progress, cancel), cancel))
                ? Library.FinishDuplicate(prepared!)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldLoadException)
        {
            _shell.ReportError($"Could not duplicate the world: {FirstLine(ex.Message)}");
            return null;
        }
    }

    /// <summary>
    /// Everything that names file contents beyond what is saved (Spec 41 §3): the open world as it is now, what undo can
    /// bring back, and running app instances.
    /// </summary>
    /// <param name="withUndo">False when the world is about to close, and its undo history with it.</param>
    public IReadOnlyList<ContentRef> ContentsInUse(bool withUndo = true) =>
    [
        .. WorldLibrary.NamedContents(_shell.DocumentWorld.CaptureSnapshot()),
        .. withUndo ? _shell.UndoableContents() : [],
        .. _scripting.Apps?.All.SelectMany(i => WorldLibrary.NamedContents(i.World.CaptureSnapshot())) ?? [],
    ];

    /// <summary>Applies this computer's limits on files (Spec 41 §5) to the open world, its app instances and imports.</summary>
    public void SetFileLimits(WorldFileLimits limits)
    {
        Library.FileLimits = limits;
        _shell.DocumentWorld.FileLimits = limits;
        _shell.World.FileLimits = limits;
        foreach (var instance in _scripting.Apps?.All ?? [])
            instance.World.FileLimits = limits;
        OnPropertyChanged(nameof(FilesWarning));
    }

    /// <summary>What to say when the world's files take more than the warning size; null below it.</summary>
    public string? FilesWarning =>
        !_shell.DocumentWorld.IsClosed && _shell.DocumentWorld.Files.TotalBytes is var size && size >= Library.FileLimits.WarnWorldBytes
            ? $"Files: {WorldFileLimits.Describe(size)} of {WorldFileLimits.Describe(Library.FileLimits.MaxWorldBytes)}"
            : null;

    /// <summary>Deletes stored contents that nothing names any more, for the settings page.</summary>
    public Task<CleanUpResult> CleanUpAsync() =>
        CurrentId is { } id && SaveNow() ? Library.CleanUpAsync(id, ContentsInUse()) : Task.FromResult(new CleanUpResult(0, 0, "The world could not be saved first."));

    /// <summary>Recover files… (Spec 41 §3): writes the files of a world, also one that is gone or damaged, to a folder you pick.</summary>
    public async Task<bool> RecoverFilesAsync()
    {
        var found = Library.Recoverable();
        if (found.Count == 0)
        {
            await _dialogs.ShowErrorAsync("Recover files", "No world in this library has files to recover.");
            return false;
        }
        var labels = found.Select(f => $"{f.Title}, {f.FileCount} file{(f.FileCount == 1 ? "" : "s")}, saved {f.SavedAt.ToLocalTime():g}{(f.InLibrary ? "" : " (world is gone)")}").ToList();
        if (await _dialogs.ChooseAsync("Recover files", "Which world's files do you want back? They are copied to a folder you pick; the world isn't changed.", labels) is not { } label
            || await _dialogs.PickFolderPathAsync("Recover files to", null) is not { } folder)
            return false;
        var world = found[labels.IndexOf(label)];
        try
        {
            (string Folder, FileExportResult Result) done = (folder, new FileExportResult(0, []));
            if (!await _dialogs.RunWithProgressAsync("Recover files", (progress, cancel) => Task.Run(() =>
                    done = Library.RecoverFiles(world.WorldId, folder, new Fraction(progress, world.FileCount), cancel), cancel)))
                return false;
            _shell.ShowStatus($"Recovered {done.Result.Written} file{(done.Result.Written == 1 ? "" : "s")} to {done.Folder}.");
            if (done.Result.Problems.Count > 0)
                await _dialogs.ShowErrorAsync("Some files could not be recovered", string.Join('\n', done.Result.Problems.Take(20)));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldLoadException)
        {
            await _dialogs.ShowErrorAsync("Could not recover the files", ex.Message);
            return false;
        }
    }

    private sealed class Fraction(IProgress<double> inner, int total) : IProgress<int>
    {
        public void Report(int value) => inner.Report((double)value / Math.Max(1, total));
    }

    /// <summary>Changes the open world's title (one undo step).</summary>
    public void Rename(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return;
        _shell.CloseAppEditor();
        _shell.Run(new SetPropertyCommand(_shell.World.RootId, PropertyKeys.Title, WorldValue.Of(title.Trim())));
    }

    public async Task<bool> RenameAsync()
    {
        if (await _dialogs.PromptTextAsync("Rename world", "Title", Title) is not { } title || string.IsNullOrWhiteSpace(title))
            return false;
        Rename(title);
        return true;
    }

    /// <summary>
    /// Moves a world to the trash; trashing the open one switches to the most recent other world that requires no mounts, or a new one.
    /// Deleting is no moment to ask for folders.
    /// </summary>
    public void MoveToTrash(Guid id)
    {
        if (id == CurrentId)
        {
            SaveNow();
            if (Library.Worlds.Any(w => w.Id != id && OpenUnasked(w.Id)))
            {
                if (Library.Find(id) is not null) // leaving may have discarded it as an empty untitled world
                    Library.MoveToTrash(id);
            }
            else
            {
                Library.MoveToTrash(id);
                New();
            }
            return;
        }
        Library.MoveToTrash(id);
    }

    private bool OpenUnasked(Guid id)
    {
        try
        {
            var read = Library.Peek(id);
            return !ShellViewModel.HasRequiredMounts(read.Snapshot) && Open(id, read);
        }
        catch (WorldLoadException) { return false; } // it is said when the user opens it
    }

    /// <summary>Earlier versions of the open world, newest first, and then the world as it was before its documents became files.</summary>
    public IReadOnlyList<WorldVersion> Versions => CurrentId is { } id ? [.. Library.Versions(id), .. Library.Originals(id)] : [];

    /// <summary>A version as the list shows it.</summary>
    public static string Describe(WorldVersion version)
    {
        var at = version.SavedAt.ToLocalTime().ToString("f", System.Globalization.CultureInfo.CurrentCulture);
        return version.IsOriginal ? $"Before files ({at})" : at;
    }

    /// <summary>Makes an earlier version current; the version it replaces is kept in history.</summary>
    public async Task<bool> RestoreVersionAsync(WorldVersion version)
    {
        if (CurrentId is not { } id)
            return false;
        try
        {
            if (!await MayShowAsync(id, Library.Peek(version).Snapshot) || CurrentId != id || !SaveNow())
                return false;
            var loaded = Library.RestoreVersion(id, version);
            var runtime = _environment.Restore(loaded);
            Show(id, runtime, Library.IsTrusted(id, loaded.Snapshot), loaded.Metadata.WorkspaceText);
            _shell.ShowStatus($"Restored the version saved {version.SavedAt.ToLocalTime():g}.");
            return true;
        }
        catch (Exception ex) when (ex is WorldLoadException or InvalidWorldException or IOException)
        {
            _shell.ReportError($"Could not restore that version: {FirstLine(ex.Message)}");
            return false;
        }
    }

    // ---------------- Saving ----------------

    /// <summary>
    /// Run mode (Spec 3 §6): nothing is written. Changes stay in memory, autosave and saving on leaving
    /// are off. Turning it off again schedules a normal autosave for the changes made meanwhile.
    /// </summary>
    public bool SavingSuspended
    {
        get => _savingSuspended;
        set
        {
            if (_savingSuspended == value)
                return;
            _savingSuspended = value;
            _autosaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (!value)
                OnContentChanged(null);
        }
    }

    private bool _savingSuspended;

    /// <summary>
    /// Test mounts (Spec 42 §6): saves the world, then shows a copy of it that is never saved, with stand-ins for its folders. False when it
    /// can't be saved, which was said, or there is nothing to test.
    /// </summary>
    internal bool BeginMountTest(TestMountKind kind)
    {
        if (!_shell.DeclaresMounts)
        {
            _shell.ReportError($"This {(_shell.IsEditingApp ? "app" : "world")} asks for no folders, so there are no mounts to test. Add them under Mounts in its settings.");
            return false;
        }
        if (!SaveNow())
            return false;
        SavingSuspended = true;
        _shell.BeginMountTest(kind);
        RaiseTitle();
        return true;
    }

    /// <summary>Back to the world as it was before the test. Saving goes on when run mode ends.</summary>
    internal bool EndMountTest() => _shell.EndMountTest(MarkSaved);

    /// <summary>Writes the open world now (Ctrl+S, autosave, leaving). False when the write failed.</summary>
    public bool SaveNow()
    {
        _autosaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (CurrentId is null || _shell.DocumentWorld.IsClosed || _savingSuspended)
            return true;
        _shell.FlushFileEdits();
        _shell.FlushAppEdits();
        if (!IsDirty && _state == SaveState.Saved)
            return true;
        var world = _shell.DocumentWorld;
        var snapshot = world.CaptureSnapshot();
        var workspace = _scripting.DocumentWorkspaceText;
        try
        {
            Library.Save(snapshot, new WorldMetadata(workspace), world.Types);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _saveError = ex.Message;
            State = SaveState.Failed;
            OnPropertyChanged(nameof(SaveStatus));
            _shell.ReportError($"Could not save '{Title}': {ex.Message}. Your changes are kept and will be saved again on the next change.");
            return false;
        }
        _savedRevision = snapshot.PersistentRevision;
        _savedWorkspace = workspace;
        State = SaveState.Saved;
        RaiseTitle();
        return true;
    }

    /// <summary>
    /// Leaving the open world (switching, closing the app): saves it, or removes it when it is still an
    /// empty untitled world you never used, so trying New leaves nothing behind.
    /// </summary>
    public void Leave()
    {
        if (CurrentId is not { } id || _shell.DocumentWorld.IsClosed || _savingSuspended)
            return;
        _shell.FlushFileEdits(closing: true);
        _shell.FlushAppEdits();
        var entry = Library.Find(id)!;
        var snapshot = _shell.DocumentWorld.CaptureSnapshot();
        if (entry.Origin == "created" && snapshot.Objects.Count <= 2 && snapshot.Files.IsEmpty && _scripting.DocumentWorkspaceText.Length == 0
            && WorldLibrary.TitleOf(snapshot).StartsWith(WorldLibrary.UntitledTitle, StringComparison.Ordinal))
        {
            _autosaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Library.DeletePermanently(id);
            return;
        }
        // Clean-up (Spec 41 §3) runs when the world closes. If it can't, it runs another time.
        if (SaveNow())
            _ = Library.CleanUpAsync(id, ContentsInUse(withUndo: false));
    }

    private void OnContentChanged(WorldChange? change)
    {
        if (change?.Kind == WorldChangeKind.FilesChanged)
            OnPropertyChanged(nameof(FilesWarning));
        var named = NamedBy;
        if (change is { ObjectId: var id } && id == _shell.DocumentWorld.RootId || named != _namedBy)
        {
            _namedBy = named;
            RaiseTitle(); // the title may have changed
        }
        if (!IsDirty || CurrentId is null || _savingSuspended)
            return;
        State = SaveState.Pending;
        _autosaveTimer.Change(_options.AutosaveDelay, Timeout.InfiniteTimeSpan); // restart the countdown
    }

    private void RememberTrust()
    {
        _shell.FlushAppEdits();
        if (CurrentId is { } id && _shell.DocumentWorld.CaptureSnapshot() is var snapshot && !Library.IsTrusted(id, snapshot))
            Library.Trust(id, snapshot);
    }

    private void Show(Guid id, WorldRuntime world, bool trusted, string workspace)
    {
        _openings++;
        _openedId = id;
        world.Contents = Library.Contents(id);
        world.FileLimits = Library.FileLimits;
        _shell.ReplaceWorld(world, trusted);
        _scripting.WorkspaceText = workspace;
        MarkSaved();
    }

    private void MarkSaved()
    {
        _savedRevision = _shell.DocumentWorld.PersistentRevision;
        _savedWorkspace = _scripting.DocumentWorkspaceText;
        _autosaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        State = SaveState.Saved;
        RaiseTitle();
    }

    private void RaiseTitle()
    {
        OnPropertyChanged(nameof(Title));
        _namedBy = NamedBy;
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(CurrentId));
        OnPropertyChanged(nameof(FilesWarning));
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0];

    public void Dispose() => _autosaveTimer.Dispose();
}
