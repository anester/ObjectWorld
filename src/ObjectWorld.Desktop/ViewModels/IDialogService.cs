namespace ObjectWorld.Desktop.ViewModels;

public enum UnsavedChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>User prompts needed by the document workflow; Avalonia in the app, scripted fakes in tests.</summary>
public interface IDialogService
{
    Task<string?> PickOpenPathAsync(string title, string? startDirectory);

    Task<string?> PickSavePathAsync(string suggestedFileName, string? startDirectory);

    Task<UnsavedChoice> ConfirmUnsavedAsync(string documentName);

    Task ShowErrorAsync(string title, string message);
}
