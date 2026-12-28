using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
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
    private readonly TextBlock _outdatedText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 8, 0) };
    private readonly StackPanel _outdated;

    public AppEditorChrome(ShellViewModel shell, Control desktop)
    {
        _shell = shell;
        var back = new Button { Content = "Back to world", Margin = new Thickness(0, 0, 12, 0) };
        AutomationProperties.SetName(back, "Back to world");
        back.Click += (_, _) => shell.CloseAppEditor();
        AutomationProperties.SetName(_path, "App editor path");
        RestartButton = new Button { Content = "Restart them" };
        AutomationProperties.SetName(RestartButton, "Restart them");
        RestartButton.Click += (_, _) =>
        {
            if (shell.EditingAppId is not { } app)
                return;
            shell.FlushFileEdits();
            shell.FlushAppEdits();
            Restart?.Invoke(app);
            Update();
        };
        _outdated = new StackPanel { Orientation = Orientation.Horizontal, Children = { _outdatedText, RestartButton } };
        shell.DocumentChanged += (_, _) =>
        {
            if (shell.IsEditingApp)
                Update();
        };
        Breadcrumb = new Border
        {
            Padding = new Thickness(8, 4),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { back, _path, _outdated } },
        };

        _title.Foreground = Brushes.Black;
        _titleBar = new Border { Height = 30, Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), Child = _title };
        DockPanel.SetDock(_titleBar, Dock.Top);
        ResizeGrip = BuildResizeGrip();
        Frame = new Border { BorderBrush = Brushes.Gray, Child = new DockPanel { Children = { _titleBar, new Grid { Children = { desktop, ResizeGrip } } } } };
        Update();
    }

    /// <summary>The handle in the frame's bottom-right corner that resizes the app's window.</summary>
    public Thumb ResizeGrip { get; }

    private Thumb BuildResizeGrip()
    {
        var grip = new Thumb
        {
            Width = 18,
            Height = 18,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            ZIndex = int.MaxValue,
            Template = new FuncControlTemplate<Thumb>((_, _) => new Border
            {
                Background = Brushes.Transparent,
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Data = Geometry.Parse("M 16,4 L 4,16 M 16,9 L 9,16 M 16,14 L 14,16"),
                    Stroke = Brushes.DimGray,
                    StrokeThickness = 1.5,
                },
            }),
        };
        AutomationProperties.SetName(grip, "Resize app window");
        ToolTip.SetTip(grip, "Drag to resize the app's window");
        // Kept unrounded during a drag, so fractional movements on a scaled display add up.
        var size = (Width: 0.0, Height: 0.0);
        grip.DragStarted += (_, _) => size = _shell.AppWindowSize ?? size;
        grip.DragDelta += (_, e) =>
        {
            size = (Math.Max(ShellViewModel.MinAppWindowWidth, size.Width + e.Vector.X),
                Math.Max(ShellViewModel.MinAppWindowHeight, size.Height + e.Vector.Y));
            _shell.ResizeAppWindow(size.Width, size.Height);
        };
        return grip;
    }

    public Border Breadcrumb { get; }

    /// <summary>How many running instances of an app were launched from an older version of it.</summary>
    public Func<ObjectWorld.Core.ObjectId, int>? OutdatedCount { get; set; }

    /// <summary>Closes those instances and launches as many again.</summary>
    public Action<ObjectWorld.Core.ObjectId>? Restart { get; set; }

    public Button RestartButton { get; }

    /// <summary>The notice about older instances; null while there are none.</summary>
    public string? OutdatedNotice => _outdated.IsVisible ? _outdatedText.Text : null;

    /// <summary>The desktop canvas, with a window frame while an app is being edited.</summary>
    public Border Frame { get; }

    public string Path => _path.Text ?? "";

    /// <param name="running">Run mode shows the app's desktop alone, like a world's.</param>
    public void Update(bool running = false)
    {
        var crumb = running ? null : _shell.AppBreadcrumb;
        Breadcrumb.IsVisible = crumb is not null;
        _titleBar.IsVisible = crumb is not null;
        ResizeGrip.IsVisible = crumb is not null;
        Frame.BorderThickness = new Thickness(crumb is null ? 0 : 1);
        Frame.Margin = new Thickness(crumb is null ? 0 : 16);
        _path.Text = crumb is { } c ? $"{c.World} › {c.App}" : "";
        _title.Text = crumb?.App ?? "";
        var older = _shell.EditingAppId is { } app ? OutdatedCount?.Invoke(app) ?? 0 : 0;
        _outdated.IsVisible = older > 0;
        _outdatedText.Text = older == 1 ? "1 instance is running an older version." : $"{older} instances are running an older version.";
    }
}
