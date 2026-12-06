using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Help;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Hosting;
using ObjectWorld.Hosting.Help;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §5: the help pane, its view model, F1 and the run-mode help window.</summary>
public sealed class HelpPaneTests
{
    private sealed class Topics(params HelpTopic[] topics) : IHelpProvider
    {
        public IEnumerable<HelpTopic> GetTopics() => topics;
    }

    private static readonly HelpTopic Intro = new("start/intro", "Intro", "# Intro\n\nSee [the ribbon](help:shell/ribbon) or [the web](https://example.com).", ["Getting started"]);
    private static readonly HelpTopic Ribbon = new("shell/ribbon", "The ribbon", "# The ribbon\n\nFavorites live here.", ["The shell"], Keywords: ["favorites"]);
    private static readonly HelpTopic Scripting = new("scripting/globals", "Globals", "# Globals\n\n`World` and `Self`.", ["Scripting"]);
    private static readonly HelpTopic Label = new("types/label-intro", "Label", "# Label\n\nShows text.", ["Built-in types"], TypeKeys: [TypeKeys.Label]);

    private static HelpCatalog Catalog() =>
        new(WorldEnvironment.BuiltIn(new ManualDispatcher()).Catalog, [new Topics(Intro, Ribbon, Scripting, Label)]);

    [Fact]
    public void Tree_GroupsByPath_InCatalogOrder()
    {
        var help = new HelpViewModel(Catalog());
        Assert.Equal(["Getting started", "The shell", "Scripting", "Built-in types"], help.Tree.Select(n => n.Title));
        Assert.Equal("Intro", Assert.Single(help.Tree[0].Children).Title);
        Assert.Contains(help.Tree[3].Children, n => n.Topic?.Id == "types/label-intro");
        Assert.Contains(help.Tree[3].Children, n => n.Topic?.Id == $"types/{TypeKeys.Button}"); // generated
    }

    [Fact]
    public void Open_BackAndForward()
    {
        var help = new HelpViewModel(Catalog());
        Assert.False(help.CanGoBack);
        Assert.True(help.Open("start/intro"));
        Assert.True(help.FollowLink("help:shell/ribbon"));
        Assert.True(help.Open("scripting/globals"));
        Assert.False(help.Open("nope/missing"));
        Assert.Equal("scripting/globals", help.Current?.Id);

        help.GoBack();
        help.GoBack();
        Assert.Equal("start/intro", help.Current?.Id);
        Assert.False(help.CanGoBack);
        Assert.True(help.CanGoForward);
        help.GoForward();
        Assert.Equal("shell/ribbon", help.Current?.Id);

        help.Open("start/intro"); // a new topic drops the forward list
        Assert.False(help.CanGoForward);
    }

    [Fact]
    public void Links_WebGoesThroughOpenUrl_OthersDoNothing()
    {
        var opened = new List<string>();
        var help = new HelpViewModel(Catalog(), url => { opened.Add(url); return true; });
        Assert.True(help.FollowLink("https://example.com"));
        Assert.False(help.FollowLink("file:///C:/x"));
        Assert.False(help.FollowLink("C:/x"));
        Assert.Equal(["https://example.com"], opened);
        Assert.Null(help.Current);
    }

    [Fact]
    public void Search_ShowsHits()
    {
        var help = new HelpViewModel(Catalog());
        help.Query = "favor";
        Assert.True(help.IsSearching);
        Assert.Equal("shell/ribbon", help.Hits[0].Topic.Id);
        help.Query = "";
        Assert.False(help.IsSearching);
        Assert.Empty(help.Hits);
    }

    [Fact]
    public void ForType_AndScripting()
    {
        var help = new HelpViewModel(Catalog());
        Assert.True(help.OpenForType(TypeKeys.Label));
        Assert.Equal("types/label-intro", help.Current?.Id);
        Assert.Contains("## Reference", help.Markdown);
        Assert.False(help.OpenForType("no.such.type"));
        Assert.True(help.OpenScripting());
        Assert.Equal("scripting/globals", help.Current?.Id);
    }

    [Fact]
    public void OpenForCode_TakesTheFirstHandleTypeWithHelp()
    {
        var help = new HelpViewModel(Catalog());
        Assert.False(help.OpenForCode(["System.String", "No.Such.Type"]));
        Assert.Null(help.Current);
        Assert.True(help.OpenForCode(["System.String", typeof(LabelObject).FullName!, typeof(ObjectHandle).FullName!]));
        Assert.Equal("types/label-intro", help.Current?.Id);
        Assert.True(help.OpenForCode([typeof(ButtonObject).FullName!]));
        Assert.Equal($"types/{TypeKeys.Button}", help.Current?.Id); // the generated topic
    }

    [Fact]
    public void HostHelp_IsEmbedded_WithReservedIds()
    {
        var topics = HostHelp.Providers.SelectMany(p => p.GetTopics()).ToList();
        Assert.Contains(topics, t => t.Id == "start/welcome");
        Assert.All(topics, t => Assert.Contains(HelpCatalog.ReservedPrefixes, p => t.Id.StartsWith(p, StringComparison.Ordinal)));
    }

