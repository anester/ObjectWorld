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
}
