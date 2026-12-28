using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Objects made from, or put into, the world's files (Spec 41 §7, §10).</summary>
public sealed partial class ShellViewModel
{
    private const string ImagesFolder = "Images";
    private const string ImageTypeId = "image";

    /// <summary>
    /// Copy into world: the picture an Image shows from the computer becomes a file of the world, and the Image shows that. Only the user
    /// starts this; nothing reads the computer by itself. One undo step.
    /// </summary>
    public async Task<bool> CopyImageIntoWorldAsync(ObjectId image)
    {
        bool Refuse(string why)
        {
            ShowStatus($"Not copied: {why}", isError: true);
            return false;
        }

        var world = _world;
        if (world.TryGetSnapshot(image) is not { TypeKey: TypeKeys.Image } snapshot)
            return false;
        if (ImageView.Resolve(snapshot.GetProperty(PropertyKeys.Path).AsString(), WorldFolder, out var problem) is not { } path)
            return Refuse($"{problem}.");
        var name = System.IO.Path.GetFileName(path);
        if (world.Types.TypeOfFileName?.Invoke(name) is { } type && type != ImageTypeId)
            return Refuse($"'{name}' isn't a picture.");
        ContentRef content;
        try
        {
            var (contents, limit) = (world.Contents, world.FileLimits.MaxFileBytes);
            content = await Task.Run(() =>
            {
                using var stream = File.OpenRead(path);
                return stream.Length <= limit ? contents.Add(stream)
                    : throw new IOException($"'{name}' is {WorldFileLimits.Describe(stream.Length)}; the limit is {WorldFileLimits.Describe(limit)}.");
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldFileException or NotSupportedException)
        {
            return Refuse(ex.Message);
        }
        if (world != _world || world.IsClosed || world.TryGetSnapshot(image) is null)
            return false; // another world, or another image, by now
        var now = DateTimeOffset.UtcNow;
        using var group = History.BeginGroup($"Copy {name} into the world");
        var folder = world.Files.Child(null, ImagesFolder);
        FileId? into = folder is { IsFolder: true } ? folder.Id : null;
        if (folder is null)
        {
            var made = Run(new CreateFolderCommand(null, ImagesFolder, now));
            if (!made.Succeeded)
                return false;
            into = made.FileId;
        }
        var free = WorldPath.FreeName(name, n => world.Files.Child(into, n) is not null);
        if (Run(new CreateFileCommand(into, free, content, ImageTypeId, now)) is not { Succeeded: true, FileId: { } file })
            return false;
        var done = Run(new SetPropertyCommand(image, PropertyKeys.WorldFile, WorldValue.Of(new FileReference(file).ToString()))).Succeeded;
        if (done)
            ShowStatus($"The picture is now {world.Files.PathOf(file)} in this world.");
        return done;
    }

    /// <summary>
    /// Files dragged to the canvas: a picture becomes an Image, a table a Document with an editor, each using the file itself. Others are
    /// left out, and the status line says so. One undo step.
    /// </summary>
    public int AddFiles(IEnumerable<FileId> ids, (double X, double Y) at)
    {
        var made = 0;
        var refused = new List<string>();
        using var group = History.BeginGroup("Add files to the desktop");
        foreach (var id in ids)
        {
            var own = _world.Files.Find(id);
            // While an app is edited, a file of its world is used as the world's; the Files pane shows those then.
            var ofWorld = own is null && IsEditingApp;
            if ((own ?? (ofWorld ? DocumentWorld.Files.Find(id) : null)) is not { IsFolder: false } entry)
                continue;
            var place = (at.X + made * CascadeStep, at.Y + made * CascadeStep);
            var ok = entry.TypeId switch
            {
                ImageTypeId => Add(TypeKeys.Image, place, new SetFile(PropertyKeys.WorldFile, new FileReference(id, ofWorld))),
                Core.Documents.TableFile.TypeId when !ofWorld => AddTable(entry, place),
                Core.Documents.TableFile.TypeId => Add(TypeKeys.DocumentEditor, place, new SetFile(LinkedFileDefinition.FileProperty, new FileReference(id, ofWorld))),
                _ => false,
            };
            if (ok)
                made++;
            else
                refused.Add(entry.Name);
        }
        if (refused.Count > 0)
            ShowStatus($"Only pictures and tables can be put on the desktop, so not: {string.Join(", ", refused.Take(5))}{(refused.Count > 5 ? "…" : "")}.", isError: made == 0);
        return made;
    }

    private readonly record struct SetFile(string Key, FileReference File);

    private bool Add(string type, (double X, double Y) at, SetFile set) =>
        CreateFromPalette(type, at) is { Succeeded: true, ObjectId: { } made } &&
        Run(new SetPropertyCommand(made, set.Key, WorldValue.Of(set.File.ToString()))).Succeeded;

    private bool AddTable(FileEntry entry, (double X, double Y) at)
    {
        // A document that already shows this file is used, rather than a second one beside it.
        var reference = new FileReference(entry.Id).ToString();
        var document = _world.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == TypeKeys.Document && o.GetProperty(LinkedFileDefinition.FileProperty).AsString() == reference)?.Id
            ?? Run(new CreateObjectCommand(TypeKeys.Document, System.IO.Path.GetFileNameWithoutExtension(entry.Name),
                InitialProperties: new Dictionary<string, WorldValue> { [LinkedFileDefinition.FileProperty] = WorldValue.Of(reference) })).ObjectId;
        return document is { } id && CreateFromPalette(TypeKeys.DocumentEditor, at) is { Succeeded: true, ObjectId: { } editor } &&
            Run(new SetReferenceCommand(editor, "document", id)).Succeeded;
    }
}
