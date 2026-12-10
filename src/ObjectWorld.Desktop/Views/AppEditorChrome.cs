using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// What the app editor adds around the canvas (Spec 12 §3): a breadcrumb with <b>Back to world</b>,
/// and a window frame around the app's desktop, so the author sees what users will see. Both are
/// hidden while a world is being edited.
/// </summary>
public sealed class AppEditorChrome
{
    private readonly ShellViewModel _shell;
    private readonly TextBlock _path = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
    private readonly Border _titleBar;

    public AppEditorChrome(ShellViewModel shell, Control desktop)
    {
        _shell = shell;
        var back = new Button { Content = "Back to world", Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(back, "Back to world");
        back.Click += (_, _) => shell.CloseAppEditor();
        AutomationProperties.SetName(_path, "App editor path");
        Breadcrumb = new Border
        {
            Padding = new Thickness(8, 4),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { back, _path } },
        };

        _title.Foreground = Brushes.Black;
        _titleBar = new Border { Height = 30, Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), Child = _title };
        DockPanel.SetDock(_titleBar, Dock.Top);
        Frame = new Border { BorderBrush = Brushes.Gray, Child = new DockPanel { Children = { _titleBar, desktop } } };
        Update();
    }

    public Border Breadcrumb { get; }

    /// <summary>The desktop canvas, with a window frame while an app is being edited.</summary>
    public Border Frame { get; }

    public string Path => _path.Text ?? "";

    /// <param name="running">Run mode shows the app's desktop alone, like a world's.</param>
    public void Update(bool running = false)
    {
        var crumb = running ? null : _shell.AppBreadcrumb;
        Breadcrumb.IsVisible = crumb is not null;
        _titleBar.IsVisible = crumb is not null;
        Frame.BorderThickness = new Thickness(crumb is null ? 0 : 1);
        Frame.Margin = new Thickness(crumb is null ? 0 : 16);
        _path.Text = crumb is { } c ? $"{c.World} › {c.App}" : "";
        _title.Text = crumb?.App ?? "";
    }
}
