using System.Collections.Immutable;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Files;

/// <summary>
/// Makes a type a link to one of the world's files (Spec 41 §10): <see cref="Keys"/> are read from the file and written to it, whoever
/// changes which, and aren't saved in the object. The type needs a <see cref="FileProperty"/> property holding the reference and a
/// runtime-only <see cref="StatusProperty"/> that says why the file can't be used.
/// </summary>
public sealed class LinkedFileDefinition
{
    public const string FileProperty = "file";
    public const string StatusProperty = "fileStatus";

    /// <summary>The folder at the top of the world where a new object's file goes, e.g. <c>Documents</c>.</summary>
    public required string Folder { get; init; }

    /// <summary>The properties that are in the file.</summary>
    public required ImmutableArray<string> Keys { get; init; }

    /// <summary>One of <see cref="Keys"/> that is the file's read-only mark rather than part of its contents.</summary>
    public string? ReadOnlyKey { get; init; }

    /// <summary>
    /// The contents of the file for an object's properties. It also gets the contents the file has now (null for a new file, or when they
    /// can't be read), e.g. to keep the encoding.
    /// </summary>
    /// <remarks>Throw a <see cref="WorldFileException"/> when they can't be stored.</remarks>
    public required Func<IReadOnlyDictionary<string, WorldValue>, byte[]?, byte[]> Write { get; init; }

    /// <summary>The properties a file gives; keys that are left out keep their value.</summary>
    /// <remarks>Throw a <see cref="WorldFileException"/> when the file isn't one this type can show; it is then never written.</remarks>
    public required Func<FileEntry, byte[], IReadOnlyDictionary<string, WorldValue>> Read { get; init; }

    /// <summary>The file extension and type ID the properties need, or null when the file as it is (null: none yet) will do.</summary>
    public required Func<IReadOnlyDictionary<string, WorldValue>, FileEntry?, (string Extension, string TypeId)?> NameFor { get; init; }

    /// <summary>A larger file isn't read.</summary>
    public required long MaxBytes { get; init; }

    /// <summary>Whether a property isn't in the file after all, so it has to be saved in the object. Never, when null.</summary>
    public Func<string, IReadOnlyDictionary<string, WorldValue>, bool>? KeptInObject { get; init; }

    /// <summary>Whether two sets of properties mean the same, when a file may write them another way, e.g. the quotes of a CSV. Equal values, when null.</summary>
    public Func<IReadOnlyDictionary<string, WorldValue>, IReadOnlyDictionary<string, WorldValue>, bool>? SameContents { get; init; }

    /// <summary>Whether saving an object leaves this property out, because its file has it.</summary>
    public bool IsInFile(ObjectSnapshot obj, string key) =>
        Keys.Contains(key) && IsLinked(obj) && KeptInObject?.Invoke(key, obj.Properties) != true;

    /// <summary>Whether the object names a file. One from before there were files doesn't, and holds everything itself.</summary>
    public static bool IsLinked(ObjectSnapshot obj) => Reference(obj) is not null;

    internal static FileReference? Reference(ObjectSnapshot obj) =>
        obj.Properties.TryGetValue(FileProperty, out var value) && value is StringValue text && FileReference.TryParse(text.Value, out var reference) ? reference : null;
}

/// <summary>What an object's linked properties were read from; when the file is something else by now, they are read again.</summary>
public sealed record LinkedFileStamp(ContentRef? Content, string? TypeId, string Extension, bool ReadOnly)
{
    /// <summary>There was no such file.</summary>
    public static readonly LinkedFileStamp Missing = new(null, null, "", false);
}

/// <summary>Keeps linked objects and their files the same. It changes no world itself: callers get new trees and snapshots.</summary>
public sealed class LinkedFiles(TypeRegistry types, IContentStore store, WorldFileLimits limits, DateTimeOffset now)
{
    public static FileEntry? Entry(FileTree tree, ObjectSnapshot obj) =>
        LinkedFileDefinition.Reference(obj) is { OfWorld: false } reference && tree.Find(reference.Id) is { IsFolder: false } entry && !tree.IsDeleted(entry.Id) ? entry : null;

