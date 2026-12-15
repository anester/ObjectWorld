using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The inputs sample (samples/inputs.oworld.json, Spec 22): a dropdown fed by a table, an autocomplete
/// box and a source editor, with made-up data and no server. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class InputsSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() => new WorldEnvironment(new ManualDispatcher(),
        ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source])));

    private static ObjectId Id(int n) => new(Guid.Parse($"1b9a7000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("1b9a7000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));
        void Place(int id, string type, string name, double x, double y, double width, double height, params (string Key, object Value)[] props) =>
            Add(id, type, name, [(PropertyKeys.X, x), (PropertyKeys.Y, y), (PropertyKeys.Width, width), (PropertyKeys.Height, height), .. props]);
        void Ref(int from, int to) => world.ExecuteOrThrow(new SetReferenceCommand(Id(from), "source", Id(to)));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Inputs sample")));
        Add(10, TypeKeys.TextTable, "Categories", ("csv", "code,title\nTEA,Tea\nCOF,Coffee\nCAK,Cakes"));
        Add(11, TypeKeys.TextTable, "Towns", ("csv", "town\nAshford\nBrookfield\nCarbury\nDunmore\nEastby"));

        Place(20, TypeKeys.Label, "CategoryLabel", 20, 20, 120, 24, (PropertyKeys.Text, "Category"));
        Place(21, TypeKeys.Dropdown, "Category", 140, 16, 220, 32, (PropertyKeys.Column, "code"), (PropertyKeys.LabelColumn, "title"));
        Ref(21, 10);
        Place(22, TypeKeys.Label, "TownLabel", 20, 68, 120, 24, (PropertyKeys.Text, "Town"));
        Place(23, TypeKeys.AutoComplete, "Town", 140, 64, 220, 32, (PropertyKeys.Column, "town"), (PropertyKeys.Placeholder, "Type a town…"), ("allowFreeText", false));
        Ref(23, 11);
        Place(24, TypeKeys.Label, "Chosen", 20, 112, 400, 24);
        world.ExecuteOrThrow(new SetBindingCommand(Id(24), PropertyKeys.Text, "Chosen: {Category.selected} in {Town.selected}"));

        Place(30, TypeKeys.Label, "QueryLabel", 20, 156, 400, 24, (PropertyKeys.Text, "A query (Ctrl+Enter submits it)"));
        Place(31, TypeKeys.SourceEditor, "Query", 20, 184, 440, 160, ("language", SourceLanguages.Sql),
            (PropertyKeys.Text, "select name, price\nfrom products\nwhere category = 'TEA'\norder by name"));
        Place(32, TypeKeys.Label, "Submitted", 20, 352, 440, 24, (PropertyKeys.Text, "Nothing submitted yet."));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(31), SlotNames.Submitted,
            """
            var lines = World.Find<SourceEditorObject>("Query").Text.Split('\n').Length;
            World.Find<LabelObject>("Submitted").Text = $"Submitted {lines} lines. No server is called.";
            """.ReplaceLineEndings("\n")));

        Place(40, TypeKeys.SourceEditor, "Settings", 480, 184, 320, 160, ("language", SourceLanguages.Yaml), (PropertyKeys.ReadOnly, true),
            (PropertyKeys.Text, "# A made-up shop\nshop:\n  name: \"Corner shop\"\n  open: true\n  tills: 2"));
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "inputs.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/inputs.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_Loads_AndAllBehaviorsCompile()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);

        var compiler = Environment.Value.CreateCompiler();
        foreach (var behavior in loaded.Snapshot.Objects.Values.SelectMany(o => o.Behaviors.Values))
        {
            var result = compiler.Compile<BehaviorGlobals>(behavior.Source);
            Assert.True(result.Succeeded, result.FormatErrors());
        }
    }
}
