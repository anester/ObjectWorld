using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 13.4: the explorer's Shared code heading, the editor and undo.</summary>
public sealed class SharedCodeTests
{
    private static IEnumerable<string> Rows(ShellViewModel shell) => shell.Explorer.Nodes.Select(n => n.Display);

    [Fact]
    public void FilesAreListedUnderSharedCode_AndCanBeAddedRenamedAndDeleted()
    {
        var shell = TestApp.CreateShell();
        var code = shell.SharedCode;
        Assert.DoesNotContain(ExplorerViewModel.SharedCode, Rows(shell));

        Assert.True(code.Add());
        Assert.True(code.Add());

        Assert.Equal(["Code", "Code2"], code.Files.Select(f => f.Name));
        Assert.Equal("Code2", code.CurrentName);
        Assert.Contains("public static class Code2", code.Text);
        Assert.Equal([ExplorerViewModel.SharedCode, "Code  (Code file)", "Code2  (Code file)"], Rows(shell));
        Assert.Empty(shell.Explorer.ObjectNodes);

        Assert.True(code.Rename("Code2", "Money"));
        Assert.Equal("Money", code.CurrentName);
        Assert.False(code.Rename("Money", "code")); // taken
        Assert.Contains("already a code file", code.Status);

        Assert.True(code.Delete("Money"));
        Assert.Null(code.CurrentName);
        Assert.Equal(["Code"], code.Files.Select(f => f.Name));
    }

    [Fact]
    public void EditsAreKeptUntilApplied_AndCanBeUndone()
    {
        var shell = TestApp.CreateShell();
        var code = shell.SharedCode;
        code.Add();
        var original = code.Text;
        code.Add();
        code.Open("Code");

        code.Text = "public class Changed { }";
        Assert.True(code.IsModified);
        Assert.Equal(original, code.Files[0].Source);
        code.Open("Code2");
        code.Open("Code");
        Assert.Equal("public class Changed { }", code.Text);

        Assert.True(code.Apply());
        Assert.False(code.IsModified);
        Assert.Equal("public class Changed { }", code.Files[0].Source);

        Assert.True(shell.History.Undo());
        Assert.Equal(original, code.Text);
        Assert.True(shell.History.Redo());
        Assert.Equal("public class Changed { }", code.Text);
    }

    [Fact]
    public void ApplyReportsErrors_AndTheBehaviorsItBroke()
    {
        var (shell, _, _) = TestApp.CreateScriptedShell();
        var code = shell.SharedCode;
        code.Add();
        code.Text = "public static class Code { public static int One() => 1; }";
        code.Apply();
        Assert.Equal("Applied.", code.Status);
        var button = shell.Run(new Core.Commands.CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        Assert.True(shell.Run(new Core.Commands.BindBehaviorCommand(button, SlotNames.Click, "Print(Code.One());")).Succeeded);

        code.Text = "public static class Code { }";
        code.Apply();
        Assert.Contains("This change broke:\nGo, Click", code.Status);

        code.Text = "public static class Code {";
        code.Apply();
        Assert.Contains("there are errors", code.Status);
        Assert.Contains("Code(1,", code.Status);
    }

    [AvaloniaFact]
    public void CtrlS_InTheEditor_Applies()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        shell.SharedCode.Add();
        var view = new SharedCodeView(shell.SharedCode, scripting.Language, new FakeDialogs());
        var window = new Window { Content = view, Width = 600, Height = 300 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(shell.SharedCode.Text, view.Editor.Text);

        view.Editor.Text = "public class FromEditor { }";
        var press = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.S, KeyModifiers = KeyModifiers.Control };
        view.Editor.TextArea.RaiseEvent(press);

        Assert.True(press.Handled);
        Assert.Equal("public class FromEditor { }", shell.SharedCode.Files.Single().Source);
        window.Close();
    }

    [AvaloniaFact]
    public void OpeningAFile_ShowsTheSharedCodeTab()
    {
        var shell = TestApp.CreateShell();
        var window = TestApp.CreateWindow(shell);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        shell.SharedCode.Add();

        Assert.Equal(DeveloperTab.SharedCode, window.Panes.DeveloperTab);
        Assert.False(window.Panes.DeveloperCollapsed);
        window.CloseAndFlush();
    }
}
