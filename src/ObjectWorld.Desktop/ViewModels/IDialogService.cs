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

    /// <summary>Asks for a line of text, e.g. a new title; null when cancelled.</summary>
    Task<string?> PromptTextAsync(string title, string label, string initial);
}