    private static LinkedFileStamp StampOf(FileEntry? entry) =>
        entry is null ? LinkedFileStamp.Missing : new(entry.Content, entry.TypeId, WorldPath.ExtensionOf(entry.Name), entry.ReadOnly);

    /// <summary>Whether the object shows its file as it is now.</summary>
    public static bool IsCurrent(FileTree tree, ObjectSnapshot obj) => obj.LoadedFile == StampOf(Entry(tree, obj));

    /// <summary>The object with its linked properties read from its file. When that can't be done they are empty and its status says why.</summary>
    public ObjectSnapshot Load(FileTree tree, ObjectSnapshot obj)
    {
        var type = types.Get(obj.TypeKey);
        var link = type.LinkedFile!;
        var entry = Entry(tree, obj);
        var (values, problem) = Read(tree, obj, type, link, entry);
        var properties = obj.Properties;
        foreach (var key in link.Keys)
        {
            if (key == link.ReadOnlyKey)
                properties = properties.SetItem(key, WorldValue.Of(entry?.ReadOnly == true));
            else if (problem is not null)
                properties = properties.SetItem(key, type.Properties[key].DefaultValue);
            else if (values.TryGetValue(key, out var value))
                properties = properties.SetItem(key, value);
        }
        return obj with
        {
            Properties = properties.SetItem(LinkedFileDefinition.StatusProperty, WorldValue.Of(problem ?? "")),
            LoadedFile = StampOf(entry),
        };
    }

    private (IReadOnlyDictionary<string, WorldValue> Values, string? Problem) Read(FileTree tree, ObjectSnapshot obj, ObjectTypeDefinition type, LinkedFileDefinition link, FileEntry? entry)
    {
        var none = ImmutableDictionary<string, WorldValue>.Empty;
        if (entry is null)
        {
            var known = LinkedFileDefinition.Reference(obj) is { OfWorld: false } r ? tree.Find(r.Id) : null;
            return (none, known is null ? "Its file is missing." : known.IsFolder ? "Its file is a folder." : $"Its file '{tree.PathOf(known.Id)}' is in the recycle bin.");
        }
        if (entry.Size > link.MaxBytes)
            return (none, $"'{entry.Name}' is {WorldFileLimits.Describe(entry.Size)}, which is too large to show here.");
        try
        {
            var values = new Dictionary<string, WorldValue>();
            foreach (var (key, value) in link.Read(entry, store.ReadAll(entry.Content!.Value, link.MaxBytes)))
            {
                if (type.Properties[key].Validate(value, out var coerced) is { } invalid)
                    return (none, $"'{entry.Name}' can't be shown here: {invalid}");
                values[key] = coerced;
            }
            return (values, null);
        }
        catch (Exception ex) when (ex is WorldFileException or IOException)
        {
            return (none, ex.Message);
        }
    }

    /// <summary>Writes the object's linked properties to its file.</summary>
    /// <param name="changed">The keys that were changed; the others are read again first when the file has changed since.</param>
    /// <returns>Why it was refused, and nothing is changed then; or null.</returns>
    public string? Save(ref FileTree tree, ref ObjectSnapshot obj, IReadOnlyCollection<string> changed, List<FileChange> changes)
    {
        var link = types.Get(obj.TypeKey).LinkedFile!;
        if (!IsCurrent(tree, obj))
        {
            var typed = obj;
            obj = Load(tree, obj);
            obj = obj with { Properties = obj.Properties.SetItems(changed.Select(k => KeyValuePair.Create(k, typed.Properties[k]))) };
        }
        if (obj.Properties[LinkedFileDefinition.StatusProperty].AsString() is { Length: > 0 } problem)
            return $"'{obj.Name ?? obj.TypeKey}' can't be changed: {problem}";

        var entry = Entry(tree, obj)!;
        var next = tree;
        if (changed.Any(k => k != link.ReadOnlyKey))
        {
            if (link.NameFor(obj.Properties, entry) is { } wanted)
            {
                var stem = WorldPath.ExtensionOf(entry.Name) is { Length: > 0 } old ? entry.Name[..^(old.Length + 1)] : entry.Name;
                var name = WorldPath.FreeName($"{stem}.{wanted.Extension}", n => next.Child(entry.ParentId, n) is { } other && other.Id != entry.Id);
                if (Apply(ref next, new RenameFileCommand(entry.Id, name, wanted.TypeId, now), changes) is { } refused)
                    return refused;
            }
            byte[]? current = null;
            try { current = store.ReadAll(entry.Content!.Value, link.MaxBytes); }
            catch (IOException) { }
            if (Contents(link, obj, current, out var content) is { } error || (error = Apply(ref next, new WriteFileCommand(entry.Id, content, now), changes)) is not null)
                return error;
        }
        if (link.ReadOnlyKey is { } key && obj.Properties[key].AsBool() != entry.ReadOnly &&
            Apply(ref next, new SetFileReadOnlyCommand(entry.Id, !entry.ReadOnly, now), changes) is { } locked)
            return locked;
        tree = next;
        obj = obj with { LoadedFile = StampOf(Entry(tree, obj)) };
        return null;
    }

