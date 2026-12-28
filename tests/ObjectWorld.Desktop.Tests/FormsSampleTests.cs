using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Forms;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The forms sample (samples/forms.oworld.json, Spec 35): an order form with made-up fields that appends rows to a
/// table document, a live preview, and a Submitted behavior that answers. Regenerate with OBJECTWORLD_REGENERATE_SAMPLES=1.
/// </summary>
public class FormsSampleTests
{
    private static readonly Lazy<WorldEnvironment> Environment = new(() => new WorldEnvironment(new ManualDispatcher(),
        ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source])));

    private static ObjectId Id(int n) => new(Guid.Parse($"f0a30000-0000-4000-8000-{n:D12}"));

    private static WorldRuntime Build(WorldEnvironment environment)
    {
        var world = environment.CreateWorld(new WorldIdentity(Guid.Parse("f0a30000-0000-4000-8000-000000000000"), Id(1), Id(2)));
        void Add(int id, string type, string name, params (string Key, object Value)[] props) =>
            world.ExecuteOrThrow(new CreateObjectCommand(type, name, Id: Id(id), InitialProperties: props.ToDictionary(p => p.Key, p => WorldValue.FromObject(p.Value))));

        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Title, WorldValue.Of("Forms sample")));
        FormField[] fields =
        [
            new() { Name = "intro", Type = "note", Label = "Order some made-up goods." },
            new() { Name = "customer", Label = "Customer", Required = true, MaxLength = 30, Help = "Who is it for?" },
            new() { Name = "item", Label = "Item", Type = "choice", Choices = "Tea|Coffee|Cakes", Required = true, Default = "Tea" },
            new() { Name = "qty", Label = "Quantity", Type = "number", Min = "1", Max = "10", Default = "1" },
            new() { Name = "needed", Label = "Needed by", Type = "date", Min = "2026-01-01" },
            new() { Name = "gift", Label = "A gift", Type = "bool" },
        ];
        Add(10, TypeKeys.Document, "Orders", ("kind", "table"),
            ("columns", "customer:text\nitem:choice:Tea|Coffee|Cakes\nqty:number\nneeded:date\ngift:bool"), ("content", "Ann,Tea,2,2026-03-01,false\n"));
        Add(20, TypeKeys.Form, "Order", (PropertyKeys.X, 20.0), (PropertyKeys.Y, 20.0), (PropertyKeys.Width, 360.0), (PropertyKeys.Height, 420.0),
            ("fields", FormFields.Write(fields)));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(20), "target", Id(10)));
        world.ExecuteOrThrow(new BindBehaviorCommand(Id(20), SlotNames.Submitted,
            """
            var values = (MapValue)Event.Data!;
            World.Find<FormObject>("Order").Message = $"Thanks {values.Entries["customer"].AsString()}: {values.Entries["qty"].AsDouble():0} x {values.Entries["item"].AsString()} saved.";
            """.ReplaceLineEndings("\n")));
        Add(21, TypeKeys.Label, "Preview", (PropertyKeys.X, 400.0), (PropertyKeys.Y, 20.0), (PropertyKeys.Width, 380.0), (PropertyKeys.Height, 24.0));
        world.ExecuteOrThrow(new SetBindingCommand(Id(21), PropertyKeys.Text, "Typing: {Order.values.customer} wants {Order.values.qty} x {Order.values.item}"));
        Add(22, TypeKeys.DocumentEditor, "OrdersTable", (PropertyKeys.X, 400.0), (PropertyKeys.Y, 56.0), (PropertyKeys.Width, 380.0), (PropertyKeys.Height, 380.0));
        world.ExecuteOrThrow(new SetReferenceCommand(Id(22), "document", Id(10)));
        return world;
    }

    private static byte[] Generate()
    {
        var world = Build(Environment.Value);
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(""), DateTimeOffset.UnixEpoch, world.Types, world.Contents);
    }

    private static string SamplePath() =>
        Path.Combine(new DirectoryInfo(AppContext.BaseDirectory).Parent!.Parent!.Parent!.Parent!.Parent!.FullName, "samples", "forms.oworld.json");

    [Fact]
    public void CommittedSample_MatchesGenerator()
    {
        var generated = Generate();
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(SamplePath(), generated);
        Assert.True(File.Exists(SamplePath()), "Missing samples/forms.oworld.json; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(SamplePath()));
    }

    [Fact]
    public void Sample_Loads_AndItsFieldsMatchTheTable_AndTheBehaviorCompiles()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(SamplePath()), Environment.Value.Catalog.CreateTypeRegistry);
        Assert.Empty(loaded.Warnings);
        var form = loaded.Snapshot.Objects.Values.Single(o => o.Name == "Order");
        var fields = FormFields.Parse(form.GetProperty("fields").AsString(), out var error);
        Assert.Null(error);
        var orders = Environment.Value.Restore(loaded).CaptureSnapshot().Objects.Values.Single(o => o.Name == "Orders");
        var table = DocumentTable.Parse(orders.GetProperty("columns").AsString(), orders.GetProperty("content").AsString(), out _);
        Assert.Empty(FormFields.NotInTable(fields, table));

        var compiler = Environment.Value.CreateCompiler();
        foreach (var behavior in loaded.Snapshot.Objects.Values.SelectMany(o => o.Behaviors.Values))
        {
            var result = compiler.Compile<ObjectWorld.Scripting.BehaviorGlobals>(behavior.Source);
            Assert.True(result.Succeeded, result.FormatErrors());
        }
    }
}
