using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Views;

public sealed class AvaloniaDialogService(Window owner) : IDialogService
{
    private static readonly FilePickerFileType WorldFiles = new("ObjectWorld world") { Patterns = [$"*{WorldFormat.FileExtension}"] };

    public async Task<string?> PickOpenPathAsync(string title, string? startDirectory)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [WorldFiles, FilePickerFileTypes.All],
            SuggestedStartLocation = await StartFolder(startDirectory),
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickSavePathAsync(string suggestedFileName, string? startDirectory)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export world",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = WorldFormat.FileExtension.TrimStart('.'),
            FileTypeChoices = [WorldFiles],
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolder(startDirectory),
        });
        return file?.TryGetLocalPath();
    }

    private async Task<IStorageFolder?> StartFolder(string? directory)
    {
        if (directory is null)
            return null;
        Directory.CreateDirectory(directory);
        return await owner.StorageProvider.TryGetFolderFromPathAsync(directory);
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        ShowChoiceAsync(title, message, [(confirmLabel, true), ("Cancel", false)], false);

    public async Task<string?> PromptTextAsync(string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 360 };
        var ok = new Button { Content = "OK", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = label },
                    box,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
                },
            },
        };
        ok.Click += (_, _) => dialog.Close(box.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        return await dialog.ShowDialog<string?>(owner);
    }

    public Task ShowErrorAsync(string title, string message) =>
        ShowChoiceAsync(title, message, [("OK", true)], true);

    private async Task<T> ShowChoiceAsync<T>(string title, string message, (string Label, T Value)[] choices, T dismissed)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (label, value) in choices)
        {
            var button = new Button { Content = label, MinWidth = 90 };
            button.Click += (_, _) => dialog.Close(value);
            buttons.Children.Add(button);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 16,
            Children =
            {
                new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxHeight = 400 },
                buttons,
            },
        };

        var result = await dialog.ShowDialog<object?>(owner);
        return result is T chosen ? chosen : dismissed;
    }
}