    /// <summary>Gives an object that has no file one, with what is in its properties.</summary>
    /// <returns>Why it was refused, and nothing is changed then; or null.</returns>
    public string? Create(ref FileTree tree, ref ObjectSnapshot obj, List<FileChange> changes)
    {
        var type = types.Get(obj.TypeKey);
        var link = type.LinkedFile!;
        var next = tree;
        var folderName = WorldPath.FreeName(link.Folder, n => next.Child(null, n) is { IsFolder: false });
        if (next.Child(null, folderName) is null && Apply(ref next, new CreateFolderCommand(null, folderName, now, FreeId(next, FolderId(obj.Id))), changes) is { } noFolder)
            return noFolder;
        var folder = next.Child(null, folderName)!.Id;

        var (extension, typeId) = link.NameFor(obj.Properties, null)!.Value;
        var wanted = WorldPath.MakeName(obj.Name, type.DisplayName);
        if (WorldPath.ExtensionOf(wanted) != extension)
            wanted = $"{wanted}.{extension}";
        var name = WorldPath.FreeName(wanted, n => next.Child(folder, n) is not null);
        // The file's ID follows from the object's, so making the same world again gives the same file.
        var id = FreeId(next, new FileId(obj.Id.Value));
        if (Contents(link, obj, null, out var content) is { } error ||
            (error = Apply(ref next, new CreateFileCommand(folder, name, content, typeId, now, id), changes)) is not null)
            return error;
        if (link.ReadOnlyKey is { } key && obj.Properties[key].AsBool() && Apply(ref next, new SetFileReadOnlyCommand(id, true, now), changes) is { } locked)
            return locked;
        tree = next;
        obj = obj with
        {
            Properties = obj.Properties.SetItem(LinkedFileDefinition.FileProperty, WorldValue.Of(new FileReference(id).ToString()))
                .SetItem(LinkedFileDefinition.StatusProperty, WorldValue.Of("")),
            LoadedFile = StampOf(next.Find(id)),
        };
        return null;
    }

    private static FileId FreeId(FileTree tree, FileId wanted) => tree.Find(wanted) is null ? wanted : FileId.New();

    /// <summary>The ID of a folder made for an object's file: the object's with one bit changed, as the file has that itself.</summary>
    private static FileId FolderId(ObjectId id)
    {
        var bytes = id.Value.ToByteArray();
        bytes[^1] ^= 0x80;
        return new FileId(new Guid(bytes));
    }

