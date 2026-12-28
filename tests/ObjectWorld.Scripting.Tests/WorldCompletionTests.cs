using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 4 §7: names from the world inside strings passed to attributed parameters.</summary>
public sealed class WorldCompletionTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private readonly ScriptingFixture _f = new();
    private readonly ScriptLanguageService _service = new(Compiler);

    public WorldCompletionTests()
    {
        _f.World.Create<LabelObject>("Title");
        _f.World.Create<LabelObject>("Total \"due\"");
        _f.World.Create<ButtonObject>("Go");
    }

    public void Dispose()
    {
        _service.Dispose();
        _f.Dispose();
    }

    private WorldCompletionContext Context(ObjectId? self = null) =>
        new(_f.World.CaptureSnapshot(), _f.World.Types, _f.World.Handles, ["ApiKey", "DbPassword"], self);

    /// <summary>The list at the '|' in <paramref name="marked"/>.</summary>
    private async Task<ScriptCompletionList> At<TGlobals>(string marked, WorldCompletionContext? context = null)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        var text = marked.Remove(caret, 1);
        var document = _service.Open<TGlobals>();
        return await _service.GetCompletionsAsync(document, text, caret, world: context ?? Context());
    }

    private static string[] Names(ScriptCompletionList list) => [.. list.Items.Select(i => i.DisplayText)];

    [Fact]
    public async Task Find_OffersEveryNamedObject()
    {
        var names = Names(await At<WorkspaceGlobals>("World.Find(\"|\")"));
        Assert.Contains("Title", names);
        Assert.Contains("Go", names);
        Assert.Contains("Total \"due\"", names);
    }

    [Fact]
    public async Task FindOfT_FiltersToTheHandleType()
    {
        var names = Names(await At<WorkspaceGlobals>("var l = World.Find<LabelObject>(\"T|"));
        Assert.Contains("Title", names);
        Assert.DoesNotContain("Go", names);

        // ObjectHandle is every object's base, so nothing is filtered out.
        Assert.Contains("Go", Names(await At<WorkspaceGlobals>("World.FindAll(\"|\")")));
    }

    [Fact]
    public async Task Mounts_OffersTheDeclaredNames()
    {
        var context = Context() with { Mounts = ["Pictures", "Music"] };
        Assert.Equal(["Music", "Pictures"], Names(await At<WorkspaceGlobals>("Mounts[\"|\"]", context)));
        Assert.Equal(["Music", "Pictures"], Names(await At<BehaviorGlobals>("var m = Mounts[\"Pi|", context)));
        Assert.DoesNotContain("Music", Names(await At<WorkspaceGlobals>("new Dictionary<string, int>()[\"|\"]", context)));
        Assert.DoesNotContain("Music", Names(await At<WorkspaceGlobals>("Mounts[\"|\"]"))); // none are declared
    }

    [Fact]
    public async Task TheSpan_IsTheStringContents_AndAcceptingEscapesTheName()
    {
        var text = "World.Find<LabelObject>(\"Ti\").Text";
        var document = _service.Open<WorkspaceGlobals>();
        var list = await _service.GetCompletionsAsync(document, text, 27, world: Context());
        Assert.Equal((25, 2), (list.SpanStart, list.SpanLength));

        var quoted = list.Items.Single(i => i.DisplayText == "Total \"due\"");
        var change = await _service.GetChangeAsync(document, text, quoted);
        Assert.Equal((25, 2, "Total \\\"due\\\""), change);
        Assert.Contains("label", await _service.GetDescriptionAsync(document, text, quoted));

        var verbatim = await _service.GetCompletionsAsync(document, "World.Find(@\"", 13, world: Context());
        var change2 = await _service.GetChangeAsync(document, "World.Find(@\"", verbatim.Items.Single(i => i.DisplayText.StartsWith("Total", StringComparison.Ordinal)));
        Assert.Equal("Total \"\"due\"\"", change2.NewText);
    }

    [Fact]
    public async Task PropertyKeys_ComeFromTheHandlesType_OrTheResolvedObject()
    {
        var typed = await At<WorkspaceGlobals>("World.Find<LabelObject>(\"Title\").GetProperty(\"|\")");
        Assert.Contains("text", Names(typed));
        Assert.DoesNotContain("checked", Names(typed));

        // An untyped handle from a literal Find, through a variable.
        var resolved = Names(await At<WorkspaceGlobals>("var b = World.Find(\"Go\");\nb.SetProperty(\"|\", 1);"));
        Assert.Contains("text", resolved);

        // Self stands for the behavior's own object.
        var go = _f.World.Find("Go").Id;
        Assert.NotEmpty(Names(await At<BehaviorGlobals>("Self.GetProperty(\"|\")", Context(go))));
        Assert.Empty(Names(await At<BehaviorGlobals>("Self.GetProperty(\"|\")")));
    }

    [Fact]
    public async Task Secrets_OfferNamesOnly()
    {
        var list = await At<WorkspaceGlobals>("Secrets.Get(\"|\")");
        Assert.Equal(["ApiKey", "DbPassword"], Names(list));
        Assert.Equal(["ApiKey", "DbPassword"], Names(await At<BehaviorGlobals>("if (Secrets.Has(name: \"|\")) {}")));
    }

    [Fact]
    public async Task DockValues_AreOfferedWhenAssigningDock() // Spec 9 §6
    {
        Assert.Equal(["none", "fill", "left", "right", "top", "bottom", "center"],
            Names(await At<WorkspaceGlobals>("World.Find<LabelObject>(\"Title\").Dock = \"|\";")));
        Assert.Contains("stretch", Names(await At<WorkspaceGlobals>("World.Get<WorldObject>(World.Root.Id).DesktopSize = \"|")));
        // Assigning a plain string property offers nothing.
        Assert.Empty((await At<WorkspaceGlobals>("World.Find<LabelObject>(\"Title\").Text = \"|\";")).Items);
    }

    [Fact]
    public async Task OtherStrings_FallBackToRoslyn()
    {
        Assert.Empty((await At<WorkspaceGlobals>("Print(\"|\")")).Items);
        Assert.Empty((await At<WorkspaceGlobals>("var s = \"|\";")).Items);
        // Outside the quotes the ordinary list applies.
        Assert.Contains("Find", Names(await At<WorkspaceGlobals>("World.|")));
    }

    [Fact]
    public async Task World_OffersCloneAndMoveTo()
    {
        Assert.Contains("Clone", Names(await At<WorkspaceGlobals>("World.|")));
        Assert.Contains("MoveTo", Names(await At<WorkspaceGlobals>("World.Find(\"Go\").|")));
    }

    [Fact]
    public void AnOpeningQuote_Triggers()
    {
        var document = _service.Open<WorkspaceGlobals>();
        Assert.True(_service.ShouldTrigger(document, "World.Find(\"", 12, '"'));
        Assert.True(_service.ShouldTrigger(document, "World.Find(\"\")", 12, '"'));
    }

    [Fact]
    public async Task Files_calls_offer_paths_and_App_Files_the_apps_own() // Spec 41 §9
    {
        void Make(WorldRuntime world, string name)
        {
            var folder = world.ExecuteOrThrow(new Core.Files.CreateFolderCommand(null, "Notes", DateTimeOffset.UtcNow)).FileId;
            world.ExecuteOrThrow(new Core.Files.CreateFileCommand(folder, name, world.Contents.Add(new MemoryStream([1])), "text", DateTimeOffset.UtcNow));
        }
        Make(_f.World, "own.txt");
        Assert.Equal(["/Notes", "/Notes/own.txt"], Names(await At<WorkspaceGlobals>("Files.ReadText(\"|\")")));
        Assert.Equal(["/Notes", "/Notes/own.txt"], Names(await At<WorkspaceGlobals>("Files.Move(\"/a\", \"/N|\")")));

        var host = WorldRuntime.CreateNew(new Core.Threading.ManualDispatcher());
        Make(host, "of the world.txt");
        var inApp = Context() with { Files = host.CaptureSnapshot().Files };
        Assert.Contains("/Notes/of the world.txt", Names(await At<BehaviorGlobals>("Files.ReadText(\"|\")", inApp)));
        Assert.DoesNotContain("/Notes/own.txt", Names(await At<BehaviorGlobals>("Files.ReadText(\"|\")", inApp)));
        Assert.Contains("/Notes/own.txt", Names(await At<BehaviorGlobals>("App.Files.ReadText(\"|\")", inApp)));
        Assert.DoesNotContain("/Notes/own.txt", Names(await At<WorkspaceGlobals>("Files.WriteText(\"/a.txt\", \"|\")"))); // text, not a path
    }
}
