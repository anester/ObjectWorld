using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 22 §4: the source editor control.</summary>
public sealed class SourceEditorTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldViewHost _host;
    private readonly Window _window;
    private readonly Button _elsewhere = new();
    private readonly SourceEditorObject _editor;
    private readonly SourceEditorView _view;
    private readonly List<(string Slot, string Value)> _events = [];

    public SourceEditorTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
        _shell.ObjectEventRaised += (_, e) => _events.Add((e.Slot, e.Data!.AsStringOrNull()!));
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
        _window = new Window { Content = new DockPanel { Children = { _elsewhere, _host.DesktopCanvas } }, Width = 800, Height = 600 };
        _window.Show();
        _editor = _shell.World.Create<SourceEditorObject>("Query");
        _view = Assert.IsType<SourceEditorView>(_host.Views[_editor.Id]);
        _shell.Mode = CanvasMode.Interact;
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

    private void Focus()
    {
        _view.Editor.TextArea.Focus();
        Settle();
    }

    [AvaloniaFact]
    public void Typing_IsStoredWhenFocusLeaves_AndRaisesChangedOnce()
    {
        Focus();
        _view.Editor.Text = "select 1";
        Assert.Equal("", _editor.Text);

        _elsewhere.Focus();
        Settle();

        Assert.Equal("select 1", _editor.Text);
        Assert.Equal([(SlotNames.Changed, "select 1")], _events);
        _view.Commit();
        Assert.Single(_events);
    }

    [AvaloniaFact]
    public void CtrlEnter_StoresThenRaisesSubmitted_WithoutANewLine()
    {
        Focus();
        _view.Editor.Text = "select 2";

        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Settle();

        Assert.Equal("select 2", _view.Editor.Text);
        Assert.Equal([(SlotNames.Changed, "select 2"), (SlotNames.Submitted, "select 2")], _events);
    }

    [AvaloniaFact]
    public void TheSelection_IsReadableByScripts()
    {
        _editor.Text = "select 3";
        Settle();

        _view.Editor.Select(0, 6);
        Settle();

        Assert.Equal("select", _editor.SelectedText);
        Assert.Empty(_events);
    }

    [AvaloniaFact]
    public void ScriptsAndSettings_ShowInTheEditor_AndRaiseNothing()
    {
        _editor.Text = "a: 1";
        _editor.Language = "yaml";
        _editor.ReadOnly = true;
        Settle();

        Assert.Equal("a: 1", _view.Editor.Text);
        Assert.Equal("YAML", _view.Editor.SyntaxHighlighting!.Name);
        Assert.True(_view.Editor.IsReadOnly);
        Assert.Empty(_events);
    }

    [AvaloniaFact]
    public void ABoundText_IsReadOnly()
    {
        var source = _shell.World.Create<LabelObject>("Source");
        source.Text = "from the label";
        _editor.Bind("text", "{Source.text}");
        _shell.PumpUntil(() => _editor.Text == "from the label");
        Settle();

        Assert.True(_view.Editor.IsReadOnly);
        Assert.Equal("from the label", _view.Editor.Text);
    }

    [AvaloniaFact]
    public void DesignMode_StoresNothing()
    {
        _shell.Mode = CanvasMode.Design;
        _view.Editor.Text = "typed";
        _view.Commit();

        Assert.Equal("", _editor.Text);
    }

    [AvaloniaFact]
    public void EveryLanguage_HasItsHighlighting()
    {
        foreach (var language in SourceLanguages.All.Where(l => l != SourceLanguages.Text))
            Assert.True(SourceHighlighting.For(language) is not null, language);
        Assert.Null(SourceHighlighting.For(SourceLanguages.Text));

        // The YAML rules of our own colour keys, strings and comments.
        var document = new AvaloniaEdit.Document.TextDocument("name: 'shop' # a comment");
        var highlighter = new AvaloniaEdit.Highlighting.DocumentHighlighter(document, SourceHighlighting.For(SourceLanguages.Yaml)!);
        Assert.Equal(["Key", "String", "Comment"], highlighter.HighlightLine(1).Sections.Select(s => s.Color.Name).Where(n => n is not null).Distinct());
    }
}
