using ObjectWorld.Core.Files;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>A file of this computer, already read, for a viewer (Spec 42 §3). It has no world, no path and no way back to the folder.</summary>
public sealed class MountedFileContext(string name, string? typeId, byte[] contents) : HostFileContext
{
    public override string Name => name;
    public override string? TypeId => typeId;
    public override long Size => contents.Length;
    public override bool IsReadOnly => true;
    public override Stream OpenRead() => new MemoryStream(contents, writable: false);

    public override bool Save(byte[] contents, out string? error)
    {
        error = "A file of this computer is only shown here. Copy it into the world to change it.";
        return false;
    }

    public override event EventHandler? Changed { add { } remove { } }
    public override void Dispose() { }
}
