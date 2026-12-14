using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 22 §2: choices taken straight from a data source.</summary>
public sealed class ChoiceSourceTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldViewHost _host;
    private readonly List<ObjectEvent> _events = [];

    public ChoiceSourceTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
        _shell.ObjectEventRaised += (_, e) => _events.Add(e);
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
    }

    public void Dispose()
    {
        _host.Dispose();
        _shell.World.Close();
        _scripting.Dispose();
    }

    private void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            _shell.Dispatcher().RunPending();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
    }

    private TextTableObject Table(string csv)
    {
        var table = _shell.World.Create<TextTableObject>("People");
        Fill(table, csv);
        return table;
    }

    private void Fill(TextTableObject table, string csv)
    {
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(table.Id, "csv", WorldValue.Of(csv)));
        Settle();
    }

    private (DropdownObject, DropdownView) Dropdown(TextTableObject source)
    {
        var dropdown = _shell.World.Create<DropdownObject>("Person");
        dropdown.Column = "id";
        dropdown.LabelColumn = "name";
        _shell.World.ExecuteOrThrow(new SetReferenceCommand(dropdown.Id, "source", source.Id));
        Settle();
        return (dropdown, Assert.IsType<DropdownView>(_host.Views[dropdown.Id]));
    }

    private const string People = "id,name\n1,Ann\n2,Bo\n1,Ann again\n3,Bo";

    [AvaloniaFact]
    public void Dropdown_ListsEachValueOnce_ShowsLabels_AndSelectsTheValue()
    {
        var (dropdown, view) = Dropdown(Table(People));

        Assert.Equal(["Ann", "Bo", "Bo"], view.DisplayedItems);
        _shell.Mode = CanvasMode.Interact;
        view.Choose("Ann");
        Assert.Equal("1", dropdown.Selected);
        Assert.Equal([new ObjectEvent(dropdown.Id, SlotNames.Changed, WorldValue.Of("1"))], _events);

        // A script may pick any value, including one whose label repeats.
        dropdown.Selected = "3";
        Settle();
        Assert.Equal("Bo", view.DisplayedSelection);
        Assert.Equal("3", dropdown.Selected);
        Assert.Single(_events);
    }

    [AvaloniaFact]
    public void Dropdown_KeepsItsSelection_UntilAResultNoLongerHasIt()
    {
        var table = Table(People);
        var (dropdown, view) = Dropdown(table);
        _shell.Mode = CanvasMode.Interact;
        dropdown.Selected = "2";

        Fill(table, "id,name\n2,Bo\n4,Cy");
        Assert.Equal("2", dropdown.Selected);
        Assert.Equal("Bo", view.DisplayedSelection);

        // No result, and a result without the column, clear nothing.
        Fill(table, "");
        Assert.Equal("2", dropdown.Selected);
        Assert.Equal("No data yet", view.DisplayedPlaceholder);
        Fill(table, "code\nx");
        Assert.Equal("2", dropdown.Selected);
        Assert.Equal("No column named 'id'", view.DisplayedPlaceholder);

        Fill(table, "id,name\n4,Cy");
        Assert.Equal("", dropdown.Selected);
        Assert.Equal("", view.DisplayedSelection);
        Assert.Empty(_events);
    }

    [AvaloniaFact]
    public void Dropdown_WithoutASource_UsesItsItemsAgain()
    {
        var (dropdown, view) = Dropdown(Table(People));
        _shell.World.ExecuteOrThrow(new SetReferenceCommand(dropdown.Id, "source", null));
        Settle();

        Assert.Equal(["Option 1", "Option 2", "Option 3"], view.DisplayedItems);
        Assert.Throws<ObjectWorld.Core.WorldCommandException>(() => dropdown.Selected = "nowhere");
    }
}
