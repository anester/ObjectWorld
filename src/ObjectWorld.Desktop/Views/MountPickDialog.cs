using Avalonia;
using Avalonia.Automation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>A script asks the user to pick a file from a mounted folder (Spec 42 §6): look around, or search, and choose one. Closes with its path, or null.</summary>
public sealed class MountPickDialog : Window
{
    private readonly IMountSource _source;
    private readonly string _name;
    private readonly TextBlock _path = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _up = new() { Content = "Up" };
    private readonly Button _choose = new() { Content = "Choose", MinWidth = 90, IsDefault = true };
    private CancellationTokenSource _loading = new();
    private string _folder = "";

    public MountPickDialog(string name, IMountSource source)
    {
        (_name, _source) = (name, source);
        (Title, Width, Height, WindowStartupLocation) = ($"Choose a file from {name}", 520, 460, WindowStartupLocation.CenterOwner);
        AutomationProperties.SetName(Search, "Search files");
        AutomationProperties.SetName(List, "Files");
        List.ItemTemplate = new FuncDataTemplate<MountRow>((row, _) => row is null ? new TextBlock() : new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Background = Brushes.Transparent,
            Children = { Icons.Create(row.Entry.IsFolder ? "FolderOpen" : "Document", 14), new TextBlock { Text = row.Name }, new TextBlock { Text = row.Where, FontSize = 11, Foreground = Brushes.Gray } },
        });
        Search.TextChanged += (_, _) => Refresh();
        List.SelectionChanged += (_, _) => _choose.IsEnabled = List.SelectedItem is not null;
        List.DoubleTapped += (_, _) => Accept();
        _up.Click += (_, _) => GoTo(_folder.LastIndexOf('/') is >= 0 and var at ? _folder[..at] : "");
        _choose.Click += (_, _) => Accept();
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        Closed += (_, _) => _loading.Cancel();

        var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 6), Children = { Search, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _up, _path } } } };
        _path.VerticalAlignment = VerticalAlignment.Center;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _choose, cancel } };
        DockPanel.SetDock(buttons, Dock.Right);
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { buttons, _status } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { top, foot, List } };
        Refresh();
    }

    public TextBox Search { get; } = new() { PlaceholderText = "Search" };
    public ListBox List { get; } = new();
    public string Status => _status.Text ?? "";

    /// <summary>The last reading of a folder, for tests to wait for.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    private void GoTo(string folder)
    {
        _folder = folder;
        if (string.IsNullOrEmpty(Search.Text))
            Refresh();
        else
            Search.Text = ""; // which refreshes
    }

    /// <summary>Opens the chosen folder, or closes with the chosen file.</summary>
    public void Accept()
    {
        if (List.SelectedItem is not MountRow row)
            return;
        if (row.Entry.IsFolder)
            GoTo(row.Entry.Path);
        else
            Close(row.Entry.Path);
    }

    private void Refresh()
    {
        _loading.Cancel();
        _loading = new CancellationTokenSource();
        Loading = LoadAsync(_loading.Token);
    }

    private async Task LoadAsync(CancellationToken cancel)
    {
        var term = (Search.Text ?? "").Trim();
        var rows = new AvaloniaList<MountRow>();
        List.ItemsSource = rows;
        _choose.IsEnabled = false;
        _up.IsEnabled = _folder.Length > 0 || term.Length > 0;
        _path.Text = term.Length > 0 ? $"Found in {_name}" : string.Join(" / ", _folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Prepend(_name));
        _status.Text = "Reading…";
        try
        {
            await foreach (var page in term.Length > 0 ? _source.SearchAsync(term, cancel) : _source.ListAsync(_folder, cancel))
            {
                if (cancel.IsCancellationRequested)
                    return;
                rows.AddRange(page.Select(e => new MountRow(e, term.Length > 0 && e.Path.LastIndexOf('/') is >= 0 and var at ? e.Path[..at] : "")));
            }
            if (cancel.IsCancellationRequested)
                return;
            var selected = List.SelectedItem;
            List.ItemsSource = rows.OrderByDescending(r => r.Entry.IsFolder).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            List.SelectedItem = selected;
            _status.Text = rows.Count == 1 ? "1 item" : $"{rows.Count:N0} items";
        }
        catch (OperationCanceledException) { }
        catch (IOException ex)
        {
            if (!cancel.IsCancellationRequested)
                _status.Text = ex.Message;
        }
    }
}
