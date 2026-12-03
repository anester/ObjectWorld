using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

public sealed record DocumentOptions
{
    /// <summary>How long the world must be idle (no changes) before an autosave is written.</summary>
    public TimeSpan AutosaveIdle { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Where autosaves go. Never the user's saved file.</summary>
    public string RecoveryDirectory { get; init; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObjectWorld", "Recovery");
}

/// <summary>
/// The world as a document: file path, dirty state, save/open/new with unsaved-change prompts,
/// backups and idle autosave. Loading never executes authored source; opened worlds start untrusted.
/// </summary>
public sealed class DocumentViewModel : ObservableObject, IDisposable
{
    private const string Category = "document";

    private readonly ShellViewModel _shell;
    private readonly WorldEnvironment _environment;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldFileStore _store;
    private readonly IDialogService _dialogs;
    private readonly DocumentOptions _options;
    private readonly TimeProvider _time;
    private readonly ITimer _autosaveTimer;
    private string? _filePath;
    private string? _openedFrom;
    private long _savedRevision;
    private string _savedWorkspace = "";
    private bool _isBusy;

    public DocumentViewModel(
        ShellViewModel shell,
        ScriptingViewModel scripting,
        WorldFileStore store,
        IDialogService dialogs,
        DocumentOptions? options = null,
        TimeProvider? time = null,
        WorldEnvironment? environment = null)
    {
        _shell = shell;
        _environment = environment ?? WorldEnvironment.BuiltIn(shell.Dispatcher);
        _scripting = scripting;
        _store = store;
        _dialogs = dialogs;
        _options = options ?? new DocumentOptions();
        _time = time ?? TimeProvider.System;
        _autosaveTimer = _time.CreateTimer(_ => _shell.Dispatcher.Post(AutosaveNow), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        MarkClean();
        shell.WorldChanged += (_, _) => OnContentChanged();
        shell.WorldReplaced += (_, _) => RaiseDirtyChanged();
        scripting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScriptingViewModel.WorkspaceText))
                OnContentChanged();
        };
    }

