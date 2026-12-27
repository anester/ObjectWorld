using ObjectWorld.Core.Files;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One limit on the settings page, edited as a number in <see cref="Unit"/>.</summary>
public sealed class LimitRow(string label, string unit, double value, double min, double max) : ObservableObject
{
    private double _value = value;

    public string Label { get; } = label;
    public string Unit { get; } = unit;
    public double Min { get; } = min;
    public double Max { get; } = max;

    public double Value
    {
        get => _value;
        set => SetField(ref _value, value);
    }
}

/// <summary>
/// Settings → World files (Spec 41 §5): this computer's limits, and the open world's size, largest files, space used by old
/// versions, Clean up and Check files.
/// </summary>
public sealed class WorldFilesViewModel : ObservableObject
{
    private const double MB = 1024 * 1024;
    private readonly DocumentViewModel _document;
    private readonly UserSettingsStore _settings;
    private readonly Action<WorldFileLimits>? _applied;
    private string _message = "";

    public WorldFilesViewModel(DocumentViewModel document, UserSettingsStore settings, Action<WorldFileLimits>? applied = null)
    {
        (_document, _settings, _applied) = (document, settings, applied);
        var limits = settings.WorldFiles;
        static LimitRow Bytes(string label, long value, (long Min, long Max) range) => new(label, "MB", value / MB, range.Min / MB, range.Max / MB);
        File = Bytes("One file", limits.MaxFileBytes, WorldFileLimits.FileBytesRange);
        World = Bytes("One world", limits.MaxWorldBytes, WorldFileLimits.WorldBytesRange);
        Warning = Bytes("Warn from", limits.WarnWorldBytes, WorldFileLimits.WarnBytesRange);
        Entries = new LimitRow("Entries in a world", "files and folders", limits.MaxEntries, WorldFileLimits.EntriesRange.Min, WorldFileLimits.EntriesRange.Max);
        Editor = Bytes("Open in an editor", limits.MaxEditorBytes, WorldFileLimits.EditorBytesRange);
        Refresh();
    }

    public LimitRow File { get; }
    public LimitRow World { get; }
    public LimitRow Warning { get; }
    public LimitRow Entries { get; }
    public LimitRow Editor { get; }
    public IReadOnlyList<LimitRow> Limits => [File, World, Warning, Entries, Editor];

    /// <summary>The open world's size and what earlier versions add to it.</summary>
    public string Summary { get; private set; } = "";

    public IReadOnlyList<string> Largest { get; private set; } = [];

    /// <summary>What the last action did.</summary>
    public string Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    /// <summary>Saves the limits, each brought into its allowed range, and applies them at once.</summary>
    public void Apply()
    {
        static long Bytes(LimitRow row) => (long)(Math.Clamp(row.Value, row.Min, row.Max) * MB);
        _settings.SetWorldFiles(new WorldFileLimits
        {
            MaxFileBytes = Bytes(File),
            MaxWorldBytes = Bytes(World),
            WarnWorldBytes = Bytes(Warning),
            MaxEntries = (int)Math.Clamp(Entries.Value, Entries.Min, Entries.Max),
            MaxEditorBytes = Bytes(Editor),
        });
        var saved = _settings.WorldFiles;
        (File.Value, World.Value, Warning.Value, Entries.Value, Editor.Value) =
            (saved.MaxFileBytes / MB, saved.MaxWorldBytes / MB, saved.WarnWorldBytes / MB, saved.MaxEntries, saved.MaxEditorBytes / MB);
        _document.SetFileLimits(saved);
        _applied?.Invoke(saved);
        Message = "Saved.";
    }

    public void Refresh()
    {
        if (_document.CurrentId is not { } id)
            return;
        var world = _document.Snapshot;
        var files = world.Files;
        long stored;
        try
        {
            stored = _document.Library.StoredBytes(id);
        }
        catch (ContentStoreException)
        {
            stored = 0;
        }
        var named = WorldLibrary.NamedContents(world).DistinctBy(c => c.Hash).Sum(c => c.Size);
        var bin = files.RecycleBin.SelectMany(e => files.Subtree(e.Id)).Sum(e => e.Size);
        var count = files.Entries.Values.Count(e => !e.IsFolder);
        Summary = $"'{_document.Title}' has {count:N0} file{(count == 1 ? "" : "s")}, {WorldFileLimits.Describe(named)}"
            + (bin > 0 ? $" ({WorldFileLimits.Describe(bin)} in the recycle bin)" : "")
            + $". Earlier versions and undo use {WorldFileLimits.Describe(Math.Max(0, stored - named))} more.";
        Largest = [.. files.Entries.Values.Where(e => !e.IsFolder).OrderByDescending(e => e.Size).Take(10)
            .Select(e => $"{WorldFileLimits.Describe(e.Size)}  {files.PathOf(e.Id)}{(files.IsDeleted(e.Id) ? " (recycle bin)" : "")}")];
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Largest));
    }

    public async Task CleanUpAsync()
    {
        try
        {
            var result = await _document.CleanUpAsync();
            Message = result.Stopped ?? (result.Deleted == 0
                ? "Nothing to clean up: everything stored is in use, by an earlier version perhaps, or less than a day old."
                : $"Removed {result.Deleted:N0} unused content{(result.Deleted == 1 ? "" : "s")}, {WorldFileLimits.Describe(result.Bytes)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = $"Could not clean up: {ex.Message}";
        }
        Refresh();
    }

    public async Task CheckFilesAsync()
    {
        IReadOnlyList<string> problems = [];
        if (_document.CurrentId is not { } id || !await _document.Dialogs.RunWithProgressAsync("Check files", (progress, cancel) =>
                Task.Run(() => problems = WorldLibrary.CheckFiles(_document.Snapshot, _document.Library.Contents(id), progress, cancel), cancel)))
            return;
        Message = problems.Count == 0 ? "All files are as they should be."
            : $"{problems.Count} file{(problems.Count == 1 ? " is" : "s are")} missing or damaged:\n{string.Join('\n', problems.Take(20))}";
    }
}
