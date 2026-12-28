using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The documents sample (samples/documents.oworld.json, Spec 34): a Markdown note and a table of made-up
/// tasks, each with an editor, and a label that follows the note. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class DocumentsSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() => new WorldEnvironment(new ManualDispatcher(),
        ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source])));

    private static ObjectId Id(int n) => new(Guid.Parse($"d0c00000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("d0c00000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Documents sample")));
        Add(10, TypeKeys.Document, "Notes", ("kind", "markdown"),
            ("content", "# Notes\n\nDocuments live **inside** the world and travel with it.\n\n- Edit this text on the left\n- See it rendered on the right\n"));
        Add(11, TypeKeys.Document, "Tasks", ("kind", "table"),
            ("columns", "task:text\nowner:choice:Ann|Bo|Cy\nhours:number\ndone:bool\ndue:date"),
            ("content", "Write the plan,Ann,3,true,2026-03-01\nBuild the demo,Bo,8,false,2026-03-08\nShow it off,Cy,2,false,2026-03-15\n"));
        Add(20, TypeKeys.DocumentEditor, "NotesEditor", (PropertyKeys.X, 20.0), (PropertyKeys.Y, 20.0), (PropertyKeys.Width, 560.0), (PropertyKeys.Height, 220.0));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(20), "document", Id(10)));
        Add(21, TypeKeys.DocumentEditor, "TasksEditor", (PropertyKeys.X, 20.0), (PropertyKeys.Y, 256.0), (PropertyKeys.Width, 560.0), (PropertyKeys.Height, 200.0));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(21), "document", Id(11)));
        Add(22, TypeKeys.Label, "FirstLine", (PropertyKeys.X, 20.0), (PropertyKeys.Y, 470.0), (PropertyKeys.Width, 560.0), (PropertyKeys.Height, 24.0));
        world.ExecuteOrThrow(new SetBindingCommand(Id(22), PropertyKeys.Text, "The note has {doc:Notes.content}"));
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types, world.Contents);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "documents.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/documents.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_Loads_WithItsDocumentsIntact()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);
        var tasks = Environment.Value.Restore(loaded).CaptureSnapshot().Objects.Values.Single(o => o.Name == "Tasks");
        var table = ObjectWorld.Core.Documents.DocumentTable.Parse(tasks.GetProperty("columns").AsString(), tasks.GetProperty("content").AsString(), out var error);
        Assert.Null(error);
        Assert.Null(table.Validate());
        Assert.Equal(3, table.Rows.Count);
    }
}
