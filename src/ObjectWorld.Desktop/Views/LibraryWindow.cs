using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>Open world… : a searchable list of the library's worlds, and the trash.</summary>
public sealed class LibraryWindow : Window
{
    private readonly LibraryViewModel _library;
    private readonly ListBox _list;
    private readonly StackPanel _worldActions;
    private readonly StackPanel _trashActions;
    private readonly ToggleButton _trashTab;

    public LibraryWindow(LibraryViewModel library)
    {
        _library = library;
        Title = "Worlds";
        Width = 860;
        Height = 520;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var search = new TextBox { PlaceholderText = "Search worlds…", Text = library.SearchText };
        search.TextChanged += (_, _) => library.SearchText = search.Text ?? "";
        var worldsTab = new ToggleButton { Content = Icons.WithText("Document", "Worlds"), IsChecked = true, Margin = new Thickness(8, 0, 0, 0) };
        _trashTab = new ToggleButton { Margin = new Thickness(4, 0, 0, 0) };
        worldsTab.Click += (_, _) => library.ShowTrash = false;
        _trashTab.Click += (_, _) => library.ShowTrash = true;
        var header = new DockPanel
        {
            Margin = new Thickness(12, 12, 12, 8),
            Children = { Docked(_trashTab, Dock.Right), Docked(worldsTab, Dock.Right), search },
        };

        _list = new ListBox
        {
            ItemsSource = library.Rows,
            ItemTemplate = new FuncDataTemplate<LibraryRow>((row, _) => row is null ? new TextBlock() : Row(row)),
            Margin = new Thickness(12, 0),
        };
        _list.SelectionChanged += (_, _) => library.Selected = _list.SelectedItem as LibraryRow;
        _list.DoubleTapped += (_, _) => ActAsync(row => library.OpenAsync(row));
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ActAsync(row => library.OpenAsync(row));
                e.Handled = true;
            }
        };

        _worldActions = Buttons(
            ("Open", "FolderOpen", () => ActAsync(row => library.OpenAsync(row))),
            ("Rename…", "TextT", () => ActAsync(row => library.RenameAsync(row))),
            ("Duplicate", "CopyAdd", () => ActAsync(row => library.DuplicateAsync(row))),
            ("Export…", "Send", () => ActAsync(row => library.ExportAsync(row))),
            ("Delete", "Delete", () => Act(row => library.Delete(row))));
        _trashActions = Buttons(
            ("Restore", "ArrowUndo", () => Act(row => library.Restore(row))),
            ("Delete permanently", "Delete", () => ActAsync(row => library.DeletePermanentlyAsync(row))),
            ("Empty trash", "Delete", () => _ = library.EmptyTrashAsync()));
        var import = new Button { Content = Icons.WithText("ArrowDown", "Import…") };
        ToolTip.SetTip(import, "Bring a world file into your library. It starts untrusted.");
        import.Click += async (_, _) => await library.ImportAsync();
        var recover = new Button { Content = Icons.WithText("FolderOpen", "Recover files…"), Margin = new Thickness(0, 0, 6, 0) };
        ToolTip.SetTip(recover, "Copy the files of a world to a folder, also when the world itself is gone or damaged.");
        recover.Click += async (_, _) => await library.RecoverFilesAsync();
        var footer = new DockPanel
        {
            Margin = new Thickness(12),
            Children = { Docked(import, Dock.Right), Docked(recover, Dock.Right), _worldActions, _trashActions },
        };

        Content = new DockPanel { Children = { Docked(header, Dock.Top), Docked(footer, Dock.Bottom), _list } };

        library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.ShowTrash) or nameof(LibraryViewModel.TrashCount))
                Sync(worldsTab);
            if (e.PropertyName == nameof(LibraryViewModel.Selected) && !ReferenceEquals(_list.SelectedItem, library.Selected))
                _list.SelectedItem = library.Selected;
        };
        library.Done += (_, _) => Close();
        Opened += (_, _) =>
        {
            _list.SelectedItem = library.Selected;
            search.Focus();
        };
        Sync(worldsTab);
    }

    private void Sync(ToggleButton worldsTab)
    {
        worldsTab.IsChecked = !_library.ShowTrash;
        _trashTab.IsChecked = _library.ShowTrash;
        _trashTab.Content = Icons.WithText("Delete", _library.TrashCount > 0 ? $"Trash ({_library.TrashCount})" : "Trash");
        _worldActions.IsVisible = !_library.ShowTrash;
        _trashActions.IsVisible = _library.ShowTrash;
    }

    private static Control Row(LibraryRow row)
    {
        var title = new TextBlock { Text = row.Title, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        if (row.IsCurrent)
            title.Text += "  (open)";
        return new StackPanel
        {
            Margin = new Thickness(2, 4),
            Children =
            {
                title,
                new TextBlock { Text = row.Details, FontSize = 12, Foreground = Brushes.Gray },
            },
        };
    }

    private void Act(Action<LibraryRow> action)
    {
        if (_library.Selected is { } row)
            action(row);
    }

    private async void ActAsync(Func<LibraryRow, Task<bool>> action)
    {
        if (_library.Selected is { } row)
            await action(row);
    }

    private static StackPanel Buttons(params (string Label, string Icon, Action Click)[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var (label, icon, click) in buttons)
        {
            var button = new Button { Content = Icons.WithText(icon, label), Tag = label };
            button.Click += (_, _) => click();
            panel.Children.Add(button);
        }
        return panel;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}
