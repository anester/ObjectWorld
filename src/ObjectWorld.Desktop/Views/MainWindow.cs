using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>The trusted host shell: toolbar, explorer, canvas, inspector and diagnostics.</summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    public MainWindow(ShellViewModel shell, RendererRegistry renderers)
    {
        _shell = shell;
        Title = "ObjectWorld";
        Width = 1400;
        Height = 900;

        ViewHost = new WorldViewHost(shell, renderers);

        // World objects render in a fixed light variant so they look the same whatever the OS theme.
        var canvasScroller = new ScrollViewer
        {
            Content = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Light, Child = ViewHost.DesktopCanvas },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var explorer = new ExplorerView(shell) { Width = 260, Margin = new Thickness(8) };
        var inspector = new InspectorView(shell.Inspector) { Width = 320, Margin = new Thickness(8) };
        var diagnosticsList = new DiagnosticsView(shell) { FontFamily = new FontFamily("monospace"), FontSize = 12 };
        var diagnosticsHeader = new TextBlock { Text = "Diagnostics", FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 4) };
        DockPanel.SetDock(diagnosticsHeader, Dock.Top);
        var diagnostics = new DockPanel { Height = 150, Children = { diagnosticsHeader, diagnosticsList } };

        var statusBar = new Border { Padding = new Thickness(8, 4), Child = _status };
        var toolbar = BuildToolbar();

        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(diagnostics, Dock.Bottom);
        DockPanel.SetDock(explorer, Dock.Left);
        DockPanel.SetDock(inspector, Dock.Right);

        Content = new DockPanel
        {
            Children = { toolbar, statusBar, diagnostics, explorer, inspector, canvasScroller },
        };

        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.StatusMessage))
                UpdateStatus();
        };
        UpdateStatus();

        KeyDown += OnKeyDown;
        Closed += (_, _) => ViewHost.Dispose();
    }

    public WorldViewHost ViewHost { get; }

    private Control BuildToolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(8, 6), Orientation = Orientation.Horizontal };

        bar.Children.Add(ToolButton("New world", () => _shell.NewWorld()));
        bar.Children.Add(Separator());

        var interact = new ToggleButton { Content = "Interact mode", Margin = new Thickness(2) };
        ToolTip.SetTip(interact, "Off: design mode (select, drag, resize). On: interact mode (buttons click, text boxes edit).");
        interact.IsCheckedChanged += (_, _) => _shell.Mode = interact.IsChecked == true ? CanvasMode.Interact : CanvasMode.Design;
        bar.Children.Add(interact);
        bar.Children.Add(Separator());

        foreach (var type in _shell.PaletteTypes)
            bar.Children.Add(ToolButton($"+ {type.DisplayName}", () => _shell.CreateFromPalette(type.Key)));
        bar.Children.Add(Separator());

        bar.Children.Add(ToolButton("Bring to front", () => _shell.BringToFront()));
        bar.Children.Add(ToolButton("Send to back", () => _shell.SendToBack()));
        bar.Children.Add(ToolButton("Delete", () => _shell.DeleteSelected()));
        return bar;
    }

    private static Button ToolButton(string text, Action onClick)
    {
        var button = new Button { Content = text, Margin = new Thickness(2) };
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Control Separator() => new Border { Width = 1, Margin = new Thickness(6, 4), Background = Brushes.Gray };

    private void UpdateStatus()
    {
        _status.Text = _shell.StatusMessage ?? "Ready";
        _status.Foreground = _shell.StatusMessage is null ? Brushes.Gray : new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Leave Delete alone while the user is editing text.
        if (e.Key == Key.Delete && e.Source is not TextBox && _shell.Mode == CanvasMode.Design)
        {
            _shell.DeleteSelected();
            e.Handled = true;
        }
    }
}
