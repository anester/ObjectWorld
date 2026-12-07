using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AvaloniaEdit.Editing;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Desktop.Views.Code;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 4 §1: the AvaloniaEdit code editor and where it replaces text boxes.</summary>
public sealed class CodeEditorTests
{
    [AvaloniaFact]
    public void Editor_HasCSharpHighlighting_LineNumbers_AndSpacesForTabs()
    {
        var editor = new CodeEditor("C#", "Code");
        Assert.Equal("C#", editor.SyntaxHighlighting?.Name);
        Assert.True(editor.ShowLineNumbers);
        Assert.True(editor.Options.ConvertTabsToSpaces);
        Assert.Equal(4, editor.Options.IndentationSize);
        Assert.Equal("Code", AutomationProperties.GetName(editor));
        Assert.Contains(HelpView.CodeEditorClass, editor.Classes);
    }

    [AvaloniaFact]
    public void TextArea_CountsAsTextInput_ForWindowShortcuts()
    {
        var editor = new CodeEditor();
        var window = new Window { Content = editor };
        window.Show();
        var area = editor.GetVisualDescendants().OfType<TextArea>().Single();
        Assert.True(CodeEditor.IsTextInput(area));
        Assert.True(CodeEditor.Contains(area));
        Assert.False(CodeEditor.IsTextInput(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Workspace_UsesTheCodeEditor_AndCtrlEnterRuns()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        scripting.WorkspaceText = "1 + 1";
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        Assert.Equal("1 + 1", view.Editor.Text);

        view.Editor.Text = "40 + 2";
        Assert.Equal("40 + 2", scripting.WorkspaceText);

        // Raised on the inner text area, as a real key press would be; it tunnels through the editor.
        var press = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.Control };
        view.Editor.TextArea.RaiseEvent(press);
        Assert.True(press.Handled);
        // The view awaits the run on Avalonia's dispatcher, so pump that one as well as the world's.
        shell.PumpUntil(() =>
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            return scripting.Output.Contains("=> 42");
        });
        Assert.Equal("40 + 2", view.Editor.Text); // Ctrl+Enter ran it instead of adding a line
        window.Close();
        scripting.Dispose();
    }

    [Theory]
    [InlineData("f(a[1])", 1, 1, 6)]   // after "f": the "(" right after the caret
    [InlineData("f(a[1])", 7, 1, 6)]   // after the last ")"
    [InlineData("f(a[1])", 4, 3, 5)]   // after "[": its own pair wins over the outer one
    [InlineData("{ x }", 5, 0, 4)]
    public void FindMatch_PairsTheBracketNextToTheCaret(string text, int caret, int first, int second) =>
        Assert.Equal((first, second), BracketHighlighter.FindMatch(text, caret));

    [Theory]
    [InlineData("f(a", 2)]  // unmatched
    [InlineData("abc", 1)]  // no bracket
    [InlineData("", 0)]
    public void FindMatch_IsNull_WithoutAPair(string text, int caret) =>
        Assert.Null(BracketHighlighter.FindMatch(text, caret));

    [AvaloniaFact]
    public void Editor_TracksTheBracketPairAtTheCaret_AndUndoesTyping()
    {
        var editor = new CodeEditor { Text = "if (x) { y(); }" };
        var window = new Window { Content = editor };
        window.Show();
        editor.CaretOffset = 3;
        Assert.Equal((3, 5), editor.Brackets.Match);
        editor.CaretOffset = 1;
        Assert.Null(editor.Brackets.Match);

        editor.Document.Insert(editor.Document.TextLength, " z();");
        Assert.True(editor.CanUndo);
        editor.Undo();
        Assert.Equal("if (x) { y(); }", editor.Text);
        window.Close();
    }

    private static void Await(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(task.IsCompleted, "Timed out waiting for completion.");
    }

    [AvaloniaFact]
    public void Completion_OpensOnDot_AcceptsWithTheSelection_AndDropsStaleResults()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var editor = view.Editor;
        editor.Text = "Selected";
        editor.CaretOffset = editor.Text.Length;

