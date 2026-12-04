using Avalonia.Input.Platform;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>The window's system clipboard as plain text, for copy and paste of objects.</summary>
public sealed class AvaloniaClipboard(IClipboard clipboard) : IClipboardText
{
    public Task<string?> GetTextAsync() => clipboard.TryGetTextAsync();

    public Task SetTextAsync(string text) => clipboard.SetTextAsync(text);
}
