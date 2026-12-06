using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.Samples;

/// <summary>
/// The "Photo folder" sample (spec 7 §10): a Folder of pictures, a List of its files and an Image
/// that shows the selected one. Needs the Files extension (<c>objectworld.files</c>).
/// </summary>
public static class PhotoFolderSample
{
    public const string Key = "photos";
    public const string Title = "Photo folder sample";

    /// <summary>Where the sample looks. Variables are expanded on use, so this works on any machine.</summary>
    public const string DefaultFolder = @"%USERPROFILE%\Pictures";

    public static IReadOnlyList<string> RequiredTypes { get; } = ["files.folder"];

    public static readonly string Workspace = """
        // Photo folder sample. Globals: World, Selected, Print, CancellationToken.
        var photos = World.Find<FolderObject>("Photos");
        foreach (var file in photos.Files())
            Print($"{file.Name}  {file.Size / 1024.0:0.#} KB");
        """.ReplaceLineEndings("\n");

    private static ObjectId Id(int n) => new(Guid.Parse($"0b1ec703-0000-4000-8000-{n:D12}"));

    public static readonly WorldIdentity Identity = new(Guid.Parse("0b1ec703-0000-4000-8000-000000000000"), Id(1), Id(2));

    public static WorldRuntime Create(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(Identity);
        void Create(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, null, Id(id), props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of(Title)));
        Create(10, TypeKeys.Note, "Read me",
            (PropertyKeys.X, 30), (PropertyKeys.Y, 20), (PropertyKeys.Width, 600), (PropertyKeys.Height, 80),
            (PropertyKeys.Text,
                "Trust this world to list your Pictures folder; nothing is read before that, and nothing is ever written.\n" +
                "Select the Photos object to point it at another folder. Then, in Interact mode, pick a file to show it."));
        Create(20, "files.folder", "Photos",
            ("path", DefaultFolder), ("pattern", "*.png;*.jpg;*.jpeg;*.gif;*.bmp"), ("maxItems", 500), ("watch", true), ("autoRun", true));
        Create(30, TypeKeys.List, "Photo list",
            (PropertyKeys.X, 30), (PropertyKeys.Y, 120), (PropertyKeys.Width, 220), (PropertyKeys.Height, 360), (PropertyKeys.Column, "name"));
        Create(40, TypeKeys.Image, "Photo",
            (PropertyKeys.X, 270), (PropertyKeys.Y, 120), (PropertyKeys.Width, 360), (PropertyKeys.Height, 360));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(30), "source", Id(20)));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(30), "image", Id(40)));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), SlotNames.SelectionChanged, """
            var list = World.Get<ListObject>(Self.Id);
            var folder = World.Get<FolderObject>(Self.GetReference("source"));
            World.Get<ImageObject>(Self.GetReference("image")).Path =
                list.Selected.Length == 0 ? "" : System.IO.Path.Combine(folder.Path, list.Selected);
            """.ReplaceLineEndings("\n")));
        return world;
    }
}
