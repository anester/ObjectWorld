using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.Samples;

/// <summary>
/// The "Music" sample (Spec 43 §7): one small app with a required mount, a search box, a list, a Music player and saved playlists. Needs the
/// Music extension (<c>objectworld.music</c>). The world opens without the folder; the app asks for it when it is launched.
/// </summary>
public static class MusicSample
{
    public const string Key = "music";
    public const string Title = "Music";
    public const string FileName = "music.oworld.json";
    public const string Mount = "Music";

    public static IReadOnlyList<string> RequiredTypes { get; } = ["music.player"];

    /// <summary>Lists what is found. The tracks themselves go to the store: a property that is saved refuses files of a mount.</summary>
    public const string Search = """
        var music = Mounts["Music"];
        var found = new Playlist();
        if (music.IsAvailable)
            await foreach (var file in music.SearchAsync(World.Find<TextBoxObject>("Search").Text.Trim()))
            {
                if (Playlist.IsAudio(file.Name))
                    found.Add(file);
                if (found.Count == 500)
                    break;
            }
        App.Store["found"] = found.ToText();
        World.Find<TextTableObject>("Songs").Csv = "Song,Number\n" + string.Join("\n", found.Tracks.Select((t, i) => $"\"{t.Label.Replace("\"", "\"\"")}\",{i}"));
        World.Find<LabelObject>("Status").Text = !music.IsAvailable ? "The music folder isn't there now."
            : found.Count == 0 ? "No songs found."
            : found.Count == 500 ? "The first 500 songs. Click one to add it."
            : $"Songs: {found.Count}. Click one to add it.";
        """;

    public const string Start = """
        World.Find<DropdownObject>("Saved").Items = App.Store.Keys.Where(k => k.StartsWith("list ")).Select(k => k[5..]).ToList();

        """ + Search;

    public const string Add = """
        var number = (int)((MapValue)Event.Data!).Entries["Number"].AsInt();
        var found = Playlist.Parse(App.Store.Get("found", ""));
        var player = World.Find<MusicPlayerObject>("Player");
        if (number < found.Count)
            player.Playlist.Insert(player.Playlist.Count, found.Tracks[number]);
        World.Find<ListObject>("Found").Selected = ""; // so that the same one can be clicked again
        """;

    public const string PlayAll = """
        var player = World.Find<MusicPlayerObject>("Player");
        player.Load(Playlist.Parse(App.Store.Get("found", "")));
        player.Play();
        """;

    public const string Save = """
        var name = World.Find<TextBoxObject>("Name").Text.Trim();
        var status = World.Find<LabelObject>("Status");
        if (name == "")
        {
            status.Text = "Type a name for the playlist first.";
            return;
        }
        App.Store["list " + name] = World.Find<MusicPlayerObject>("Player").Playlist.ToText();
        var saved = World.Find<DropdownObject>("Saved");
        if (!saved.Items.Contains(name))
            saved.Items = [.. saved.Items, name];
        status.Text = $"Saved as {name}.";
        """;

    public const string Open = """
        var name = World.Find<DropdownObject>("Saved").Selected;
        if (name == "")
            return;
        var player = World.Find<MusicPlayerObject>("Player");
        player.Load(Playlist.Parse(App.Store.Get("list " + name, "")));
        player.Play();
        World.Find<TextBoxObject>("Name").Text = name;
        """;

    private static ObjectId Id(int n) => new(Guid.Parse($"43a70000-0000-4000-8000-{n:D12}"));

    public static readonly WorldIdentity Identity = new(Guid.Parse("43a70000-0000-4000-8000-000000000000"), Id(1), Id(2));

    public static WorldRuntime Create(WorldEnvironment environment)
    {
        const double Width = 700, Height = 440;
        var world = environment.CreateWorld(Identity);
        world.ExecuteOrThrow(new SetPropertiesCommand(world.RootId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(Title),
            [PropertyKeys.DesktopSize] = WorldValue.Of(DesktopSizes.Stretch),
            [PropertyKeys.Taskbar] = WorldValue.Of(true),
        }));
        Create(world, 10, TypeKeys.Note, "Read me", (PropertyKeys.X, 200), (PropertyKeys.Y, 24), (PropertyKeys.Width, 380), (PropertyKeys.Height, 170),
            (PropertyKeys.Text,
                "1. If a yellow banner is showing, trust this world.\n" +
                "2. Switch on Interact mode and double-click Music. It asks for a folder with music, which stays on this computer; the world only has the name.\n" +
                "3. Click songs to add them to the player, and save the playlist under a name.\n" +
                "There is no music in this world."));

