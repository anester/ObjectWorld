using System.Text.RegularExpressions;

namespace ObjectWorld.Extensibility;

/// <summary>A type of file in a world's file system (Spec 41 §6, SDK 1.10). It says nothing about files on the computer.</summary>
/// <param name="Id">Namespaced and lower case, like <c>vendor.playlist</c>. It is saved with every file of the type.</param>
/// <param name="Name">What people see, e.g. "Playlist".</param>
/// <param name="Extensions">The file extensions it claims, in lower case without the dot.</param>
public sealed record FileTypeDefinition(string Id, string Name, IReadOnlyList<string> Extensions)
{
    /// <summary>An icon name as the host's own icons have; a plain document when it is null or unknown.</summary>
    public string? Icon { get; init; }

    /// <summary>The contents of a new file. Set, it puts the type in the New menu.</summary>
    public Func<byte[]>? Template { get; init; }
}

/// <summary>Collects the file types one extension registers; use <see cref="FileTypeBuilderExtensions.AddFileType"/>.</summary>
public sealed partial class FileTypeRegistrations
{
    private readonly List<FileTypeDefinition> _types = [];

    public IReadOnlyList<FileTypeDefinition> Types => _types;

    public void Add(FileTypeDefinition type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!ValidId().IsMatch(type.Id))
            throw new InvalidOperationException($"The file type ID '{type.Id}' must be lower case letters, digits, '-' and '.'.");
        if (_types.Any(t => t.Id == type.Id))
            throw new InvalidOperationException($"The file type '{type.Id}' is already registered.");
        if (string.IsNullOrWhiteSpace(type.Name))
            throw new InvalidOperationException($"The file type '{type.Id}' needs a name.");
        if (type.Extensions.Count == 0 || type.Extensions.Any(e => !ValidExtension().IsMatch(e)))
            throw new InvalidOperationException($"The file type '{type.Id}' needs file extensions in lower case, without the dot.");
        _types.Add(type);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]*(\\.[a-z0-9][a-z0-9-]*)*$")]
    private static partial Regex ValidId();

    [GeneratedRegex("^[a-z0-9_-]{1,20}$")]
    private static partial Regex ValidExtension();
}

public static class FileTypeBuilderExtensions
{
    /// <summary>
    /// Adds a file type. Its viewer, editor and thumbnail are added with the Avalonia SDK package. The manifest lists the
    /// same type under <c>fileTypes</c>.
    /// </summary>
    public static IExtensionBuilder AddFileType(this IExtensionBuilder builder, FileTypeDefinition type)
    {
        builder.GetFeature<FileTypeRegistrations>().Add(type);
        return builder;
    }
}
