using System.Collections.ObjectModel;
using System.Globalization;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>A row in the library dialog.</summary>
public sealed record LibraryRow(LibraryEntry Entry, bool IsCurrent, string Details)
{
    public string Title => Entry.Title;
}

/// <summary>
/// The library dialog (spec 1b §5): searchable worlds, most recently opened first, and the trash.
/// Actions go through <see cref="DocumentViewModel"/> when they affect the open world.
/// </summary>
public sealed class LibraryViewModel : ObservableObject
{
    private readonly DocumentViewModel _document;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private string _search = "";
    private bool _showTrash;
    private LibraryRow? _selected;

    public LibraryViewModel(DocumentViewModel document, IDialogService dialogs, TimeProvider? time = null)
    {
        _document = document;
        _dialogs = dialogs;
        _time = time ?? TimeProvider.System;
        _document.SaveNow(); // so the open world's title and size are current in the list
        Refresh();
    }

    private WorldLibrary Library => _document.Library;

    public ObservableCollection<LibraryRow> Rows { get; } = [];

    public string SearchText
    {
        get => _search;
        set
        {
            if (SetField(ref _search, value ?? ""))
                Refresh();
        }
    }

    /// <summary>False lists the worlds, true the trash.</summary>
    public bool ShowTrash
    {
        get => _showTrash;
        set
        {
            if (SetField(ref _showTrash, value))
                Refresh();
        }
    }

    public int TrashCount => Library.Trash.Count;

    public LibraryRow? Selected
    {
        get => _selected;
        set => SetField(ref _selected, value);
    }

    /// <summary>Raised when the dialog should close, e.g. after opening or importing a world.</summary>
    public event EventHandler? Done;

    public void Refresh()
    {
        var term = _search.Trim();
        var entries = (_showTrash ? Library.Trash : Library.Worlds)
            .Where(e => term.Length == 0 || e.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase));
        var selectedId = _selected?.Entry.Id;
        Rows.Clear();
        foreach (var entry in entries)
            Rows.Add(new LibraryRow(entry, entry.Id == _document.CurrentId, Describe(entry)));
        Selected = Rows.FirstOrDefault(r => r.Entry.Id == selectedId) ?? Rows.FirstOrDefault();
        OnPropertyChanged(nameof(TrashCount));
    }

    public bool Open(LibraryRow row)
    {
        if (_showTrash)
            return false;
        var opened = _document.Open(row.Entry.Id);
        if (opened)
            Done?.Invoke(this, EventArgs.Empty);
        return opened;
    }

    public async Task<bool> RenameAsync(LibraryRow row)
    {
        if (await _dialogs.PromptTextAsync("Rename world", "Title", row.Title) is not { } title || string.IsNullOrWhiteSpace(title))
            return false;
        if (row.IsCurrent)
        {
            _document.Rename(title);
            _document.SaveNow();
        }
        else
        {
            Library.Rename(row.Entry.Id, title.Trim());
        }
        Refresh();
        return true;
    }

    public async Task<bool> DuplicateAsync(LibraryRow row)
    {
        if (row.IsCurrent)
            _document.SaveNow();
        var copy = await _document.DuplicateAsync(row.Entry.Id);
        Refresh();
        if (copy is not null)
            Selected = Rows.FirstOrDefault(r => r.Entry.Id == copy.Id);
        return copy is not null;
    }

    public Task<bool> RecoverFilesAsync() => _document.RecoverFilesAsync();

    public async Task<bool> ExportAsync(LibraryRow row)
    {
        if (row.IsCurrent)
            _document.SaveNow();
        var path = await _dialogs.PickSavePathAsync(WorldLibrary.ExportFileName(row.Title), null);
        if (path is null)
            return false;
        if (!path.EndsWith(WorldFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
            path = Path.ChangeExtension(path, null) + WorldFormat.FileExtension;
        Library.Export(row.Entry.Id, path);
        return true;
    }

    /// <summary>Moves a world to the trash (the open one too: the app switches to another).</summary>
    public void Delete(LibraryRow row)
    {
        _document.MoveToTrash(row.Entry.Id);
        Refresh();
    }

    public void Restore(LibraryRow row)
    {
        Library.Restore(row.Entry.Id);
        Refresh();
    }

    public async Task<bool> DeletePermanentlyAsync(LibraryRow row)
    {
        if (!await _dialogs.ConfirmAsync("Delete permanently", $"Delete '{row.Title}' and its earlier versions for good? This cannot be undone.", "Delete permanently"))
            return false;
        Library.DeletePermanently(row.Entry.Id);
        Refresh();
        return true;
    }

    public async Task<bool> EmptyTrashAsync()
    {
        if (TrashCount == 0 || !await _dialogs.ConfirmAsync("Empty trash", $"Delete all {TrashCount} worlds in the trash for good? This cannot be undone.", "Empty trash"))
            return false;
        Library.EmptyTrash();
        Refresh();
        return true;
    }

    public async Task<bool> ImportAsync()
    {
        var imported = await _document.ImportAsync();
        if (imported)
            Done?.Invoke(this, EventArgs.Empty);
        else
            Refresh();
        return imported;
    }

    private string Describe(LibraryEntry entry)
    {
        var parts = new List<string>();
        if (entry.InTrash)
            parts.Add($"deleted {Ago(entry.DeletedAt!.Value)}");
        else if (entry.LastOpened is { } opened)
            parts.Add($"opened {Ago(opened)}");
        parts.Add($"{entry.ObjectCount} object{(entry.ObjectCount == 1 ? "" : "s")}");
        parts.Add(entry.Trusted ? "trusted" : "untrusted");
        if (entry.Origin == "imported")
            parts.Add("imported");
        return string.Join(" · ", parts);
    }

    private string Ago(DateTimeOffset at)
    {
        var span = _time.GetUtcNow() - at;
        return span.TotalMinutes < 1 ? "just now"
            : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min ago"
            : span.TotalDays < 1 ? $"{(int)span.TotalHours} h ago"
            : span.TotalDays < 2 ? "yesterday"
            : span.TotalDays < 30 ? $"{(int)span.TotalDays} days ago"
            : at.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
    }
}
