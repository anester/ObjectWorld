using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Views;

public sealed class AvaloniaDialogService(Window owner) : IDialogService
{
    private static readonly FilePickerFileType WorldFiles = new("ObjectWorld world") { Patterns = [$"*{WorldFormat.FileExtension}", $"*{WorldFormat.ZipExtension}"] };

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
            DefaultExtension = Extension(suggestedFileName, WorldFormat.ZipExtension, WorldFormat.FileExtension).TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType("ObjectWorld world") { Patterns = [$"*{Extension(suggestedFileName, WorldFormat.ZipExtension, WorldFormat.FileExtension)}"] }],
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolder(startDirectory),
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>What is saved decides whether it is a zip, and the suggested name says it.</summary>
    private static string Extension(string suggested, string zip, string plain) => suggested.EndsWith(zip, StringComparison.OrdinalIgnoreCase) ? zip : plain;

    public async Task<string?> PickAppSavePathAsync(string suggestedFileName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export app",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = Extension(suggestedFileName, AppFiles.ZipExtension, AppFiles.FileExtension).TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType("ObjectWorld app") { Patterns = [$"*{Extension(suggestedFileName, AppFiles.ZipExtension, AppFiles.FileExtension)}"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickMarkdownSavePathAsync(string title, string suggestedFileName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "md",
            FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickFilePathAsync(string title, string? filter, string? startDirectory)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [.. ParseFilter(filter), FilePickerFileTypes.All],
            SuggestedStartLocation = await ExistingFolder(startDirectory),
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderPathAsync(string title, string? startDirectory)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await ExistingFolder(startDirectory),
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    /// <summary><c>Images|*.png;*.jpg|CSV|*.csv</c> → one file type per name|patterns pair.</summary>
    internal static IEnumerable<FilePickerFileType> ParseFilter(string? filter)
    {
        var parts = (filter ?? "").Split('|');
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts[i].Trim().Length > 0 && patterns.Length > 0)
                yield return new FilePickerFileType(parts[i].Trim()) { Patterns = patterns };
        }
    }

    /// <summary>A start folder for path pickers; never created, unlike the world export folder.</summary>
    private async Task<IStorageFolder?> ExistingFolder(string? directory) =>
        directory is not null && Directory.Exists(directory) ? await owner.StorageProvider.TryGetFolderFromPathAsync(directory) : null;

    private async Task<IStorageFolder?> StartFolder(string? directory)
    {
        if (directory is null)
            return null;
        Directory.CreateDirectory(directory);
        return await owner.StorageProvider.TryGetFolderFromPathAsync(directory);
    }

    /// <summary>Shows a small window with a bar and Cancel, but only when the work isn't done quickly.</summary>
    public async Task<bool> RunWithProgressAsync(string title, Func<IProgress<double>, CancellationToken, Task> work)
    {
        using var cancel = new CancellationTokenSource();
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8 };
        var button = new Button { Content = "Cancel", HorizontalAlignment = HorizontalAlignment.Right };
        var window = new Window
        {
            Title = title,
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 14, Children = { new TextBlock { Text = $"{title}…" }, bar, button } },
        };
        var finished = false;
        button.Click += (_, _) => cancel.Cancel();
        window.Closing += (_, e) =>
        {
            // Closing the window cancels; it goes away when the work has stopped.
            if (!finished)
            {
                e.Cancel = true;
                cancel.Cancel();
            }
        };
        var running = work(new Progress<double>(v => bar.Value = v), cancel.Token);
        if (await Task.WhenAny(running, Task.Delay(300)) != running)
            _ = window.ShowDialog(owner);
        try
        {
            await running;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            finished = true;
            if (window.IsVisible)
                window.Close();
        }
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel) =>
        ShowChoiceAsync(title, message, [(confirmLabel, true), ("Cancel", false)], false);

    public Task<string?> ChooseAsync(string title, string message, IReadOnlyList<string> choices) =>
        ShowChoiceAsync<string?>(title, message, [.. choices.Select(c => (c, (string?)c)), ("Close", null)], null);

    public Task<string?> PromptTextAsync(string title, string label, string initial)
    {
        var box = new TextBox { Text = initial, MinWidth = 360 };
        return PromptAsync(title, label, box, box);
    }

    public async Task<string?> PickWorldFileAsync(string title, IReadOnlyList<string> paths, string? current)
    {
        var search = new TextBox { PlaceholderText = "Search" };
        var list = new ListBox { ItemsSource = paths, SelectedItem = current, Height = 280 };
        Avalonia.Automation.AutomationProperties.SetName(search, "Search files");
        Avalonia.Automation.AutomationProperties.SetName(list, "Files");
        search.TextChanged += (_, _) =>
            list.ItemsSource = paths.Where(p => p.Contains(search.Text ?? "", StringComparison.CurrentCultureIgnoreCase)).ToList();
        var ok = new Button { Content = "Choose", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        var none = new TextBlock { Text = "This world has no files that fit here. Import or create one in the Files pane.", TextWrapping = TextWrapping.Wrap, IsVisible = paths.Count == 0 };
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(16),
                Spacing = 10,
                Children = { search, list, none, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } } },
            },
        };
        ok.Click += (_, _) => dialog.Close(list.SelectedItem as string);
        cancel.Click += (_, _) => dialog.Close(null);
        list.DoubleTapped += (_, _) => { if (list.SelectedItem is string path) dialog.Close(path); };
        return await dialog.ShowDialog<string?>(owner);
    }

    public Task<string?> EditMountsAsync(string json) => new MountsDialog(json).ShowDialog<string?>(owner);

    public async Task<bool> AskRequiredMountsAsync(RequiredMountsViewModel mounts)
    {
        // At startup the world is opened before the main window is on the screen, and a dialog needs one to be over.
        if (!owner.IsVisible)
        {
            var shown = new TaskCompletionSource();
            owner.Opened += (_, _) => shown.TrySetResult();
            await shown.Task;
        }
        return await new RequiredMountsDialog(mounts).ShowDialog<bool>(owner);
    }

    public Task<string?> EditFormFieldsAsync(string fieldsJson)
    {
        var dialog = new FormFieldsDialog(fieldsJson);
        return dialog.ShowDialog<string?>(owner);
    }

    public Task<string?> PromptBindingAsync(string title, string label, string initial, Func<string, int, BindingSuggestions?> suggest)
    {
        var view = new BindingPromptView(initial, suggest);
        return PromptAsync(title, label, view, view.Box);
    }

    private async Task<string?> PromptAsync(string title, string label, Control input, TextBox box)
    {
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
                    input,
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
