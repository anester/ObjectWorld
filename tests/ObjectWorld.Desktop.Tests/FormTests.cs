using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core.Commands;
using ObjectWorld.Extensibility;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Forms;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 35: the form control.</summary>
public sealed class FormTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly WorldViewHost _host;
    private readonly Window _window;
    private readonly FormObject _form;
    private readonly DocumentObject _table;
    private readonly FormView _view;
    private readonly List<ObjectEvent> _events = [];

    private static readonly FormField[] Fields =
    [
        new() { Name = "name", Label = "Name", Required = true, MaxLength = 10 },
        new() { Name = "qty", Label = "Quantity", Type = "number", Min = "1", Max = "10", Default = "1" },
        new() { Name = "urgent", Type = "bool" },
        new() { Name = "due", Type = "date", Min = "2026-01-01" },
        new() { Name = "kind", Type = "choice", Choices = "a|b", Required = true, Default = "a" },
        new() { Name = "pin", Type = "text", Secret = true },
        new() { Name = "intro", Label = "Fill this in.", Type = "note" },
    ];

    public FormTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("rows", new RowHolderExtension())]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _shell.ObjectEventRaised += (_, e) => _events.Add(e);
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
        _window = new Window { Content = _host.DesktopCanvas, Width = 800, Height = 600 };
        _window.Show();
        _table = _shell.World.Create<DocumentObject>("Orders");
        _table.Kind = "table";
        _table.Columns = "name:text\nqty:number\nurgent:bool\ndue:date\nkind:choice:a|b";
        _form = _shell.World.Create<FormObject>("Order");
        _form.Fields = FormFields.Write(Fields);
        _form.SetReference("target", _table);
        _view = Assert.IsType<FormView>(_host.Views[_form.Id]);
        _shell.Mode = CanvasMode.Interact;
        Settle();
    }

    public void Dispose()
    {
        _window.Close();
        _host.Dispose();
        _shell.World.Close();
    }

    private void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            _shell.Dispatcher().RunPending();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private void FillValid()
    {
        _view.SetValue("name", "Widget");
        _view.SetValue("qty", "3");
        _view.SetValue("pin", "1234");
        Settle();
    }

    [AvaloniaFact]
    public void EachFieldType_EnforcesItsOwnRules_AndNamesTheLimit()
    {
        _view.SetValue("name", "");
        Assert.Equal("Name is required.", _view.Leave("name"));
        _view.SetValue("name", "far too long a name");
        Assert.Contains("at most 10 characters", _view.Leave("name"));
        _view.SetValue("qty", "11");
        Assert.Equal("Quantity: enter a number between 1 and 10.", _view.Leave("qty"));
        _view.SetValue("qty", "x");
        Assert.Contains("enter a number", _view.Leave("qty"));
        _view.SetValue("due", "2025-12-31");
        Assert.Contains("on or after 2026-01-01", _view.Leave("due"));
        _view.SetValue("due", "soon");
        Assert.Contains("like 2026-01-31", _view.Leave("due"));
        Assert.True(_view.IsRequiredMarked("name"));
    }

    [AvaloniaFact]
    public void SubmitWithErrors_DoesNotGo_AndShowsThem()
    {
        _view.SetValue("name", "");
        Assert.False(_view.Submit());
        Assert.Equal("Name is required.", _view.ErrorFor("name"));
        Assert.Empty(_events);
        Assert.Equal("", _table.Content);
    }

    [AvaloniaFact]
    public void Submit_AppendsARow_RaisesSubmittedWithTheValues_AndResets()
    {
        FillValid();
        Assert.True(_view.Submit());
        Settle();
        Assert.Equal("Widget,3,false,,a\n", _table.Content.Replace("\r", ""));
        var submitted = Assert.Single(_events, e => e.Slot == SlotNames.Submitted);
        var map = Assert.IsType<MapValue>(submitted.Data);
        Assert.Equal("Widget", map.Entries["name"].AsString());
        Assert.Equal(3.0, ((DoubleValue)map.Entries["qty"]).Value);
        Assert.Equal("1234", map.Entries["pin"].AsString()); // a secret reaches the behavior
        Assert.Equal("Saved", _view.Message);
        Assert.Equal("", _view.Value("name"));
        Assert.Equal("1", _view.Value("qty"));
    }

    [AvaloniaFact]
    public void ASecret_NeverLandsInTheTable_TheWorld_OrTheActivityLog()
    {
        FillValid();
        _view.Submit();
        Settle();
        Assert.DoesNotContain("1234", _table.Content);
        Assert.DoesNotContain("1234", string.Concat(_shell.World.Activity.Entries.Select(e => e.What + e.Where + e.Problem)));
        var world = _shell.World.CaptureSnapshot();
        Assert.DoesNotContain("1234", string.Concat(world.Objects.Values.SelectMany(o => o.Properties.Values).Select(v => v.ToString())));
        Assert.DoesNotContain("pin", _form.Values.Entries.Keys);
        Assert.Contains(_shell.World.Activity.Entries, e => e.What.Contains("pin") && e.Where == "Order");
    }

    [AvaloniaFact]
    public void ARefusedWrite_KeepsWhatWasTyped()
    {
        FillValid();
        _table.ReadOnly = true;
        Settle();
        Assert.False(_view.Submit());
        Assert.Contains("read only", _view.Message);
        Assert.Equal("Widget", _view.Value("name"));
        Assert.Empty(_events);
    }

    [AvaloniaFact]
    public void ALongTypedField_ThatTheTableCantHold_IsRefusedAndKept()
    {
        _table.Columns = "name:text\nqty:number\nurgent:bool\ndue:date"; // no 'kind' column
        Settle();
        Assert.Contains("kind", _view.Info);
        FillValid();
        Assert.False(_view.Submit());
        Assert.Contains("no column for: kind", _view.Message);
        Assert.Equal("Widget", _view.Value("name"));
    }

    [AvaloniaFact]
    public void UpdateMode_ChangesTheKeyedRow_OrSaysThereIsNone_OrUpserts()
    {
        _table.Content = "Widget,1,false,,a\nGadget,2,false,,b\n";
        _form.Mode = "update";
        _form.Key = "name";
        Settle();
        _view.SetValue("name", "Gadget");
        _view.SetValue("qty", "9");
        Assert.True(_view.Submit());
        Settle();
        Assert.Equal("Widget,1,false,,a\nGadget,9,false,,a\n", _table.Content.Replace("\r", ""));

        _view.SetValue("name", "Nobody");
        Assert.False(_view.Submit());
        Assert.Contains("No row has name = Nobody", _view.Message);

        _form.Upsert = true;
        Settle();
        Assert.True(_view.Submit());
        Settle();
        Assert.EndsWith("Nobody,1,false,,a\n", _table.Content.Replace("\r", ""));
    }

    [AvaloniaFact]
    public void ABehaviorsAnswer_ShowsOnTheForm_AndSubmitIsOffUntilThen()
    {
        _shell.Run(new BindBehaviorCommand(_form.Id, SlotNames.Submitted, "// answers"));
        Settle();
        FillValid();
        Assert.True(_view.Submit());
        Assert.False(_view.SubmitEnabled);
        Assert.False(_view.Submit()); // a double click sends once
        Assert.Single(_events, e => e.Slot == SlotNames.Submitted);

        _form.Message = "Created ticket 42";
        Settle();
        Assert.Equal("Created ticket 42", _view.Message);
        Assert.True(_view.SubmitEnabled);

        _form.Error = "The server said no";
        Settle();
        Assert.Equal("The server said no", _view.Message);
    }

    [AvaloniaFact]
    public void Values_FollowTheTyping()
    {
        _view.SetValue("name", "Ann");
        _view.SetValue("qty", "4");
        Settle();
        Assert.Equal("Ann", _form.Values.Entries["name"].AsString());
        Assert.Equal(4.0, ((DoubleValue)_form.Values.Entries["qty"]).Value);
    }

    private sealed class RowHolderExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("fake.rows", "Rows", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [new PropertyDefinition("row", ValueKind.Map, WorldValue.Null, allowNull: true, persisted: false)]));
    }

    private static WorldValue RowOf(string name, double qty) => WorldValue.Map(
    [
        new("name", WorldValue.Of(name)),
        new("qty", WorldValue.Of(qty)),
    ]);

    [AvaloniaFact]
    public void SelectingARow_LoadsIt_SubmitChangesThatRowOnly_AndUnsavedChangesAreKept()
    {
        _table.Content = "Widget,1,false,,a\nGadget,2,false,,b\n";
        _form.Key = "name";
        var rows = _shell.World.Create("fake.rows", "Rows").Id;
        _form.SetReference("rowSource", _shell.World.Get(rows));
        Settle();
        Assert.True(_view.ShowsNew);

        var set = _shell.Run(new SetPropertyCommand(rows, "row", RowOf("Gadget", 2)));
        Assert.True(set.Succeeded, set.Error);
        Settle();
        Assert.True(_view.Value("name") == "Gadget", "msg=" + _view.Message + " v=" + _view.Value("name"));
        Assert.Equal("2", _view.Value("qty"));

        _view.SetValue("qty", "7");
        Assert.True(_view.Submit());
        Settle();
        Assert.Equal("Widget,1,false,,a\nGadget,7,false,,a\n", _table.Content.Replace("\r", ""));

        // Typed but unsaved changes aren't replaced by another row.
        _view.SetValue("name", "Typed");
        _shell.Run(new SetPropertyCommand(rows, "row", RowOf("Widget", 1)));
        Settle();
        Assert.Equal("Typed", _view.Value("name"));
        Assert.Contains("unsaved changes", _view.Message);

        // New / Reset clears the loaded row: the next submit appends.
        _view.New();
        Settle();
        _view.SetValue("name", "Fresh");
        Assert.True(_view.Submit());
        Settle();
        Assert.EndsWith("Fresh,1,false,,a\n", _table.Content.Replace("\r", ""));
    }

    [AvaloniaFact]
    public void NotesAndTheLabelsPositionAreInTheForm()
    {
        Assert.Equal(["name", "qty", "urgent", "due", "kind", "pin", "intro"], _view.FieldNames);
        Assert.Null(_view.InputFor("intro"));
    }
}
