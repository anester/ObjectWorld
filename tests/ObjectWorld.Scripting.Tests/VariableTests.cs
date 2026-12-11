using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 13.5: the Variable object and the Vars global.</summary>
public sealed class VariableTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    private ObjectId Variable(string name, string kind = VariableKinds.Text)
    {
        var id = _f.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Variable, name)).ObjectId!.Value;
        _f.World.ExecuteOrThrow(new SetPropertyCommand(id, PropertyKeys.Kind, WorldValue.Of(kind)));
        return id;
    }

    private string Stored(ObjectId id) => _f.World.GetSnapshot(id).GetProperty(PropertyKeys.Value).AsString();

    [Fact]
    public async Task ScriptsReadAndWriteEachKindByName()
    {
        var user = Variable("CurrentUser");
        var total = Variable("Total", VariableKinds.Number);
        var done = Variable("Done", VariableKinds.TrueFalse);
        var names = Variable("Names", VariableKinds.Json);

        await _f.RunOkAsync("""
            Vars["CurrentUser"].Value = "Ann";
            Print(Vars["CurrentUser"].Value);
            Vars["Total"].Number += 2.5;
            Vars["Total"].Value = (double)Vars["Total"].Value * 2;
            Vars["Done"].IsTrue = !Vars["Done"].IsTrue;
            Vars["Names"].Value = new[] { "Ann", "Bo" };
            Print(((List<object>)Vars["Names"].Value).Count);
            Print(Vars["Names"].As<List<string>>()[1]);
            """);

        Assert.Equal(["Ann", "2", "Bo"], _f.Output);
        Assert.Equal("Ann", Stored(user));
        Assert.Equal("5", Stored(total));
        Assert.Equal("true", Stored(done));
        Assert.Equal("""["Ann","Bo"]""", Stored(names));
    }

    [Fact]
    public async Task AValueThatDoesNotFitItsKindIsRefused_AndChangingKindResetsIt()
    {
        var id = Variable("N", VariableKinds.Number);

        Assert.False(_f.World.Execute(new SetPropertyCommand(id, PropertyKeys.Value, WorldValue.Of("lots"))).Succeeded);
        var result = await _f.RunAsync("Vars[\"N\"].Value = \"lots\";");
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.Equal("0", Stored(id));

        _f.World.ExecuteOrThrow(new SetPropertyCommand(id, PropertyKeys.Kind, WorldValue.Of(VariableKinds.Json)));
        Assert.Equal("0", Stored(id)); // still valid as JSON
        _f.World.ExecuteOrThrow(new SetPropertyCommand(id, PropertyKeys.Kind, WorldValue.Of(VariableKinds.TrueFalse)));
        Assert.Equal("false", Stored(id));
    }

    [Fact]
    public async Task AMissingVariableIsNamedInTheError_AndOtherObjectsMayShareTheName()
    {
        _f.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Title"));
        var result = await _f.RunAsync("Print(Vars[\"Title\"].Value);");
        Assert.Contains("No variable is named 'Title'", result.Exception!.Message);

        Variable("Title");
        await _f.RunOkAsync("Vars[\"Title\"].Value = \"x\";");
    }

    [Fact]
    public void ChangedRunsWhenTheValueChanges()
    {
        var variable = Variable("Count", VariableKinds.Number);
        var label = _f.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Shown")).ObjectId!.Value;
        _f.World.ExecuteOrThrow(new BindBehaviorCommand(variable, SlotNames.Changed,
            "World.Find<LabelObject>(\"Shown\").Text = $\"now {Vars[\"Count\"].Number} {Event.Data!.AsDouble()}\";"));

        _f.World.ExecuteOrThrow(new SetPropertyCommand(variable, PropertyKeys.Value, WorldValue.Of("7")));
        _f.PumpUntil(() => _f.World.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString() == "now 7 7");
    }

    [Fact]
    public void SharedCodeTakesAVariableAsAParameter()
    {
        Variable("Total", VariableKinds.Number);
        _f.World.ExecuteOrThrow(new SetCodeFilesCommand([new CodeFile("Sum", "public static class Sum { public static void Add(VariableObject v, double n) => v.Number += n; }")]));

        var compiled = _f.Session.SharedCode.Compile<WorkspaceGlobals>("Sum.Add(Vars[\"Total\"], 1);");

        Assert.True(compiled.Succeeded, compiled.FormatErrors());
    }
}
