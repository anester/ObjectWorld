using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.Samples;

/// <summary>
/// The "Docs browser" sample (Spec 11 §6): a Browser docked fill, bookmarks docked left (picking one
/// navigates) and a status line showing the page title. Needs the Browser extension
/// (<c>objectworld.browser</c>). Nothing loads until the world is trusted.
/// </summary>
public static class DocsBrowserSample
{
    public const string Key = "docs-browser";
    public const string Title = "Docs browser sample";
    public const string FileName = "docs-browser.oworld.json";

    public static IReadOnlyList<string> RequiredTypes { get; } = ["browser.browser"];

    /// <summary>The bookmarks; the first is the start page.</summary>
    public static IReadOnlyList<string> Bookmarks { get; } =
    [
        "https://learn.microsoft.com/microsoft-edge/webview2/",
        "https://docs.avaloniaui.net/",
        "https://learn.microsoft.com/dotnet/csharp/",
    ];

    public static readonly string Workspace = """
        // Docs browser sample. Globals: World, Selected, Print, CancellationToken.
        var docs = World.Find<BrowserObject>("Docs");
        Print($"{docs.PageTitle}: {docs.CurrentUrl}");
        """.ReplaceLineEndings("\n");

    private static ObjectId Id(int n) => new(Guid.Parse($"0b1ec704-0000-4000-8000-{n:D12}"));

    public static readonly WorldIdentity Identity = new(Guid.Parse("0b1ec704-0000-4000-8000-000000000000"), Id(1), Id(2));

    public static WorldRuntime Create(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(Identity);
        void Create(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, null, Id(id), props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

        world.ExecuteOrThrow(new SetPropertiesCommand(world.RootId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(Title),
            [PropertyKeys.DesktopSize] = WorldValue.Of(DesktopSizes.Stretch),
        }));
        // Child order is docking order: the status line spans the bottom, the bookmarks sit left of the page.
        Create(10, TypeKeys.Label, "Status",
            (PropertyKeys.Dock, DockModes.Bottom), (PropertyKeys.Height, 24), (PropertyKeys.Margin, 4.0),
            (PropertyKeys.Text, "Trust this world to load pages. Pick a bookmark in interact or run mode."));
        Create(20, TypeKeys.RadioGroup, "Bookmarks",
            (PropertyKeys.Dock, DockModes.Left), (PropertyKeys.Width, 300), (PropertyKeys.Margin, 8.0),
            (PropertyKeys.Items, WorldValue.List(Bookmarks.Select(b => WorldValue.Of(b)))));
        Create(30, "browser.browser", "Docs",
            (PropertyKeys.Dock, DockModes.Fill), (PropertyKeys.Margin, 8.0), ("url", Bookmarks[0]));

        world.ExecuteOrThrow(new BindBehaviorCommand(Id(20), SlotNames.Changed, """
            var bookmarks = World.Get<RadioGroupObject>(Self.Id);
            if (bookmarks.Selected.Length > 0)
                World.Find<BrowserObject>("Docs").Navigate(bookmarks.Selected);
            """.ReplaceLineEndings("\n")));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(30), "Navigated", """
            var page = (MapValue)Event.Data!;
            World.Find<LabelObject>("Status").Text = page.Entries["ok"].AsBool()
                ? $"{page.Entries["title"].AsString()} ({page.Entries["url"].AsString()})"
                : $"Could not load {page.Entries["url"].AsString()} (status {page.Entries["status"].AsInt()})";
            """.ReplaceLineEndings("\n")));
        return world;
    }
}
