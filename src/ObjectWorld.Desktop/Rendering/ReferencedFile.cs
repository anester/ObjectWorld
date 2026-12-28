using System.Collections.Immutable;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The file a property of a control names (Spec 41 §2, §9): one of its own world or app, or, in an app, one of the world the app is in, as
/// far as the app may use those. It looks again whenever files, or what is allowed, change.
/// </summary>
internal sealed class ReferencedFile : IDisposable
{
    private readonly IRenderContext _context;
    private readonly WorldRuntime _host;
    private readonly WorldFileAccess _access;
    private readonly Action _changed;
    private string _text = "";

    /// <param name="changed">Called when the file, its contents or what may be done with it changed.</param>
    public ReferencedFile(IRenderContext context, Action changed)
    {
        _context = context;
        _changed = changed;
        _host = (context as ShellViewModel)?.FilesWorld ?? context.World;
        _access = context.World.WorldFiles;
        context.World.Changed += OnWorldChanged;
        _access.Changed += OnHostFilesChanged;
    }

    /// <summary>The world the file is in; null when there is no file to show.</summary>
    public WorldRuntime? World { get; private set; }
    public FileEntry? Entry { get; private set; }
    public bool IsReadOnly { get; private set; }

    /// <summary>Why there is nothing to show; null when there is, or when no file is chosen.</summary>
    public string? Problem { get; private set; }

    /// <returns>Whether anything is different from the last time.</returns>
    public bool Look(string text)
    {
        var before = (World, Entry, IsReadOnly, Problem);
        _text = text;
        (World, Entry, IsReadOnly, Problem) = Find(text);
        return before != (World, Entry, IsReadOnly, Problem);
    }

    private (WorldRuntime?, FileEntry?, bool, string?) Find(string text)
    {
        if (!FileReference.TryParse(text, out var reference))
            return (null, null, false, null);
        var ofHost = reference.OfWorld && !ReferenceEquals(_host, _context.World);
        if (ofHost && _access.Level == FileAccessLevel.None)
            return (null, null, false, "This app may not use the world's files.");
        var world = ofHost ? _host : _context.World;
        return world.Files.Find(reference.Id) is not { IsFolder: false } entry ? (null, null, false, "The file is missing.")
            : world.Files.IsDeleted(entry.Id) ? (null, null, false, $"'{entry.Name}' is in the recycle bin.")
            : (world, entry, ofHost && _access.Level < FileAccessLevel.Full, null);
    }

    /// <summary>Runs a change to the file; one to the host world's goes through what the app may do, looked up at that moment.</summary>
    public CommandResult Run(WorldCommand command)
    {
        if (ReferenceEquals(World, _context.World) || command is not FileCommand file)
            return _context.Run(command);
        try { return _access.Run(file); }
        catch (WorldFileException ex) { return CommandResult.Failure(ex.Message); }
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.FilesChanged)
            LookAgain();
    }

    private void OnHostFilesChanged(ImmutableArray<FileChange> changes, object? by) => LookAgain();

    private void LookAgain()
    {
        if (Look(_text))
            _changed();
    }

    public void Dispose()
    {
        _context.World.Changed -= OnWorldChanged;
        _access.Changed -= OnHostFilesChanged;
    }
}