    private static (ShellViewModel Shell, MainWindow Window) Open()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = new MainWindow(shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(), TestApp.CreateDocument(shell, scripting), help: Catalog());
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (shell, window);
    }

    [AvaloniaFact]
    public void Pane_HiddenByDefault_HelpNotBuilt()
    {
        var (_, window) = Open();
        Assert.False(window.Frame.HelpPane.IsVisible);
        Assert.Null(window.Help);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void F1_OnSelectedObject_OpensItsTopic()
    {
        var (shell, window) = Open();
        var label = shell.World.Create<LabelObject>("Hello");
        shell.SelectedId = label.Id;
        window.ShowHelp();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.True(window.Frame.HelpPane.IsVisible);
        Assert.True(window.Frame.HelpWidth >= PaneLayoutViewModel.MinSideWidth);
        Assert.Equal("types/label-intro", window.Help!.Current?.Id);
        var view = window.Frame.HelpPane.GetLogicalDescendants().OfType<HelpView>().Single();
        Assert.Contains("Shows text.", view.Topic.Markdown);
        Assert.Equal("types/label-intro", (view.Tree.SelectedItem as HelpTreeNode)?.Topic?.Id);

        window.Panes.ToggleHelp();
        Assert.False(window.Frame.HelpPane.IsVisible);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void F1_InACodeEditor_OpensScripting()
    {
        var (_, window) = Open();
        var editor = new TextBox { Classes = { HelpView.CodeEditorClass } };
        window.ShowHelp(editor);
        Assert.Equal("scripting/globals", window.Help!.Current?.Id);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void F1_OnASymbolInTheWorkspace_OpensItsTypesTopic()
    {
        var (_, window) = Open();
        var workspace = window.GetLogicalDescendants().OfType<WorkspaceView>().Single();
        window.Panes.SetDeveloperCollapsed(false); // attaches the editor, which opens its document
        window.Panes.DeveloperTab = DeveloperTab.Workspace;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        workspace.Editor.Text = "var l = World.Find<LabelObject>(\"x\"); l.Text = \"hi\";";

        workspace.Editor.CaretOffset = workspace.Editor.Text.IndexOf("Text", StringComparison.Ordinal) + 4; // just after the name
        Await(window.ShowHelpAsync(workspace.Editor.TextArea));
        Assert.Equal("types/label-intro", window.Help!.Current?.Id);
        Assert.True(window.Frame.HelpPane.IsVisible);

        workspace.Editor.CaretOffset = workspace.Editor.Text.IndexOf("\"hi", StringComparison.Ordinal) + 2; // inside a string
        Await(window.ShowHelpAsync(workspace.Editor.TextArea));
        Assert.Equal("scripting/globals", window.Help.Current?.Id);
        window.CloseAndFlush();
    }

    private static void Await(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(task.IsCompleted, "Timed out waiting for help.");
        task.GetAwaiter().GetResult();
    }

    [AvaloniaFact]
    public void SearchBox_ShowsHits_AndOpensOne_AndLinksNavigate()
    {
        var (_, window) = Open();
        window.ShowHelp();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var view = window.Frame.HelpPane.GetLogicalDescendants().OfType<HelpView>().Single();
        Assert.Equal("start/intro", window.Help!.Current?.Id); // nothing selected: the first topic

        var link = view.Topic.GetLogicalDescendants().OfType<HyperlinkButton>().First(b => AutomationProperties.GetName(b) == "the ribbon");
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("shell/ribbon", window.Help.Current?.Id);

        view.Search.Text = "globals";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(view.Hits.IsVisible);
        Assert.False(view.Tree.IsVisible);
        view.Hits.SelectedIndex = 0;
        Assert.Equal("scripting/globals", window.Help.Current?.Id);
        Assert.True(window.Help.CanGoBack);
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void RunMode_HelpOpensInAWindow()
    {
        var (_, window) = Open();
        window.RunMode.Enter();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var helpWindow = window.ShowHelpWindow();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.IsType<HelpView>(helpWindow.Content);
        Assert.False(window.Frame.HelpPane.IsVisible);
        helpWindow.Close();
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void HelpPaneState_IsRemembered()
    {
        var settings = new UserSettingsStore(null, RibbonViewModel.DefaultFavorites);
        var shell = TestApp.CreateShell();
        var panes = new PaneLayoutViewModel(shell, settings);
        panes.ResizeHelp(500);
        Assert.False(settings.Layout.HelpCollapsed);
        Assert.Equal(500, settings.Layout.HelpWidth);
        panes.ResizeHelp(50); // too narrow: collapses, keeps the width
        Assert.True(settings.Layout.HelpCollapsed);
        Assert.Equal(500, settings.Layout.HelpWidth);
        panes.Dispose();
    }
}

/// <summary>Spec 5 §7: Help → Export help… and the scripts' Help global in the real window.</summary>
public sealed class HelpExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "help-export", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [AvaloniaFact]
    public async Task Export_WritesTheWholeHelp()
    {
        var shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        var path = Path.Combine(_dir, "help.md");
        Assert.True(await window.ExportHelpAsync(path));
        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("Welcome to ObjectWorld", text);
        Assert.Contains("Keyboard shortcuts", text);
        Assert.Contains("help.md", shell.StatusMessage);

        Assert.False(await window.ExportHelpAsync(Path.Combine(_dir, "missing", "deeper", "help.md")));
        window.CloseAndFlush();
    }

    [AvaloniaFact]
    public void Scripts_GetTheHelpGlobal()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = new MainWindow(shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(), TestApp.CreateDocument(shell, scripting));
        var help = scripting.Session.Help!;
        var hit = help.Search("keyboard shortcuts", 3)[0];
        Assert.Equal("shell/keyboard", hit.Id);
        Assert.DoesNotContain("**", hit.Snippet);
        Assert.StartsWith("# Keyboard shortcuts", help.Get("shell/keyboard"));
        Assert.Null(help.Get("nope/none"));
        window.CloseAndFlush();
    }
}
