using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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

/// <summary>Spec 22 §3: the autocomplete box.</summary>
public sealed class AutoCompleteTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldViewHost _host;
    private readonly Window _window;
    private readonly Button _elsewhere = new();
    private readonly AutoCompleteObject _box;
    private readonly AutoCompleteView _view;
    private readonly List<(string Slot, string Value)> _events = [];

    public AutoCompleteTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
        _shell.ObjectEventRaised += (_, e) => _events.Add((e.Slot, e.Data!.AsStringOrNull()!));
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
        _window = new Window { Content = new DockPanel { Children = { _elsewhere, _host.DesktopCanvas } }, Width = 800, Height = 600 };
        _window.Show();
        _box = _shell.World.Create<AutoCompleteObject>("City");
        _box.Items = ["Ashford", "Brookfield", "Carbury", "Old Ashford"];
        _view = Assert.IsType<AutoCompleteView>(_host.Views[_box.Id]);
        _shell.Mode = CanvasMode.Interact;
        Settle();
        _view.Box.Focus();
        Settle();
    }

    public void Dispose()
    {
        _window.Close();
        _host.Dispose();
        _shell.World.Close();
        _scripting.Dispose();
    }

    private void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            _shell.Dispatcher().RunPending();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private void Type(string text)
    {
        _view.Box.Text = text;
        Settle();
    }

    private void Press(PhysicalKey key)
    {
        _window.KeyPressQwerty(key, RawInputModifiers.None);
        Settle();
    }

    [AvaloniaFact]
    public void Typing_StoresTheText_AndSuggestsWhatContainsIt()
    {
        Type("ash");

        Assert.Equal("ash", _box.Text);
        Assert.Equal(["Ashford", "Old Ashford"], _view.Suggestions);
        Assert.Equal(-1, _view.Highlighted);
        Assert.Equal([(SlotNames.Changed, "ash")], _events);
        Assert.Equal("", _box.Selected);

        _box.Match = "startsWith";
        Type("as");
        Assert.Equal(["Ashford"], _view.Suggestions);
    }

    [AvaloniaFact]
    public void ArrowsAndEnter_PickASuggestion()
    {
        Type("ash");
        _events.Clear();

        Press(PhysicalKey.ArrowDown);
        Press(PhysicalKey.ArrowDown);
        Press(PhysicalKey.Enter);

        Assert.Equal(("Old Ashford", "Old Ashford"), (_box.Text, _box.Selected));
        Assert.Empty(_view.Suggestions);
        Assert.Equal([(SlotNames.Changed, "Old Ashford"), (SlotNames.SelectionChanged, "Old Ashford")], _events);
    }

    [AvaloniaFact]
    public void Enter_TakesWhatWasTyped_AndEscapeOnlyClosesTheList()
    {
        Type("Ash");
        Press(PhysicalKey.Escape);
        Assert.Empty(_view.Suggestions);
        Assert.Equal("", _box.Selected);

        Press(PhysicalKey.Enter);
        Assert.Equal("Ash", _box.Selected);

        // Whatever its case, a choice is taken as the list writes it.
        Type("carbury");
        Press(PhysicalKey.Enter);
        Assert.Equal(("Carbury", "Carbury"), (_box.Text, _box.Selected));
    }

    [AvaloniaFact]
    public void WithoutFreeText_EnterAndLeaving_PutTheLastChoiceBack()
    {
        _box.AllowFreeText = false;
        _box.Selected = "Carbury";
        Settle();
        Assert.Equal("Carbury", _view.Box.Text);
        Assert.Empty(_events);

        Type("Nowhere");
        Press(PhysicalKey.Enter);
        Assert.Equal(("Carbury", "Carbury"), (_box.Text, _box.Selected));

        // The first suggestion is highlighted, so Enter takes it.
        Type("Bro");
        Press(PhysicalKey.Enter);
        Assert.Equal("Brookfield", _box.Selected);

        Type("zzz");
        _elsewhere.Focus();
        Settle();
        Assert.Equal(("Brookfield", "Brookfield"), (_box.Text, _box.Selected));
    }

    [AvaloniaFact]
    public void DesignMode_StoresNothing_AndScriptsRaiseNothing()
    {
        _shell.Mode = CanvasMode.Design;
        Type("ash");
        Assert.Equal("", _box.Text);
        Assert.Empty(_view.Suggestions);

        _box.Text = "Ash";
        Settle();
        Assert.Equal("Ash", _view.Box.Text);
        Assert.Empty(_events);
    }

    [AvaloniaFact]
    public void Suggestions_ComeFromASourceColumn_AndFollowNewData()
    {
        var table = _shell.World.Create<TextTableObject>("Towns");
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(table.Id, "csv", WorldValue.Of("town\nDunmore\nDunmore\nEastby")));
        _box.Column = "town";
        _shell.World.ExecuteOrThrow(new SetReferenceCommand(_box.Id, "source", table.Id));
        Settle();

        Type("d");
        Assert.Equal(["Dunmore"], _view.Suggestions);

        // As a server search would: the data changes while the user is still in the box.
        _shell.World.ExecuteOrThrow(new SetPropertyCommand(table.Id, "csv", WorldValue.Of("town\nDunmore\nDunwich")));
        Settle();
        Assert.Equal(["Dunmore", "Dunwich"], _view.Suggestions);
    }
}