    public string? FilePath
    {
        get => _filePath;
        private set
        {
            if (SetField(ref _filePath, value))
            {
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public string DisplayName => _filePath is null
        ? _openedFrom is null ? "Untitled" : $"Untitled (recovered from {Path.GetFileName(_openedFrom)})"
        : Path.GetFileName(_filePath);

    /// <summary>True when the world or workspace text has changed since the last save or open.</summary>
    public bool IsDirty => _shell.World.PersistentRevision != _savedRevision || _scripting.WorkspaceText != _savedWorkspace;

    public string WindowTitle => $"{DisplayName}{(IsDirty ? " *" : "")} — ObjectWorld";

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    /// <summary>The recovery file for the current world; distinct from any user-saved file.</summary>
    public string AutosavePath
    {
        get
        {
            var stem = _filePath is null ? "untitled" : Path.GetFileName(_filePath)[..^WorldFormat.FileExtension.Length].Trim('.');
            if (stem.Length == 0)
                stem = "world";
            return Path.Combine(_options.RecoveryDirectory, $"{stem}-{_shell.World.WorldId:N}{WorldFormat.FileExtension}");
        }
    }

    /// <summary>The most recent autosave write, for tests and shutdown.</summary>
    public Task? PendingAutosave { get; private set; }

    // ---------------- Commands ----------------

    public async Task<bool> NewAsync()
    {
        if (!await ConfirmDiscardChangesAsync())
            return false;
        // The prompt may have saved, so this can resume on any thread; world replacement belongs on the owner.
        return await _shell.Dispatcher.InvokeAsync(() =>
        {
            _shell.NewWorld();
            _scripting.WorkspaceText = "";
            _openedFrom = null;
            FilePath = null;
            MarkClean();
            return true;
        });
    }

    /// <summary>Opens a world file. The current world is kept if the file cannot be loaded.</summary>
    /// <param name="path">File to open; prompts when null.</param>
    /// <param name="safeMode">Open with all authored behavior disabled and clocks paused.</param>
    /// <param name="asRecovery">Open a backup or autosave as an untitled copy, so saving never overwrites it.</param>
    public async Task<bool> OpenAsync(string? path = null, bool safeMode = false, bool asRecovery = false)
    {
        if (!await ConfirmDiscardChangesAsync())
            return false;
        path ??= await _dialogs.PickOpenPathAsync(
            asRecovery ? "Open recovery file" : "Open world",
            asRecovery ? _options.RecoveryDirectory : DirectoryOf(_filePath));
        if (path is null)
            return false;

        IsBusy = true;
        try
        {
            LoadedWorld loaded;
            WorldRuntime runtime;
            try
            {
                loaded = await _store.LoadAsync(path);
                runtime = _environment.Restore(loaded);
            }
            catch (Exception ex) when (ex is WorldLoadException or InvalidWorldException)
            {
                // A13: nothing was opened or written; the current world stays as it was.
                await _shell.Dispatcher.InvokeAsync(() =>
                {
                    _shell.ReportError($"Could not open {Path.GetFileName(path)}: {FirstLine(ex.Message)}");
                    return true;
                });
                await _dialogs.ShowErrorAsync("Could not open world", ex.Message);
                return false;
            }

            return await _shell.Dispatcher.InvokeAsync(() =>
            {
                if (safeMode)
                    _scripting.SafeMode = true;
                _shell.ReplaceWorld(runtime, trusted: false);
                _scripting.WorkspaceText = loaded.Metadata.WorkspaceText;
                _store.ResetSaveOrdering(path);
                _openedFrom = asRecovery ? path : null;
                FilePath = asRecovery ? null : path;
                OnPropertyChanged(nameof(DisplayName));
                MarkClean();

                var log = runtime.Diagnostics;
                foreach (var warning in loaded.Warnings)
                    log.Log(DiagnosticSeverity.Warning, Category, warning, runtime.WorldId);
                log.Log(DiagnosticSeverity.Info, Category,
                    $"Opened {Path.GetFileName(path)} (format {loaded.FormatVersion}, {loaded.Snapshot.Objects.Count} objects, {loaded.BehaviorCount} behaviors). " +
                    (loaded.BehaviorCount > 0 ? "Behaviors will not run until you trust this world." : ""),
                    runtime.WorldId);
                return true;
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Opens the built-in counter sample as an untitled world. It is generated by the app itself rather
    /// than read from a file, so it starts trusted.
    /// </summary>
    public async Task<bool> OpenSampleAsync()
    {
        if (!await ConfirmDiscardChangesAsync())
            return false;
        return await _shell.Dispatcher.InvokeAsync(() =>
        {
            _shell.ReplaceWorld(Samples.SampleWorlds.CreateCounterWorld(_environment), trusted: true);
            _scripting.WorkspaceText = Samples.SampleWorlds.CounterWorkspace;
            _openedFrom = null;
            FilePath = null;
            MarkClean();
            return true;
        });
    }

    /// <summary>Opens the <c>.bak</c> kept from the previous save of the current file.</summary>
    public Task<bool> OpenBackupAsync()
    {
        if (_filePath is null || !File.Exists(WorldFileStore.BackupPathFor(_filePath)))
        {
            _shell.ReportError("There is no backup for this world. Backups are created when a saved file is saved again.");
            return Task.FromResult(false);
        }
        return OpenAsync(WorldFileStore.BackupPathFor(_filePath), asRecovery: true);
    }

    /// <summary>Opens an autosave from the recovery folder as an untitled copy.</summary>
    public Task<bool> OpenRecoveryAsync() => OpenAsync(path: null, asRecovery: true);

    public Task<bool> SaveAsync() => _filePath is null ? SaveAsAsync() : SaveToAsync(_filePath);

    public async Task<bool> SaveAsAsync()
    {
        var suggested = (_filePath is null ? "world" : Path.GetFileName(_filePath)[..^WorldFormat.FileExtension.Length]) + WorldFormat.FileExtension;
        var path = await _dialogs.PickSavePathAsync(suggested, DirectoryOf(_filePath));
        if (path is null)
            return false;
        if (!path.EndsWith(WorldFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
            path = Path.ChangeExtension(path, null) + WorldFormat.FileExtension;
        return await SaveToAsync(path);
    }

    private async Task<bool> SaveToAsync(string path)
    {
        // Capture on the dispatcher: the snapshot is consistent and immutable, so it can be written later.
        var (world, snapshot, workspace) = await _shell.Dispatcher.InvokeAsync(() =>
            (_shell.World, _shell.World.CaptureSnapshot(), _scripting.WorkspaceText));

        IsBusy = true;
        try
        {
            await _store.SaveAsync(path, snapshot, new WorldMetadata(workspace), registry: world.Types);
        }
        catch (Exception ex)
        {
            await _shell.Dispatcher.InvokeAsync(() =>
            {
                _shell.ReportError($"Save failed: {ex.Message}. Your changes are still open and unsaved.");
                return true;
            });
            await _dialogs.ShowErrorAsync("Save failed", $"{ex.Message}\n\nThe existing file was left as it was. Your changes are still open and unsaved.");
            return false;
        }
        finally
        {
            IsBusy = false;
        }

        return await _shell.Dispatcher.InvokeAsync(() =>
        {
            if (!ReferenceEquals(world, _shell.World))
                return true; // A different world was opened meanwhile; its state is unaffected.
            var autosave = AutosavePath;
            FilePath = path;
            _openedFrom = null;
            // Only what the snapshot contained is clean; edits made during the save keep the world dirty.
            _savedRevision = snapshot.PersistentRevision;
            _savedWorkspace = workspace;
            RaiseDirtyChanged();
            TryDelete(autosave);
            TryDelete(AutosavePath);
            world.Diagnostics.Log(DiagnosticSeverity.Info, Category, $"Saved {Path.GetFileName(path)}.", world.WorldId);
            return true;
        });
    }

    /// <summary>
    /// Asks what to do with unsaved changes. Returns true when it is fine to replace or close the world.
    /// </summary>
    public async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!IsDirty)
            return true;
        return await _dialogs.ConfirmUnsavedAsync(DisplayName) switch
        {
            UnsavedChoice.Save => await SaveAsync(),
            UnsavedChoice.Discard => true,
            _ => false,
        };
    }

    // ---------------- Dirty tracking and autosave ----------------

    private void MarkClean()
    {
        _savedRevision = _shell.World.PersistentRevision;
        _savedWorkspace = _scripting.WorkspaceText;
        _autosaveTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        RaiseDirtyChanged();
    }

    private void OnContentChanged()
    {
        RaiseDirtyChanged();
        if (IsDirty)
            _autosaveTimer.Change(_options.AutosaveIdle, Timeout.InfiniteTimeSpan); // restart the idle countdown
    }

    private void RaiseDirtyChanged()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void AutosaveNow()
    {
        if (!IsDirty || _shell.World.IsClosed)
            return;
        var world = _shell.World;
        var snapshot = world.CaptureSnapshot();
        var path = AutosavePath;
        PendingAutosave = _store.SaveAsync(path, snapshot, new WorldMetadata(_scripting.WorkspaceText), registry: world.Types)
            .ContinueWith(t =>
            {
                if (t.Exception is { } ex)
                    world.Diagnostics.Log(DiagnosticSeverity.Warning, Category, $"Autosave to {path} failed.", world.WorldId, exception: ex.GetBaseException());
            }, TaskScheduler.Default);
    }

    /// <summary>Call on a clean exit: removes the autosave, which is only needed after a crash.</summary>
    public void OnCleanExit()
    {
        if (!IsDirty)
            TryDelete(AutosavePath);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    private static string? DirectoryOf(string? path) => path is null ? null : Path.GetDirectoryName(path);

    private static string FirstLine(string text) => text.Split('\n', 2)[0];

    public void Dispose() => _autosaveTimer.Dispose();
}
