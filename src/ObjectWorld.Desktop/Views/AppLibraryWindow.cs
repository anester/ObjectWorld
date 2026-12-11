using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Views;

/// <summary>The app library (Spec 16 §2): the apps saved on this machine, to insert into the open world, import and export.</summary>
public sealed class AppLibraryWindow : Window
{
    private readonly AppSharingViewModel _apps;
    private readonly ListBox _list;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray };
    private readonly Button _insert = new() { Content = "Insert into this world" };
    private readonly Button _export = new() { Content = "Export…" };
    private readonly Button _delete = new() { Content = "Delete" };

    public AppLibraryWindow(AppSharingViewModel apps)
    {
        _apps = apps;
        Title = "App library";
        Width = 520;
        Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(this, "App library");

        _list = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<AppLibraryEntry>((entry, _) => new TextBlock
            {
                Text = $"{entry!.Title}   version {entry.Version}   {(entry.IsOwn ? "saved here" : "imported")}",
            }),
        };
        AutomationProperties.SetName(_list, "Apps");
        var import = new Button { Content = "Import…" };
        var close = new Button { Content = "Close" };
        AutomationProperties.SetName(_insert, "Insert into this world");
        _insert.Click += (_, _) =>
        {
            if (Selected is { } entry && _apps.Insert(entry) is not null)
                Close();
        };
        import.Click += async (_, _) =>
        {
            await _apps.ImportAsync();
            Reload();
        };
        _export.Click += async (_, _) =>
        {
            if (Selected is { } entry)
                await _apps.ExportAsync(entry);
        };
        _delete.Click += (_, _) =>
        {
            if (Selected is { } entry)
            {
                _apps.Library.Delete(entry.AppId);
                Reload();
            }
        };
        close.Click += (_, _) => Close();
        _list.SelectionChanged += (_, _) => UpdateButtons();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { _insert, import, _export, _delete, close } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_message, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                buttons,
                _message,
                new TextBlock { Text = $"Saved in {_apps.Library.Folder}", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 6), [DockPanel.DockProperty] = Dock.Top },
                _list,
            },
        };
        Reload();
    }

    private AppLibraryEntry? Selected => _list.SelectedItem as AppLibraryEntry;

    private void Reload()
    {
        var entries = _apps.Library.List();
        _list.ItemsSource = entries;
        _message.Text = entries.Count == 0 ? "No apps yet. Choose an app and use Save to library in the inspector, or import an app file." : "";
        UpdateButtons();
    }

    private void UpdateButtons() => _insert.IsEnabled = _export.IsEnabled = _delete.IsEnabled = Selected is not null;
}