        Create(world, 20, TypeKeys.App, "Music", (PropertyKeys.Title, "Music"), (PropertyKeys.Icon, "Play"), (PropertyKeys.SingleInstance, true),
            (PropertyKeys.WindowWidth, Width), (PropertyKeys.WindowHeight, Height),
            (PropertyKeys.Mounts, MountDeclarations.Write([new MountDeclaration { Name = Mount, Purpose = "Songs to play", FileTypes = "mp3, ogg, oga, opus, flac, wav, aif, aiff, m4a, aac, wma", Required = true }])));
        var inner = environment.CreateWorld(new WorldIdentity(Id(2000).Value, Id(1), Id(2)));
        inner.ExecuteOrThrow(new SetPropertiesCommand(inner.RootId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(Title),
            [PropertyKeys.DesktopSize] = WorldValue.Of(DesktopSizes.Stretch),
        }));
        inner.ExecuteOrThrow(new SetPropertiesCommand(inner.DesktopId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Width] = WorldValue.Of(Width),
            [PropertyKeys.Height] = WorldValue.Of(Height),
            [PropertyKeys.MinWidth] = WorldValue.Of(400.0),
            [PropertyKeys.MinHeight] = WorldValue.Of(300.0),
        }));
        Create(inner, 3, TypeKeys.TextBox, "Search", (PropertyKeys.X, 12), (PropertyKeys.Y, 12), (PropertyKeys.Width, 290), (PropertyKeys.Placeholder, "Part of a name, then Enter"));
        Create(inner, 4, TypeKeys.Label, "Status", (PropertyKeys.X, 12), (PropertyKeys.Y, 50), (PropertyKeys.Width, 290), (PropertyKeys.Height, 24), (PropertyKeys.Text, ""));
        Create(inner, 5, TypeKeys.TextTable, "Songs", ("csv", "Song,Number"));
        Create(inner, 6, TypeKeys.List, "Found", (PropertyKeys.X, 12), (PropertyKeys.Y, 78), (PropertyKeys.Width, 290), (PropertyKeys.Height, 268), (PropertyKeys.Column, "Song"));
        inner.ExecuteOrThrow(new SetReferenceCommand(Id(6), "source", Id(5)));
        Create(inner, 7, TypeKeys.Button, "Play all", (PropertyKeys.X, 12), (PropertyKeys.Y, 356), (PropertyKeys.Width, 100), (PropertyKeys.Text, "Play all"));
        Create(inner, 8, "music.player", "Player", (PropertyKeys.X, 314), (PropertyKeys.Y, 12), (PropertyKeys.Width, 372), (PropertyKeys.Height, 334));
        Create(inner, 9, TypeKeys.TextBox, "Name", (PropertyKeys.X, 314), (PropertyKeys.Y, 356), (PropertyKeys.Width, 130), (PropertyKeys.Placeholder, "Playlist name"));
        Create(inner, 10, TypeKeys.Button, "Save", (PropertyKeys.X, 452), (PropertyKeys.Y, 356), (PropertyKeys.Width, 70), (PropertyKeys.Text, "Save"));
        Create(inner, 11, TypeKeys.Dropdown, "Saved", (PropertyKeys.X, 530), (PropertyKeys.Y, 356), (PropertyKeys.Width, 156), (PropertyKeys.Placeholder, "Saved playlists"), (PropertyKeys.Items, WorldValue.List([])));
        Behave(inner, 1, SlotNames.Started, Start);
        Behave(inner, 3, SlotNames.Changed, Search);
        Behave(inner, 6, SlotNames.SelectionChanged, Add);
        Behave(inner, 7, SlotNames.Click, PlayAll);
        Behave(inner, 10, SlotNames.Click, Save);
        Behave(inner, 11, SlotNames.Changed, Open);
        world.ExecuteOrThrow(new SetAppDocumentCommand(Id(20), new AppDocument(inner.CaptureSnapshot())));

        Create(world, 30, TypeKeys.AppLauncher, "Music launcher", (PropertyKeys.X, 24), (PropertyKeys.Y, 24));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(30), BuiltInTypes.LaunchedAppSlot.Name, Id(20)));
        return world;
    }

    private static void Create(WorldRuntime world, int id, string type, string name, params (string Key, object Value)[] properties) =>
        world.ExecuteOrThrow(new CreateObjectCommand(type, name, null, Id(id), properties.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

    private static void Behave(WorldRuntime world, int on, string slot, string source) =>
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(on), slot, source.ReplaceLineEndings("\n")));
}