    private string? Contents(LinkedFileDefinition link, ObjectSnapshot obj, byte[]? current, out ContentRef content)
    {
        content = default;
        try
        {
            var bytes = link.Write(obj.Properties, current);
            if (bytes.Length > link.MaxBytes)
                return $"The contents of '{obj.Name ?? obj.TypeKey}' would be {WorldFileLimits.Describe(bytes.Length)} as a file; at most {WorldFileLimits.Describe(link.MaxBytes)} is allowed. Nothing was changed.";
            // Checked before storing: a refused write must not leave contents behind.
            if (bytes.Length > limits.MaxFileBytes)
                return $"The contents of '{obj.Name ?? obj.TypeKey}' are {WorldFileLimits.Describe(bytes.Length)}; a file can be at most {WorldFileLimits.Describe(limits.MaxFileBytes)} (Settings, World files).";
            content = store.Add(bytes);
            return null;
        }
        catch (Exception ex) when (ex is WorldFileException or IOException)
        {
            return ex.Message;
        }
    }

    private string? Apply(ref FileTree tree, FileCommand command, List<FileChange> changes)
    {
        if (FileCommandApplier.Apply(tree, command, limits, out var next, out var made, out _) is { } error)
            return error;
        tree = next;
        changes.AddRange(made);
        return null;
    }

    /// <summary>
    /// The object without its file but with what was in it, for a copy: that gets a file of its own when it is added to a world. An object
    /// whose file can't be read keeps the reference, so the copy says the same.
    /// </summary>
    public static ObjectSnapshot Detach(ObjectSnapshot obj, TypeRegistry types) =>
        types.TryGet(obj.TypeKey, out var type) && type.LinkedFile is not null && obj.LoadedFile is not null && LinkedFileDefinition.IsLinked(obj) &&
        obj.Properties[LinkedFileDefinition.StatusProperty].AsString().Length == 0
            ? obj with { Properties = obj.Properties.SetItem(LinkedFileDefinition.FileProperty, WorldValue.Of("")), LoadedFile = null }
            : obj;

    /// <summary>
    /// Gives every linked object from before there were files its file (Spec 41 §10), here and in the apps. Nothing in the world runs.
    /// An object whose contents wouldn't come back from a file exactly keeps them itself; <paramref name="kept"/> says which and why.
    /// </summary>
    public WorldSnapshot Convert(WorldSnapshot world, List<string> kept)
    {
        var tree = world.Files;
        var objects = world.Objects;
        // In a fixed order, so numbered names don't depend on chance.
        foreach (var old in world.Objects.Values.Where(NeedsFile).OrderBy(o => o.Name, StringComparer.Ordinal).ThenBy(o => o.Id.Value))
        {
            var (next, obj) = (tree, old);
            var problem = Create(ref next, ref obj, []);
            if (problem is null)
            {
                var link = types.Get(old.TypeKey).LinkedFile!;
                var back = Load(next, obj);
                problem = back.Properties[LinkedFileDefinition.StatusProperty].AsString() is { Length: > 0 } unreadable ? unreadable
                    : link.SameContents?.Invoke(obj.Properties, back.Properties) == true ? null
                    : link.Keys.FirstOrDefault(k => !back.Properties[k].Equals(obj.Properties[k])) is { } different ? $"its {different} would change." : null;
                obj = back;
            }
            if (problem is not null)
            {
                kept.Add($"'{old.Name ?? old.TypeKey}' was not made into a file: {problem}");
                continue;
            }
            tree = next;
            objects = objects.SetItem(obj.Id, obj);
        }
        foreach (var app in world.Objects.Values.Where(o => o.App is { } a && NeedsFiles(a.World, types)))
        {
            var inner = Convert(app.App!.World, kept);
            if (!ReferenceEquals(inner.Objects, app.App.World.Objects))
                objects = objects.SetItem(app.Id, app with { App = app.App with { World = inner } });
        }
        return world with { Objects = objects, Files = tree };
    }

    private bool NeedsFile(ObjectSnapshot obj) => NeedsFile(obj, types);

    private static bool NeedsFile(ObjectSnapshot obj, TypeRegistry types) =>
        types.TryGet(obj.TypeKey, out var type) && type.LinkedFile is not null && !LinkedFileDefinition.IsLinked(obj);

    /// <summary>Whether <see cref="Convert"/> has anything to do.</summary>
    public static bool NeedsFiles(WorldSnapshot world, TypeRegistry types) =>
        world.Objects.Values.Any(o => NeedsFile(o, types) || o.App is { } app && NeedsFiles(app.World, types));
}
