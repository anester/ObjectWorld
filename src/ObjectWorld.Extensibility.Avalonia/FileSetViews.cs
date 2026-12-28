using Avalonia.Controls;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// Shows several files at once in one window, such as a player (Spec 43 §6, SDK 1.16). The window belongs to the app and not to a world, so
/// no script learns of the files, also not of those in the user's own folders. Used on the UI thread.
/// </summary>
public interface IFileSetView : IDisposable
{
    Control Control { get; }

    /// <summary>
    /// Shows these files instead of the ones before. They are read when they are needed, which can fail at any time; reading one of a mounted
    /// folder can take long, so not on the UI thread.
    /// </summary>
    void Show(IReadOnlyList<IFileItem> files);
}

/// <param name="Id">Unique within the extension.</param>
/// <param name="Title">The title of the window.</param>
/// <param name="Action">The menu entry for selected files and folders, e.g. "Play".</param>
/// <param name="TypeIds">The file types it is for, all registered by the same extension. Opening one of these files opens this window.</param>
/// <param name="Create">Makes the view when the window opens.</param>
public sealed record FileSetViewDefinition(string Id, string Title, string Action, IReadOnlyList<string> TypeIds, Func<IFileSetView> Create)
{
    public double Width { get; init; } = 440;
    public double Height { get; init; } = 320;
}

/// <summary>Collects one extension's views of several files; use <see cref="FileSetViewBuilderExtensions.AddFileSetView"/>.</summary>
public sealed class FileSetViewRegistrations
{
    public List<FileSetViewDefinition> Views { get; } = [];
}

public static class FileSetViewBuilderExtensions
{
    /// <summary>Opens files of these types, one or more, in one window that is used again for the next ones (SDK 1.16).</summary>
    public static IExtensionBuilder AddFileSetView(this IExtensionBuilder builder, FileSetViewDefinition view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var views = builder.GetFeature<FileSetViewRegistrations>().Views;
        if (views.Any(v => v.Id == view.Id))
            throw new InvalidOperationException($"The file set view '{view.Id}' is already registered.");
        views.Add(view);
        return builder;
    }
}
