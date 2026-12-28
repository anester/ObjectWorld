using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>The folders a world or an app needs before it opens (Spec 42 §5): choose each, try again, or cancel.</summary>
public sealed class RequiredMountsDialog : Window
{
    private readonly RequiredMountsViewModel _model;
    private readonly IDialogService _dialogs;
    private readonly StackPanel _rows = new() { Spacing = 12 };
    private readonly Button _accept;
    private readonly Button _again = new() { Content = "Try again", MinWidth = 90 };

    /// <param name="dialogs">What asks for a folder; a host's own over this window when not given.</param>
    public RequiredMountsDialog(RequiredMountsViewModel model, IDialogService? dialogs = null)
    {
        _model = model;
        _dialogs = dialogs ?? new AvaloniaDialogService(this);
        (Title, Width, SizeToContent, CanResize) = ("Folders needed", 560, SizeToContent.Height, false);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _accept = new Button { Content = model.AcceptLabel, MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        _accept.Click += (_, _) =>
        {
            if (_model.CanAccept)
                Close(true);
        };
        _again.Click += (_, _) => _ = _model.CheckAsync();
        cancel.Click += (_, _) => Close(false);
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = model.Explanation, TextWrapping = TextWrapping.Wrap },
                new ScrollViewer { Content = _rows, MaxHeight = 360 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { _again, _accept, cancel } },
            },
        };
        _model.Changed += Update;
        Closed += (_, _) => _model.Changed -= Update;
        Rebuild();
    }

    private void Update()
    {
        if (Dispatcher.UIThread.CheckAccess())
            Rebuild();
        else
            Dispatcher.UIThread.Post(Rebuild);
    }

    private void Rebuild()
    {
        _accept.IsEnabled = _model.CanAccept;
        _again.IsVisible = _model.Rows.Any(r => r is { IsChecking: false, IsReady: false, Folder: not null });
        _rows.Children.Clear();
        foreach (var row in _model.Rows)
        {
            var name = row.Mount.Name;
            var choose = new Button { Content = row.Folder is null ? "Choose folder…" : "Change folder…", VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetName(choose, $"Choose folder for {name}");
            choose.Click += (_, _) => _ = _model.ChooseAsync(name, _dialogs);
            DockPanel.SetDock(choose, Dock.Right);
            var text = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 8, 0), Children = { new TextBlock { Text = name, FontWeight = FontWeight.SemiBold } } };
            void Line(string line, IBrush? brush = null)
            {
                var block = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap };
                if (brush is not null)
                    block.Foreground = brush;
                text.Children.Add(block);
            }
            if (row.Mount.Purpose.Length > 0)
                Line(row.Mount.Purpose);
            Line(row.Mount.FileTypes.Trim().Length > 0 ? $"Files: {row.Mount.FileTypes}" : "All files", Brushes.Gray);
            if (row.Folder is { } folder)
                Line(folder, Brushes.Gray);
            if (row.IsChecking)
                Line("Looking for it…", Brushes.Gray);
            else if (row.Problem.Length > 0)
                Line(row.Problem, Brushes.Firebrick);
            _rows.Children.Add(new DockPanel { Children = { choose, text } });
        }
    }
}
