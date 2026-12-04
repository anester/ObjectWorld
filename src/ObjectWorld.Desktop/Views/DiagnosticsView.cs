using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>Shows the current world's diagnostics log, newest first. The log itself is bounded; so is this list.</summary>
public sealed class DiagnosticsView : ListBox
{
    private const int MaxItems = 500;

    private readonly ShellViewModel _shell;
    private readonly ObservableCollection<string> _items = [];
    private DiagnosticsLog? _log;

    // Themes are looked up by exact type: without this the subclass gets no template, so no scrolling.
    protected override Type StyleKeyOverride => typeof(ListBox);

    public DiagnosticsView(ShellViewModel shell)
    {
        _shell = shell;
        ItemsSource = _items;
        shell.WorldReplaced += (_, _) => Attach();
        Attach();
    }

    private void Attach()
    {
        if (_log is not null)
            _log.EntryAdded -= OnEntryAdded;
        _log = _shell.World.Diagnostics;
        _log.EntryAdded += OnEntryAdded;
        _items.Clear();
        foreach (var entry in _log.Entries.Reverse())
            Add(entry);
    }

    // Entries may be logged from background threads.
    private void OnEntryAdded(DiagnosticEntry entry) => Dispatcher.UIThread.Post(() => Add(entry));

    private void Add(DiagnosticEntry entry)
    {
        var where = entry.ObjectId is { } id ? $" [{id.ToString()[..8]}{(entry.Slot is null ? "" : "." + entry.Slot)}]" : "";
        var exception = entry.ExceptionSummary is null ? "" : $" ({entry.ExceptionSummary})";
        _items.Insert(0, $"{entry.Timestamp.ToLocalTime():HH:mm:ss} {entry.Severity,-7} {entry.Category}{where}: {entry.Message}{exception}");
        while (_items.Count > MaxItems)
            _items.RemoveAt(_items.Count - 1);
    }
}
