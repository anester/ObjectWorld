using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>Shown at startup, before any extension code runs, when extensions are new or changed.</summary>
public sealed class ExtensionApprovalWindow : Window
{
    public ExtensionApprovalWindow(ExtensionApprovalViewModel model)
    {
        Title = "New extensions found — ObjectWorld";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 800;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var list = new StackPanel { Spacing = 12 };
        foreach (var item in model.Items)
        {
            var check = new CheckBox
            {
                Content = new TextBlock { Text = (model.IsUpdate(item) ? "Changed since approved: " : "Load ") + item.Title, FontWeight = FontWeight.SemiBold },
                IsChecked = item.Approve,
            };
            check.IsCheckedChanged += (_, _) => item.Approve = check.IsChecked == true;
            list.Children.Add(new StackPanel
            {
                Children =
                {
                    check,
                    new SelectableTextBlock { Text = item.Details, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 2, 0, 0), Foreground = Brushes.Gray },
                },
            });
        }

        var proceed = new Button { Content = "Continue", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        proceed.Click += (_, _) => Close();

        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                Dock(new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE8, 0xA3)),
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = new TextBlock { Text = model.Warning, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black },
                }, Avalonia.Controls.Dock.Top),
                Dock(new StackPanel
                {
                    Margin = new Thickness(0, 12, 0, 0),
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = "Unchecked extensions are not loaded; you will be asked again next time. Disable them under Help → Extensions to stop being asked.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray },
                        proceed,
                    },
                }, Avalonia.Controls.Dock.Bottom),
                new ScrollViewer { Content = list },
            },
        };
    }

    private static Control Dock(Control control, Avalonia.Controls.Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}

/// <summary>Help → Extensions.</summary>
public sealed class ExtensionsWindow : Window
{
    private static readonly IBrush ProblemBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    public ExtensionsWindow(ExtensionsViewModel model)
    {
        Title = "Extensions";
        Width = 680;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new StackPanel { Spacing = 12 };
        if (model.Rows.Count == 0)
            list.Children.Add(new TextBlock { Text = "No extensions were found.", Foreground = Brushes.Gray });
        foreach (var row in model.Rows)
        {
            var restart = new TextBlock { Text = "Restart ObjectWorld to apply.", Foreground = Brushes.Gray, IsVisible = row.PendingRestart };
            var disable = new CheckBox { Content = "Disabled", IsChecked = row.DisabledNextStart, IsEnabled = row.CanToggle };
            disable.IsCheckedChanged += (_, _) => row.DisabledNextStart = disable.IsChecked == true;
            row.PropertyChanged += (_, _) => restart.IsVisible = row.PendingRestart;

            list.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new DockPanel
                    {
                        Children =
                        {
                            WithDock(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { restart, disable } }, Dock.Right),
                            new TextBlock { Text = row.Title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                        },
                    },
                    new TextBlock { Text = row.StateText, Foreground = row.IsProblem ? ProblemBrush : Brushes.Gray },
                    new SelectableTextBlock { Text = row.Details, TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                },
            });
        }

        var header = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new SelectableTextBlock { Text = model.Summary, TextWrapping = TextWrapping.Wrap });
        if (model.StoreProblem is { } problem)
            header.Children.Add(new TextBlock { Text = problem, Foreground = ProblemBrush, TextWrapping = TextWrapping.Wrap });

        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => Close();

        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { WithDock(header, Dock.Top), WithDock(close, Dock.Bottom), new ScrollViewer { Content = list } },
        };
    }

    private static Control WithDock(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}
