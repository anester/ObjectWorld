using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Desktop.Views;

/// <summary>The Shared code tab: the code editor for one file, with New, Rename, Delete and Apply (Ctrl+S).</summary>
public sealed class SharedCodeView : DockPanel
{
    /// <summary>The C# editor, for tests.</summary>
    public Code.CodeEditor Editor { get; }

    /// <summary>The editor's completion list.</summary>
    public Code.CodeCompletion Completion { get; }

    public SharedCodeView(SharedCodeViewModel code, ScriptLanguageService language, IDialogService dialogs)
    {
        var editor = new Code.CodeEditor("C#", "Shared code editor");
        ToolTip.SetTip(editor, "Classes, records and enums that every behavior and the workspace can use. Ctrl+S applies.");
        Editor = editor;
        Completion = new Code.CodeCompletion(editor, language,
            () => language.OpenCodeFile(() => [.. code.Files.Where(f => f.Name != code.CurrentName)]));

        var title = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var add = new Button { Content = "New file" };
        var rename = new Button { Content = "Rename…" };
        var delete = new Button { Content = "Delete" };
        var apply = new Button { Content = "Apply" };
        AutomationProperties.SetName(add, "New code file");
        AutomationProperties.SetName(rename, "Rename code file");
        AutomationProperties.SetName(delete, "Delete code file");
        AutomationProperties.SetName(apply, "Apply shared code");
        var status = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 90, FontSize = 12 };
        AutomationProperties.SetName(status, "Shared code status");

        var syncing = false;
        void Sync()
        {
            var open = code.CurrentName is not null;
            title.Text = open ? code.CurrentName + (code.IsModified ? " *" : "") : "Shared code";
            add.IsEnabled = code.CanAdd;
            rename.IsEnabled = delete.IsEnabled = open;
            apply.IsEnabled = code.IsModified;
            editor.IsEnabled = open;
            status.Text = code.Status;
            status.IsVisible = code.Status.Length > 0;
            if (editor.Text != code.Text)
            {
                syncing = true;
                editor.Text = code.Text;
                syncing = false;
            }
        }

        editor.TextChanged += (_, _) =>
        {
            if (!syncing)
                code.Text = editor.Text;
        };
        add.Click += (_, _) => code.Add();
        rename.Click += async (_, _) =>
        {
            if (code.CurrentName is { } name && await dialogs.PromptTextAsync("Rename code file", "Name", name) is { } newName)
                code.Rename(name, newName);
        };
        delete.Click += async (_, _) =>
        {
            if (code.CurrentName is { } name && await dialogs.ConfirmAsync("Delete code file", $"Delete '{name}'? Undo brings it back.", "Delete"))
                code.Delete(name);
        };
        apply.Click += (_, _) => code.Apply();
        editor.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.S && e.KeyModifiers == KeyModifiers.Control && code.CurrentName is not null)
            {
                e.Handled = true;
                code.Apply();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        code.Changed += (_, _) => Sync();
        Sync();

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(0, 4),
            Children = { title, add, rename, delete, apply },
        };
        SetDock(toolbar, Dock.Top);
        SetDock(status, Dock.Bottom);
        Children.Add(toolbar);
        Children.Add(status);
        Children.Add(editor);
    }
}
