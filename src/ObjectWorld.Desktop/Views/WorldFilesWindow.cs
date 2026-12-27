using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>Settings → World files (Spec 41 §5).</summary>
public sealed class WorldFilesWindow : Window
{
    public WorldFilesWindow(WorldFilesViewModel model)
    {
        Title = "Settings: World files";
        Width = 560;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var limits = new StackPanel { Spacing = 6 };
        foreach (var row in model.Limits)
        {
            var box = new NumericUpDown { Minimum = 0, Value = (decimal)row.Value, Width = 170, FormatString = "0.##" };
            AutomationProperties.SetName(box, row.Label);
            ToolTip.SetTip(box, $"From {row.Min:0.##} to {row.Max:N0}");
            box.ValueChanged += (_, _) => row.Value = (double)(box.Value ?? 0);
            row.PropertyChanged += (_, _) => box.Value = (decimal)row.Value;
            limits.Children.Add(new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = row.Label, Width = 160, VerticalAlignment = VerticalAlignment.Center },
                    box,
                    new TextBlock { Text = row.Unit, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center },
                },
            });
        }

        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var largest = new ItemsControl();
        var message = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        void Sync()
        {
            summary.Text = model.Summary;
            largest.ItemsSource = model.Largest;
            message.Text = model.Message;
        }
        model.PropertyChanged += (_, _) => Sync();
        Sync();

        Button Action(string text, string tip, Func<Task> run)
        {
            var button = new Button { Content = text };
            ToolTip.SetTip(button, tip);
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                try { await run(); }
                finally { button.IsEnabled = true; }
            };
            return button;
        }

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    Heading("Limits on this computer"),
                    limits,
                    Action("Save limits", "Used from now on, for every world opened on this computer.", () => { model.Apply(); return Task.CompletedTask; }),
                    Heading("This world"),
                    summary,
                    new TextBlock { Text = "Largest files", Foreground = Brushes.Gray },
                    largest,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            Action("Clean up", "Delete stored contents that no file, earlier version or undo step uses any more.", model.CleanUpAsync),
                            Action("Check files", "Read every file through and compare it with what was stored.", model.CheckFilesAsync),
                        },
                    },
                    message,
                },
            },
        };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold };
}
