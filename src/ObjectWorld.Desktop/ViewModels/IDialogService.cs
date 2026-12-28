using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>User prompts needed by the document workflow; Avalonia in the app, scripted fakes in tests.</summary>
public interface IDialogService
{
    /// <summary>Picks a world file to import.</summary>
    Task<string?> PickOpenPathAsync(string title, string? startDirectory);

    /// <summary>Picks where to export a world.</summary>
    Task<string?> PickSavePathAsync(string suggestedFileName, string? startDirectory);

    Task ShowErrorAsync(string title, string message);

    /// <summary>A yes/no question, e.g. before deleting permanently. True means go ahead.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);

    /// <summary>Shows a message with a button per choice plus Close; returns the chosen label, or null for Close. Hosts without it answer null.</summary>
    Task<string?> ChooseAsync(string title, string message, IReadOnlyList<string> choices) => Task.FromResult<string?>(null);

    /// <summary>Edits a form's fields (Spec 40.20): the fields as JSON in, the new JSON out, or null when cancelled.</summary>
    Task<string?> EditFormFieldsAsync(string fieldsJson) => Task.FromResult<string?>(null);

    /// <summary>Edits the folders a world or app asks for (Spec 42 §4): the property's JSON in, the new one out, or null when cancelled.</summary>
    Task<string?> EditMountsAsync(string json) => Task.FromResult<string?>(null);

    /// <summary>Asks for the folders a world or app can't do without (Spec 42 §5). True when the user goes on, false when cancelled.</summary>
    Task<bool> AskRequiredMountsAsync(RequiredMountsViewModel mounts) => Task.FromResult(false);

    /// <summary>Asks for a line of text, e.g. a new title; null when cancelled.</summary>
    Task<string?> PromptTextAsync(string title, string label, string initial);

    /// <summary>Asks for a binding, offering what can be written at the caret (Spec 22 §1).</summary>
    Task<string?> PromptBindingAsync(string title, string label, string initial, Func<string, int, BindingSuggestions?> suggest) =>
        PromptTextAsync(title, label, initial);

    /// <summary>Picks any existing file, e.g. for a path property; <paramref name="filter"/> as in <c>PropertyDefinition.FileFilter</c>.</summary>
    Task<string?> PickFilePathAsync(string title, string? filter, string? startDirectory);

    /// <summary>Picks where to save a Markdown file, e.g. for Help → Export help….</summary>
    Task<string?> PickMarkdownSavePathAsync(string title, string suggestedFileName);

    /// <summary>Picks where to save an app file (<c>.oapp.json</c>), e.g. for the app library's Export….</summary>
    Task<string?> PickAppSavePathAsync(string suggestedFileName);

    /// <summary>
    /// Runs something slow while showing how far it is, with a Cancel button. False when it was cancelled;
    /// what goes wrong in it is thrown here. Hosts without it just run it.
    /// </summary>
    async Task<bool> RunWithProgressAsync(string title, Func<IProgress<double>, CancellationToken, Task> work)
    {
        await work(new Progress<double>(), CancellationToken.None);
        return true;
    }

    /// <summary>Picks one of the world's files from their paths; null when cancelled. Hosts without it answer null.</summary>
    Task<string?> PickWorldFileAsync(string title, IReadOnlyList<string> paths, string? current) => Task.FromResult<string?>(null);

    /// <summary>Picks an existing folder.</summary>
    Task<string?> PickFolderPathAsync(string title, string? startDirectory);
}
