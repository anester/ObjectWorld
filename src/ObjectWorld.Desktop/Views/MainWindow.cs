using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Views;

/// <summary>The trusted host shell: toolbar, explorer, canvas, inspector and diagnostics.</summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ExtensionsViewModel _extensions;
    private ToggleButton _safeModeToggle = null!;
    private bool _closeConfirmed;

    /// <param name="document">Document workflow; by default one using real file dialogs and the local file system.</param>
    /// <param name="environment">Extension catalog and dispatcher; built-ins only when omitted.</param>
    /// <param name="extensions">What was found and loaded at startup, for Help → Extensions.</param>
    public MainWindow(ShellViewModel shell, ScriptingViewModel scripting, RendererRegistry renderers,
        DocumentViewModel? document = null, WorldEnvironment? environment = null, ExtensionsViewModel? extensions = null)
    {
        _shell = shell;
        _scripting = scripting;
        _extensions = extensions ?? ExtensionsViewModel.Empty();
        environment ??= WorldEnvironment.BuiltIn(shell.Dispatcher);
        Document = document ?? new DocumentViewModel(shell, scripting, environment.CreateFileStore(), new AvaloniaDialogService(this),
            environment: environment);
        Title = Document.WindowTitle;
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
        var diagnostics = new DockPanel { Children = { diagnosticsHeader, diagnosticsList } };
        var workspace = new WorkspaceView(scripting) { Margin = new Thickness(8, 0, 0, 0) };

        var bottom = new Grid { Height = 280, ColumnDefinitions = new ColumnDefinitions("3*,4,2*") };
        var bottomSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(bottomSplitter, 1);
        Grid.SetColumn(diagnostics, 2);
        bottom.Children.Add(workspace);
        bottom.Children.Add(bottomSplitter);
        bottom.Children.Add(diagnostics);

        var warning = new TextBlock
        {
            Text = "Scripts run as C# with your full user permissions (files, network, processes). Only open and trust worlds you would run as a program.",
            Foreground = Brushes.Gray,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var statusBar = new Border
        {
            Padding = new Thickness(8, 4),
            Child = new DockPanel { Children = { WithDock(warning, Dock.Right), _status } },
        };
        var menu = BuildMenu();
        var toolbar = BuildToolbar();
        var trustBanner = BuildTrustBanner();

        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(trustBanner, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(explorer, Dock.Left);
        DockPanel.SetDock(inspector, Dock.Right);

        Content = new DockPanel
        {
            Children = { menu, toolbar, trustBanner, statusBar, bottom, explorer, inspector, canvasScroller },
        };

        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.StatusMessage))
                UpdateStatus();
        };
        Document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DocumentViewModel.WindowTitle))
                Title = Document.WindowTitle;
        };
        UpdateStatus();

        KeyDown += OnKeyDown;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            // Close the world first so scripts blocked on world writes are released, then stop scripting.
            Document.OnCleanExit();
            Document.Dispose();
            ViewHost.Dispose();
            _shell.World.Close();
            _scripting.Dispose();
        };
    }

    public WorldViewHost ViewHost { get; }
    public DocumentViewModel Document { get; }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !Document.IsDirty)
            return;
        // Closing must be cancelled synchronously; ask, then close again if the user agrees.
        e.Cancel = true;
        if (await Document.ConfirmDiscardChangesAsync())
        {
            _closeConfirmed = true;
            // Re-entering Close from inside Closing is not reliable; close on the next dispatcher turn.
            Avalonia.Threading.Dispatcher.UIThread.Post(Close);
        }
    }

    private Control BuildMenu()
    {
        MenuItem Item(string header, Func<Task> action, string? gesture = null)
        {
            var item = new MenuItem { Header = header };
            if (gesture is not null)
                item.InputGesture = KeyGesture.Parse(gesture);
            item.Click += async (_, _) => await action();
            return item;
        }

        var file = new MenuItem
        {
            Header = "_File",
            ItemsSource = new object[]
            {
                Item("_New world", Document.NewAsync, "Ctrl+N"),
                Item("_Open…", () => Document.OpenAsync(), "Ctrl+O"),
                Item("Open in _safe mode…", () => Document.OpenAsync(safeMode: true)),
                Item("Open sa_mple world", Document.OpenSampleAsync),
                new Separator(),
                Item("_Save", Document.SaveAsync, "Ctrl+S"),
                Item("Save _as…", Document.SaveAsAsync, "Ctrl+Shift+S"),
                new Separator(),
                Item("Open _backup of this world", Document.OpenBackupAsync),
                Item("Open _recovery (autosave) file…", Document.OpenRecoveryAsync),
                new Separator(),
                Item("E_xit", () => { Close(); return Task.CompletedTask; }),
            },
        };
        var tools = new MenuItem
        {
            Header = "_Tools",
            ItemsSource = new object[]
            {
                Item("_Secrets…", async () =>
                {
                    await new SecretsWindow(new SecretsViewModel(_scripting.Secrets)).ShowDialog(this);
                    _shell.Inspector.RefreshSecretNames();
                }),
            },
        };
        var help = new MenuItem
        {
            Header = "_Help",
            ItemsSource = new object[]
            {
                Item("_Extensions…", () => new ExtensionsWindow(_extensions).ShowDialog(this)),
            },
        };
        return new Menu { ItemsSource = new[] { file, tools, help } };
    }

    private Control BuildTrustBanner()
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Black };
        var trust = new Button { Content = "Trust this world for this session", Margin = new Thickness(12, 0, 0, 0) };
        trust.Click += (_, _) => _scripting.TrustWorld();
        var banner = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE8, 0xA3)),
            Padding = new Thickness(12, 6),
            Child = new DockPanel { Children = { WithDock(trust, Dock.Right), text } },
        };

        void Sync()
        {
            banner.IsVisible = !_scripting.IsTrusted;
            var count = _scripting.BehaviorCount;
            text.Text = $"Opened from a file: its {count} behavior{(count == 1 ? "" : "s")} will not run until you trust it. " +
                "Trusted scripts run with your full user permissions. Only trust worlds from sources you trust.";
            _safeModeToggle.IsChecked = _scripting.SafeMode;
        }
        _scripting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ScriptingViewModel.IsTrusted) or nameof(ScriptingViewModel.SafeMode) or nameof(ScriptingViewModel.Session))
                Sync();
        };
        Sync();
        return banner;
    }

    private static Control WithDock(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private Control BuildToolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(8, 6), Orientation = Orientation.Horizontal };

        bar.Children.Add(ToolButton("New", () => _ = Document.NewAsync()));
        bar.Children.Add(ToolButton("Open…", () => _ = Document.OpenAsync()));
        bar.Children.Add(ToolButton("Save", () => _ = Document.SaveAsync()));
        bar.Children.Add(Separator());

        var interact = new ToggleButton { Content = "Interact mode", Margin = new Thickness(2) };
        ToolTip.SetTip(interact, "Off: design mode (select, drag, resize). On: interact mode (buttons click, text boxes edit).");
        interact.IsCheckedChanged += (_, _) => _shell.Mode = interact.IsChecked == true ? CanvasMode.Interact : CanvasMode.Design;
        bar.Children.Add(interact);

        var safeMode = _safeModeToggle = new ToggleButton { Content = "Safe mode", Margin = new Thickness(2) };
        ToolTip.SetTip(safeMode, "Disable all authored behaviors and pause clocks. Workspace scripts still run when you press Run.");
        safeMode.IsCheckedChanged += (_, _) => _scripting.SafeMode = safeMode.IsChecked == true;
        bar.Children.Add(safeMode);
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

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Func<Task<bool>>? command = e.Key switch
            {
                Key.S when e.KeyModifiers.HasFlag(KeyModifiers.Shift) => Document.SaveAsAsync,
                Key.S => Document.SaveAsync,
                Key.O => () => Document.OpenAsync(),
                Key.N => Document.NewAsync,
                _ => null,
            };
            if (command is not null)
            {
                e.Handled = true;
                await command();
                return;
            }
        }

        // Leave Delete alone while the user is editing text.
        if (e.Key == Key.Delete && e.Source is not TextBox && _shell.Mode == CanvasMode.Design)
        {
            _shell.DeleteSelected();
            e.Handled = true;
        }
    }
}