        // Typing "." goes through the text area, as a key press would.
        editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "." });
        Assert.Equal("Selected.", editor.Text);
        Await(view.Completion.Pending);
        var list = Assert.IsType<AvaloniaEdit.CodeCompletion.CompletionWindow>(view.Completion.Window);
        Assert.Contains(list.CompletionList.CompletionData, d => d.Text == "Exists");

        list.CompletionList.SelectedItem = list.CompletionList.CompletionData.First(d => d.Text == "Exists");
        list.CompletionList.RequestInsertion(EventArgs.Empty);
        Assert.Equal("Selected.Exists", editor.Text);
        Assert.Null(view.Completion.Window);

        // Ctrl+Space asks again; typing before the answer arrives drops it.
        var stale = view.Completion.ShowAsync(null);
        editor.Document.Insert(editor.Text.Length, "(");
        Await(stale);
        Assert.Null(view.Completion.Window);
        window.Close();
        Assert.Equal(0, scripting.Language.OpenCount); // closing the editor closes its document
    }

    [AvaloniaFact]
    public void Completion_EscCloses_AndTabInserts()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var editor = view.Editor;
        editor.Text = "World";
        editor.CaretOffset = editor.Text.Length;
        void Type(string text) => editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });
        void Press(Key key) => editor.TextArea.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

        Type(".");
        Await(view.Completion.Pending);
        Assert.NotNull(view.Completion.Window);
        Press(Key.Escape);
        Assert.Null(view.Completion.Window);
        Assert.Equal("World.", editor.Text);

        Type("Lis");
        Await(view.Completion.ShowAsync(null));
        var list = Assert.IsType<AvaloniaEdit.CodeCompletion.CompletionWindow>(view.Completion.Window);
        Assert.Equal("ListObjects", list.CompletionList.SelectedItem?.Text);
        Press(Key.Tab);
        Assert.Equal("World.ListObjects", editor.Text);
        Assert.Null(view.Completion.Window);
        window.Close();
    }

    [AvaloniaFact]
    public void AutomationPeer_SetsTheText_AndOpensCompletion_WithoutKeystrokes()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(view.Editor);
        Assert.Equal(Avalonia.Automation.Peers.AutomationControlType.Edit, peer.GetAutomationControlType());
        Assert.Equal("Workspace code", peer.GetName());

        var value = Assert.IsAssignableFrom<Avalonia.Automation.Provider.IValueProvider>(peer);
        value.SetValue("World.");
        Assert.Equal("World.", value.Value);
        Assert.Equal(6, view.Editor.CaretOffset);

        var expand = Assert.IsAssignableFrom<Avalonia.Automation.Provider.IExpandCollapseProvider>(peer);
        Assert.Equal(Avalonia.Automation.ExpandCollapseState.Collapsed, expand.ExpandCollapseState);
        expand.Expand();
        Await(view.Completion.Pending);
        var list = Assert.IsType<AvaloniaEdit.CodeCompletion.CompletionWindow>(view.Completion.Window);
        Assert.Contains(list.CompletionList.CompletionData, d => d.Text == "ListObjects");
        Assert.Equal(Avalonia.Automation.ExpandCollapseState.Expanded, expand.ExpandCollapseState);
        expand.Collapse();
        Assert.Null(view.Completion.Window);
        window.Close();
    }

    [AvaloniaFact]
    public void Completion_InAFindString_OffersObjectNames_AndInsertsInsideTheQuotes()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        shell.World.Create<ObjectWorld.Core.Handles.LabelObject>("Greeting");
        shell.World.Create<ObjectWorld.Core.Handles.ButtonObject>("Go");
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var editor = view.Editor;
        editor.Text = "World.Find<LabelObject>(";
        editor.CaretOffset = editor.Text.Length;

        // The opening quote opens the list (spec 4 §7), filtered to labels.
        editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "\"" });
        Await(view.Completion.Pending);
        var list = Assert.IsType<AvaloniaEdit.CodeCompletion.CompletionWindow>(view.Completion.Window);
        Assert.Contains(list.CompletionList.CompletionData, d => d.Text == "Greeting");
        Assert.DoesNotContain(list.CompletionList.CompletionData, d => d.Text == "Go");

        list.CompletionList.SelectedItem = list.CompletionList.CompletionData.First(d => d.Text == "Greeting");
        list.CompletionList.RequestInsertion(EventArgs.Empty);
        Assert.StartsWith("World.Find<LabelObject>(\"Greeting", editor.Text, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public void SignatureHelp_OpensOnParen_FollowsArguments_AndClosesPastTheList()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var editor = view.Editor;
        editor.Text = "Math.Max";
        editor.CaretOffset = editor.Text.Length;
        void Type(string text) => editor.TextArea.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });

        Type("(");
        Await(view.Completion.PendingSignatures);
        Assert.NotNull(view.Completion.Insight);
        var overloads = view.Completion.Overloads!;
        Assert.True(overloads.Count > 1);
        Assert.Equal($"{overloads.SelectedIndex + 1} of {overloads.Count}", overloads.CurrentIndexText);
        overloads.SelectedIndex = 1; // Up/Down in the window

        Type("1,");
        Await(view.Completion.PendingSignatures);
        Assert.Same(overloads, view.Completion.Overloads);
        Assert.Equal(1, overloads.SelectedIndex); // the picked overload survives a refresh

        Type("2)");
        Await(view.Completion.PendingSignatures);
        Assert.Null(view.Completion.Insight);
        window.Close();
    }

    [AvaloniaFact]
    public void Squiggles_MarkErrors_AndClearWhenFixed()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        var completion = view.Completion;
        Assert.Equal(TimeSpan.FromMilliseconds(500), ObjectWorld.Desktop.Views.Code.CodeCompletion.MarkerDelay);

        view.Editor.Text = "World.Nope";
        Await(completion.RefreshMarkersAsync());
        var marker = Assert.Single(completion.Squiggles.Markers);
        Assert.True(marker.IsError);
        Assert.Same(marker, completion.Squiggles.At(7));
        Assert.Null(completion.Squiggles.At(2));

        view.Editor.Text = "World";
        Await(completion.RefreshMarkersAsync());
        Assert.Empty(completion.Squiggles.Markers);
        window.Close();
    }

    [AvaloniaFact]
    public void Hover_ShowsTheSymbolsSignature()
    {
        var (_, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var view = new WorkspaceView(scripting);
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        view.Editor.Text = "Math.Max(1, 2)";

        var hover = view.Completion.HoverTextAsync(6);
        Await(hover);
        Assert.StartsWith("int Math.Max(int", hover.Result);
        var none = view.Completion.HoverTextAsync(9);
        Await(none);
        Assert.Null(none.Result);
        window.Close();
    }
}
