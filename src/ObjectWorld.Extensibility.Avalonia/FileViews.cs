using Avalonia.Controls;
using Avalonia.Media;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// The file a viewer or editor shows (Spec 41 §6, SDK 1.10): one in the world, or in a mounted folder. It never says where on the
/// computer the contents are. Use it on the UI thread, except for reading the stream.
/// </summary>
public interface IFileContext
{
    string Name { get; }

    /// <summary>The file type's ID; null for a file of no known type.</summary>
    string? TypeId { get; }

    long Size { get; }

    /// <summary>True when <see cref="Save"/> is refused: a read-only file, folder or world, or a viewer.</summary>
    bool IsReadOnly { get; }

    /// <summary>The contents now: a seekable stream the caller disposes. Later changes to the file don't affect it.</summary>
    /// <exception cref="IOException">The contents are missing or damaged.</exception>
    Stream OpenRead();

    /// <summary>Replaces the contents. False when that was refused; <paramref name="error"/> says why, and nothing changed.</summary>
    bool Save(byte[] contents, out string? error);

    /// <summary>
    /// The world the file is in, for a view that works with its objects (SDK 1.13); null for a file outside a world and for thumbnails.
    /// Change the file with <see cref="Save"/> only.
    /// </summary>
    WorldRuntime? World => null;

    /// <summary>
    /// Makes another file in the same folder, with a number in its name when that is taken, and opens it (SDK 1.11). For converting a
    /// file to another type, for example.
    /// </summary>
    /// <returns>Null when it was made, or why not.</returns>
    string? CreateBeside(string name, string typeId, byte[] contents) => "A file can't be made here.";

    /// <summary>The name, contents or read-only setting changed, whoever did it (also <see cref="Save"/>).</summary>
    event EventHandler? Changed;
}

/// <summary>Collects what one extension shows files with; use <see cref="FileViewBuilderExtensions"/>.</summary>
public sealed class FileViewRegistrations
{
    public Dictionary<string, Func<IFileContext, Control>> Viewers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Func<IFileContext, Control>> Editors { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Func<IFileContext, int, CancellationToken, IImage?>> Thumbnails { get; } = new(StringComparer.Ordinal);
}

public static class FileViewBuilderExtensions
{
    /// <summary>Shows files of a type this extension registered. The control is disposed, if it can be, when the file is closed.</summary>
    public static IExtensionBuilder AddFileViewer(this IExtensionBuilder builder, string typeId, Func<IFileContext, Control> create)
    {
        builder.GetFeature<FileViewRegistrations>().Viewers.Add(typeId, create);
        return builder;
    }

    /// <summary>Edits files of a type this extension registered; used instead of the viewer when the file can be changed.</summary>
    public static IExtensionBuilder AddFileEditor(this IExtensionBuilder builder, string typeId, Func<IFileContext, Control> create)
    {
        builder.GetFeature<FileViewRegistrations>().Editors.Add(typeId, create);
        return builder;
    }

    /// <summary>
    /// Makes a small picture of a file, at most the given number of pixels wide and high. Called on a background thread;
    /// null or an exception gives the type's icon.
    /// </summary>
    public static IExtensionBuilder AddFileThumbnail(this IExtensionBuilder builder, string typeId, Func<IFileContext, int, CancellationToken, IImage?> create)
    {
        builder.GetFeature<FileViewRegistrations>().Thumbnails.Add(typeId, create);
        return builder;
    }
}
