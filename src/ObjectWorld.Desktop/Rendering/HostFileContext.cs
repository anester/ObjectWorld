using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>What the app's own viewers use beside <see cref="IFileContext"/>. Extensions get no more than the interface.</summary>
public abstract class HostFileContext : IFileContext, IDisposable
{
    public abstract string Name { get; }
    public abstract string? TypeId { get; }
    public abstract long Size { get; }
    public abstract bool IsReadOnly { get; }
    public abstract Stream OpenRead();
    public abstract bool Save(byte[] contents, out string? error);
    public abstract event EventHandler? Changed;

    /// <inheritdoc cref="IFileContext.World"/>
    public virtual WorldRuntime? World => null;

    /// <summary>The largest file a text or table editor opens.</summary>
    public virtual long MaxEditorBytes => WorldFileLimits.Default.MaxEditorBytes;

    /// <summary>Opens a web link the user clicked; without it links do nothing.</summary>
    public Action<string>? OpenUrl { get; init; }

    /// <summary>The text model every editor of this file shares. Dispose what is returned to let go of it.</summary>
    public virtual TextFileModel ShareText() => new(this);

    /// <summary>Makes a file in the same folder, with a free name, and opens it. Null, or why it was refused.</summary>
    public virtual string? CreateBeside(string name, string typeId, byte[] contents) => "A file can't be made here.";

    /// <summary>All of the file. Null, with the reason, when it is too large for an editor or can't be read.</summary>
    public byte[]? ReadForEditor(out string? error)
    {
        if (Size > MaxEditorBytes)
        {
            error = $"'{Name}' is {WorldFileLimits.Describe(Size)}; an editor opens at most {WorldFileLimits.Describe(MaxEditorBytes)} (Settings, World files). It can still be exported.";
            return null;
        }
        try
        {
            error = null;
            using var stream = OpenRead();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"'{Name}' can't be read: {ex.Message}";
            return null;
        }
    }

    public abstract void Dispose();
}
