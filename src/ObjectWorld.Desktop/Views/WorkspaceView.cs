using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>C# workspace: editor, Run/Cancel, status, and output. Ctrl+Enter runs.</summary>
public sealed class WorkspaceView : DockPanel
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");

    public WorkspaceView(ScriptingViewModel scripting)
    {
        var editor = new TextBox
        {
            Classes = { HelpView.CodeEditorClass },
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = Mono,
            FontSize = 12,
            Text = scripting.WorkspaceText,
            PlaceholderText = "C# statements or an expression. Globals: World, Selected, Print, CancellationToken. Ctrl+Enter runs.",
        };
        editor.TextChanged += (_, _) => scripting.WorkspaceText = editor.Text ?? "";

        var output = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = Mono,
            FontSize = 12,
        };

        var run = new Button { Content = "Run" };
        var cancel = new Button { Content = "Cancel", IsEnabled = false };
        var clear = new Button { Content = "Clear output" };
        var status = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray, Margin = new Thickness(8, 0) };

        async Task Run()
        {
            if (!scripting.IsRunning)
                await scripting.RunAsync();
        }

        run.Click += async (_, _) => await Run();
        cancel.Click += (_, _) => scripting.Cancel();
        clear.Click += (_, _) => scripting.ClearOutput();
        editor.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                e.Handled = true;
                await Run();
            }
        };

        void Sync()
        {
            run.IsEnabled = !scripting.IsRunning;
            cancel.IsEnabled = scripting.IsRunning;
            status.Text = scripting.Status;
            if (editor.Text != scripting.WorkspaceText)
                editor.Text = scripting.WorkspaceText;
            if (output.Text != scripting.Output)
            {
                output.Text = scripting.Output;
                output.CaretIndex = output.Text.Length;
            }
        }
        scripting.PropertyChanged += (_, _) => Sync();
        Sync();

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(0, 4),
            Children =
            {
                new TextBlock { Text = "Workspace", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) },
                run, cancel, clear, status,
            },
        };
        SetDock(toolbar, Dock.Top);

        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("*,4,*") };
        Grid.SetColumn(output, 2);
        split.Children.Add(editor);
        split.Children.Add(new GridSplitter { ResizeDirection = GridResizeDirection.Columns });
        Grid.SetColumn(split.Children[1], 1);
        split.Children.Add(output);

        Children.Add(toolbar);
        Children.Add(split);
    }
}
