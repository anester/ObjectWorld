using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Help;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Hosting.Help;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Views;

/// <summary>The trusted host shell: menus, ribbons, explorer, canvas, inspector and diagnostics.</summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ExtensionsViewModel _extensions;

    /// <param name="document">Document workflow; by default one using real file dialogs and the local file system.</param>
    /// <param name="environment">Extension catalog and dispatcher; built-ins only when omitted.</param>
    /// <param name="extensions">What was found and loaded at startup, for Help → Extensions.</param>
    /// <param name="settings">Per-user favorites; in memory with the defaults when omitted.</param>
    /// <param name="library">The world library when <paramref name="document"/> is omitted; a scratch one in the temp folder otherwise.</param>
    public MainWindow(ShellViewModel shell, ScriptingViewModel scripting, RendererRegistry renderers,
        DocumentViewModel? document = null, WorldEnvironment? environment = null, ExtensionsViewModel? extensions = null,
        UserSettingsStore? settings = null, WorldLibrary? library = null, IHelp? help = null, TimeProvider? time = null)
    {
        _shell = shell;
        _helpSource = help;
        _helpCatalog = environment?.Catalog;
        scripting.Help = CreateScriptHelp();
        _scripting = scripting;
        _extensions = extensions ?? ExtensionsViewModel.Empty();
        environment ??= WorldEnvironment.BuiltIn(shell.Dispatcher);
        Dialogs = new AvaloniaDialogService(this);
        var notification = new WindowsNotification(this);
        SystemNotify = notification.Show;
        Closed += (_, _) => notification.Dispose();
        _scripting.PopupRequested += message => Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowPopup(message));
        _scripting.Confirmer = (title, message, cancellationToken) =>
            Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AskAsync(title, message, cancellationToken));
        _scripting.Prompter = (title, message, cancellationToken) =>
            Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AskTextAsync(title, message, cancellationToken));
        _scripting.MountPicker = (name, mount, cancellationToken) =>
            Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => AskFileAsync(name, mount, cancellationToken));
        Document = document ?? new DocumentViewModel(shell, scripting,
            library ?? new WorldLibrary(Path.Combine(Path.GetTempPath(), "ObjectWorld", "ScratchLibrary"), registryFactory: environment.Catalog.CreateTypeRegistry),
            Dialogs, environment: environment);
        Apps = new AppSharingViewModel(shell, new AppLibrary(Document.Library.Root), Document.Dialogs, environment.Catalog.CreateTypeRegistry, () => scripting.Secrets);
        shell.AppSharing = Apps;
        Title = Document.WindowTitle;
        Width = 1400;
        Height = 900;

        // Before the canvas: a File browser on it needs these.
        settings ??= new UserSettingsStore(null, RibbonViewModel.DefaultFavorites);
        FileViews = environment.CreateFileViews();
        FileWindows = new FileWindows(this, FileViews, settings, url => shell.OpenUrl(url));
        shell.FileServices = new Rendering.FileServices(environment.Catalog.FileTypes, FileViews, Dialogs, (world, id, run, type, readOnly) => FileWindows.Show(world, id, run, type, readOnly) is { } window ? window.Close : null,
            (name, contents) => FileWindows.ShowMounted(name, contents, shell.World.Types), FileWindows.Sets, (request, world) => FileWindows.ShowTogether(request, world).Close);
        ViewHost = new WorldViewHost(shell, renderers, time);
        Instances = new InstanceWindows(shell, scripting, renderers, ViewHost, time);
        // After the views have applied a change (handlers run in order), so overlaps use the new bounds.
        shell.Inspector.BehindNativeSurface = ViewHost.IsBehindNativeSurface;
        shell.WorldChanged += (_, _) => shell.Inspector.RefreshAirspace();

        // World objects render in a fixed light variant so they look the same whatever the OS theme.
        // Run mode scales the desktop (runScale) through the layout transform; the editor shows it at 100%.
        AppEditor = new AppEditorChrome(shell, ViewHost.DesktopCanvas)
        {
            OutdatedCount = app => scripting.Apps?.Outdated(app).Count ?? 0,
            Restart = app => _ = scripting.RestartAppAsync(app),
        };
        _canvasScale = new LayoutTransformControl { Child = new ThemeVariantScope { RequestedThemeVariant = ThemeVariant.Light, Child = AppEditor.Frame } };
        // A tool dragged from the Tools panel is created where it is dropped (Spec 28 §2).
        DragDrop.SetAllowDrop(ViewHost.DesktopCanvas, true);
        DragDrop.AddDragOverHandler(ViewHost.DesktopCanvas, (_, e) =>
        {
            e.DragEffects = (ToolDrag.TypeKeyOf(e) is not null || FilesView.FilesOf(e).Count > 0) && shell.Mode == CanvasMode.Design ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(ViewHost.DesktopCanvas, (_, e) =>
        {
            if (shell.Mode != CanvasMode.Design)
                return;
            var at = e.GetPosition(ViewHost.DesktopCanvas);
            if (ToolDrag.TypeKeyOf(e) is { } typeKey)
                shell.CreateFromPalette(typeKey, (at.X, at.Y));
            else if (FilesView.FilesOf(e) is { Count: > 0 } files)
                shell.AddFiles(files, (at.X, at.Y));
            else
                return;
            e.Handled = true;
        });
        var canvasScroller = new ScrollViewer
        {
            Content = _canvasScale,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _canvasScroller = canvasScroller;
        canvasScroller.SizeChanged += (_, _) => ApplyRunScale();
        // A stretching desktop (Spec 8 §3) takes the viewport's size, scroll bars excluded.
        canvasScroller.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ViewportProperty)
                ApplyViewport();
        };
        shell.WorldChanged += (_, change) =>
        {
            if (change.ObjectId == shell.World.RootId || change.ObjectId == shell.World.DesktopId)
                ApplyRunScale();
        };
        // The app editor's canvas follows the app's window size.
        shell.DocumentChanged += (_, change) =>
        {
            if (change.ObjectId == shell.EditingAppId)
                ApplyViewport();
        };
        shell.WorldReplaced += (_, _) =>
        {
            AppEditor.Update(RunMode?.IsRunning == true);
            ApplyViewport();
            ApplyRunScale();
        };

        _settings = settings;
        Document.SetFileLimits(settings.WorldFiles);
        Apps.Library.FileLimits = settings.WorldFiles;
        Panes = new PaneLayoutViewModel(shell, settings, Document.Library.StateFolder);
        Tools = HostToolsViewModel.FromCatalog(shell, environment.Catalog);
        Edits = new EditOperations(shell, () => Clipboard is { } clipboard ? new AvaloniaClipboard(clipboard) : null);
        ObjectMenu = new ObjectMenu(shell, Edits, Dialogs, () => Clipboard is { } board ? new AvaloniaClipboard(board) : null,
            id => ViewHost.Views.TryGetValue(id, out var view) && view is Rendering.WindowView window ? window.CloseAsync() : Task.FromResult(false),
            showProperties: () => Panes.SetInspectorCollapsed(false));
        ViewHost.ObjectMenu = ObjectMenu;
        shell.SnapToGrid = Panes.Layout.SnapToGrid;
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ShellViewModel.SnapToGrid))
                return;
            Panes.SetSnapToGrid(shell.SnapToGrid);
            ShowGrid();
        };
        _filesMemory = new ExplorerMemory(Document.Library.StateFolder);
        FilesModel = new FilesViewModel(FilesHostOf(shell), environment.Catalog.FileTypes, Dialogs);
        FilesModel.Restore(_filesMemory.LoadFiles(shell.World.WorldId) ?? new FilesViewState());
        _filesWorld = shell.World.WorldId;
        FilesModel.OpenRequested += (id, type) => FileWindows.Show(shell.World, id, shell.Run, type);
        FilesModel.Sets = FileWindows.Sets;
        FilesModel.TogetherRequested += (view, files) =>
        {
            var access = new Core.Files.WorldFileAccess(FilesModel.World);
            FileWindows.ShowTogether(new Rendering.FileSetRequest(view, [.. files.Select(id => new Core.Files.WorldFileItem(access, FilesModel.Files.PathOf(id)))]), FilesModel.World);
        };
        Document.LibraryShower = ShowLibraryAsync;
        Document.Library.Duplicated += (from, to) => shell.MountChoices.CopyWorld(from, to);
        Document.Library.DeletedForGood += world => shell.MountChoices.RemoveWorld(world);
        PersonalMounts = new PersonalMountsViewModel(settings, FilesModel, Dialogs, shell.OwnFolders = () => [Document.Library.Root, .. OwnFolders]);
        DeclaredMounts = new DeclaredMountsViewModel(shell, FilesModel, Dialogs);
        DeclaredMounts.OpenRequested += (name, contents) => FileWindows.ShowMounted(name, contents, shell.World.Types);
        DeclaredMounts.Sets = PersonalMounts.Sets = FileWindows.Sets;
        DeclaredMounts.TogetherRequested += request => FileWindows.ShowTogether(request, shell.World);
        PersonalMounts.TogetherRequested += request => FileWindows.ShowTogether(request, null);
        PersonalMountsView.OfferCopyOn(ViewHost.DesktopCanvas, DeclaredMounts);
        PersonalMounts.OpenRequested += (name, contents) => FileWindows.ShowMounted(name, contents, shell.World.Types);
        PersonalMountsView.OfferCopyOn(ViewHost.DesktopCanvas, PersonalMounts);
        Closed += (_, _) =>
        {
            PersonalMounts.Dispose();
            DeclaredMounts.Dispose();
        };
        shell.WorldReplaced += (_, _) =>
        {
            SaveFilesView();
            _filesWorld = shell.World == shell.DocumentWorld ? shell.World.WorldId : default;
            FilesModel.SetHost(FilesHostOf(shell), _filesWorld == default ? null : _filesMemory.LoadFiles(_filesWorld));
            FileWindows.CloseExcept(shell.World, shell.DocumentWorld);
        };
        var explorer = BuildLeftDock(new ExplorerView(shell, Edits) { Dialogs = Dialogs, ObjectMenu = ObjectMenu }, _toolsHost);
        var inspector = new InspectorView(shell.Inspector, Dialogs);
        PersonalMountsView.OfferCopyOn(inspector, PersonalMounts);
        PersonalMountsView.OfferCopyOn(inspector, DeclaredMounts);
        DockPanel.SetDock(AppEditor.Breadcrumb, Dock.Top);
        // The bar takes its height from the desktop (Spec 15 §1): the scroller, and so a stretching desktop, is just what is left.
        Taskbar = new TaskbarView(shell, () => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(ViewHost.DesktopCanvas).OfType<WindowView>()
            .Where(w => !Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(w).OfType<WindowView>().Any()));
        DockPanel.SetDock(Taskbar, Dock.Bottom);
        var canvasArea = new DockPanel { Children = { AppEditor.Breadcrumb, Taskbar, canvasScroller } };
        Frame = new PaneFrame(Panes, explorer, canvasArea, inspector, BuildDeveloperPane(), _helpHost);
        Panes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PaneLayoutViewModel.HelpCollapsed) && !Panes.HelpCollapsed)
                EnsureHelp();
        };
        if (!Panes.HelpCollapsed)
            EnsureHelp();
        shell.Inspector.RenameRequested += (_, _) =>
        {
            Panes.SetInspectorCollapsed(false);
            Avalonia.Threading.Dispatcher.UIThread.Post(inspector.FocusName);
        };

        var statusBar = new Border
        {
            Padding = new Thickness(8, 4),
            Child = new DockPanel { Children = { WithDock(BuildProblemsBadge(), Dock.Right), WithDock(BuildTrustIndicator(), Dock.Right), WithDock(BuildSaveIndicator(), Dock.Right), WithDock(BuildFilesWarning(), Dock.Right), _status } },
        };
        Ribbon = new RibbonViewModel(shell, BuildHostCommands(), Tools, settings);
        var menu = BuildMenu();
        _scripting.PropertyChanged += (_, _) => Ribbon.RefreshState();
        var toolbar = new RibbonView(Ribbon, Document.Dialogs);
        _toolsHost.Content = new ToolsView(new ToolsTreeViewModel(Ribbon));
        var trustBanner = BuildTrustBanner();

        RunMode = new RunModeViewModel(shell, Document, scripting);
        var runBar = BuildRunBar();

        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(trustBanner, Dock.Top);
        DockPanel.SetDock(runBar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);

        _toasts = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            MaxWidth = 380,
        };
        // The run bar sits above the canvas, or over it while it auto-hides in full screen (Spec 8 §2).
        DockPanel.SetDock(_band, Dock.Top);
        DockPanel.SetDock(_runBarDocked, Dock.Top);
        _runBarOverlay.VerticalAlignment = VerticalAlignment.Top;
        _runBarDocked.Children.Add(runBar);
        Content = new DockPanel
        {
            Children = { menu, toolbar, _band, trustBanner, _runBarDocked, statusBar, new Grid { Children = { Frame, _toasts, _runBarOverlay } } },
        };
        RunBarHiding = new RunBarAutoHide(time, post: a => Avalonia.Threading.Dispatcher.UIThread.Post(a));
        RunBarHiding.PropertyChanged += (_, _) => ApplyRunBar();
        FullScreenChanged += ApplyRunBar;
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            var y = e.GetPosition(this).Y;
            RunBarHiding.PointerMoved(atTopEdge: y <= 2, overBar: RunBarShown && y <= runBar.Bounds.Height);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerExited += (_, _) => RunBarHiding.PointerExited();
        RunMode.MessageArrived += ShowToast;
        _editorChrome = [menu, toolbar, trustBanner, statusBar];
        _runBar = runBar;
        if (runBar is Border bar)
            bar.Bind(Border.BackgroundProperty, this.GetObservable(BackgroundProperty));
        _runBarSlide.Transitions = [new Avalonia.Animation.DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(150) }];
        runBar.RenderTransform = _runBarSlide;
        RunMode.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(RunModeViewModel.Mode))
                return;
            ApplyShellMode();
            AppEditor.Update(RunMode.IsRunning);
            ApplyViewport();
        };
        ApplyShellMode();
        RestorePlacement();
        ShowGrid();
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.StatusMessage))
                UpdateStatus();
        };
        Document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DocumentViewModel.WindowTitle))
                return;
            Title = Document.WindowTitle;
            UpdateBand();
        };
        UpdateBand();
        UpdateStatus();

        KeyDown += OnKeyDown;
        AddHandler(KeyDownEvent, OnArrowKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Closed += (_, _) =>
        {
            if (RunMode.IsRunning)
                RememberRunWindowSize();
            // Close the world first so scripts blocked on world writes are released, then stop scripting.
            // A maximized or minimized window keeps the normal size and position it had before.
            // Full screen saves the placement the window had before it (Spec 8 §1), never the screen bounds.
            if (_beforeFullScreen is { } before && WindowState == WindowState.FullScreen)
            {
                if (before.State == WindowState.Normal)
                    Panes.SaveWindow(before.Width, before.Height, before.Position.X, before.Position.Y, maximized: false);
                else
                    Panes.SaveWindow(Panes.Layout.WindowWidth ?? before.Width, Panes.Layout.WindowHeight ?? before.Height, Panes.Layout.WindowX ?? before.Position.X, Panes.Layout.WindowY ?? before.Position.Y, maximized: true);
            }
            else if (WindowState == WindowState.Normal)
                Panes.SaveWindow(Width, Height, Position.X, Position.Y, maximized: false);
            else if (WindowState == WindowState.Maximized)
                Panes.SaveWindow(Panes.Layout.WindowWidth ?? Width, Panes.Layout.WindowHeight ?? Height, Panes.Layout.WindowX ?? Position.X, Panes.Layout.WindowY ?? Position.Y, maximized: true);
            Panes.SaveExplorerView();
            SaveFilesView();
            _shell.CloseAppEditor();
            Document.Leave(); // save, or drop an empty untitled world
            Document.Dispose();
            Ribbon.Dispose();
            RunBarHiding.Dispose();
            Panes.Dispose();
            Tools.Dispose();
            Instances.Dispose();
            ViewHost.Dispose();
            _shell.World.Close();
            _scripting.Dispose();
        };
    }

    private readonly UserSettingsStore _settings;

    /// <summary>Settings → World files (Spec 41 §5).</summary>
    public WorldFilesViewModel CreateWorldFilesSettings() => new(Document, _settings, limits => Apps.Library.FileLimits = limits);

    private Task ShowWorldFilesSettingsAsync() => new WorldFilesWindow(CreateWorldFilesSettings()).ShowDialog(this);

    /// <summary>In the status bar, only while the world's files take more than the warning size; opens the settings page.</summary>
    private Button BuildFilesWarning()
    {
        var button = new Button { Padding = new Thickness(6, 0), Margin = new Thickness(0, 0, 8, 0), MinHeight = 20 };
        ToolTip.SetTip(button, "This world's files take a lot of space. Click to see the largest ones and clean up.");
        void Sync()
        {
            button.IsVisible = Document.FilesWarning is not null;
            button.Content = Document.FilesWarning;
        }
        Document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DocumentViewModel.FilesWarning))
                Sync();
        };
        button.Click += async (_, _) => await ShowWorldFilesSettingsAsync();
        Sync();
        return button;
    }

    private readonly IHelp? _helpSource;
    private readonly ExtensionCatalog? _helpCatalog;
    private readonly ContentControl _helpHost = new();
    private Lazy<IHelp>? _helpData;

    /// <summary>All help, built on first use (also from the script thread) so startup doesn't read any topics.</summary>
    public IHelp HelpData => (_helpData ??= new Lazy<IHelp>(() => _helpSource ?? new HelpCatalog(
        _helpCatalog ?? WorldEnvironment.BuiltIn(_shell.Dispatcher).Catalog,
        HostHelp.Providers,
        _extensions.Rows.Where(r => r.Info.Manifest is not null).ToDictionary(r => r.Info.Id, r => r.Info.Manifest!.Name),
        _shell.World.Diagnostics))).Value;

    /// <summary>The scripts' read-only <c>Help</c> global over <see cref="HelpData"/>.</summary>
    private ScriptHelp CreateScriptHelp() => new(
        (query, max) => [.. HelpData.Search(query, max).Select(h => new HelpSearchHit(h.Topic.Id, h.Topic.Title, h.Snippet.Replace("**", "")))],
        id => HelpData.Get(id)?.Markdown);

    /// <summary>
    /// Help → Export help…: writes the whole help as one Markdown file. <paramref name="path"/> skips
    /// the dialog (for tests). False when cancelled or the file can't be written.
    /// </summary>
    public async Task<bool> ExportHelpAsync(string? path = null)
    {
        path ??= await Dialogs.PickMarkdownSavePathAsync("Export help", "ObjectWorld help.md");
        if (path is null)
            return false;
        try
        {
            await File.WriteAllTextAsync(path, HelpData.All());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowStatus($"Help not exported: {ex.Message}", isError: true);
            return false;
        }
        _shell.ShowStatus($"Help exported to {path}.");
        return true;
    }

    /// <summary>The help pane's state; null until help is first opened.</summary>
    public HelpViewModel? Help { get; private set; }

    private HelpViewModel EnsureHelp()
    {
        if (Help is null)
        {
            Help = new HelpViewModel(HelpData, url => _shell.OpenUrl(url));
            _helpHost.Content = new HelpView(Help);
        }
        return Help;
    }

    /// <summary>
    /// F1 or Help → Help topics (spec 5 §5): opens the help pane on the selected object's type, on
    /// the help for the symbol at the caret in a code editor (spec 4 §6; scripting help when it has
    /// none), or where it was. In a code editor the pane opens when the symbol lookup ends.
    /// </summary>
    public void ShowHelp(object? source = null) => _ = ShowHelpAsync(source);

    /// <inheritdoc cref="ShowHelp"/>
    public async Task ShowHelpAsync(object? source = null)
    {
        var code = Code.CodeEditor.From(source);
        IReadOnlyList<string> symbolTypes = code?.Completion is { } completion ? await completion.HelpTypesAtCaretAsync() : [];
        var help = EnsureHelp();
        var opened = help.OpenForCode(symbolTypes);
        opened = opened || (code is not null || source is TextBox editor && editor.Classes.Contains(HelpView.CodeEditorClass)) && help.OpenScripting();
        if (!opened && _shell.SelectedSnapshot is { } selected && !Code.CodeEditor.IsTextInput(source))
            opened = help.OpenForType(selected.TypeKey);
        if (!opened)
            help.OpenDefault();
        Panes.SetHelpCollapsed(false);
    }

    /// <summary>Run mode hides the panes, so its ☰ menu opens help in a window of its own.</summary>
    public Window ShowHelpWindow()
    {
        var help = new HelpViewModel(HelpData, url => _shell.OpenUrl(url));
        help.OpenDefault();
        var window = new Window
        {
            Title = "ObjectWorld Help",
            Width = 900,
            Height = 700,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new HelpView(help) { Margin = new Thickness(8) },
        };
        window.Show(this);
        return window;
    }

    /// <summary>The app library: save, insert, import, export and update (Spec 16).</summary>
    public AppSharingViewModel Apps { get; }

    public WorldViewHost ViewHost { get; }

    /// <summary>The taskbar along the bottom of the desktop (Spec 15).</summary>
    public TaskbarView Taskbar { get; }

    /// <summary>The windows of running app instances.</summary>
    public InstanceWindows Instances { get; }
    public DocumentViewModel Document { get; }

    /// <summary>The editor or run mode (Spec 3).</summary>
    public RunModeViewModel RunMode { get; }

    private readonly Control[] _editorChrome;
    private readonly Control _runBar;

    /// <summary>The editor's menu, ribbons, banner and status bar, all hidden in run mode.</summary>
    public IReadOnlyList<Control> EditorChrome => _editorChrome;
    public Control RunBar => _runBar;

    /// <summary>File → Run world…: imports a world file (untrusted) and opens it in run mode.</summary>
    public async Task<bool> RunWorldFileAsync(string? path = null)
    {
        if (!await Document.ImportAsync(path))
            return false;
        RunMode.Enter();
        return true;
    }

    /// <summary>
    /// Startup with <c>--run</c>: opens the world it names and enters run mode, trusting it with
    /// <c>--trust</c> and locking with <c>--locked</c>. When the world can't be found, or its required
    /// folders aren't given, the editor starts instead.
    /// </summary>
    public async Task<bool> StartRunAsync(string target, bool trust, bool locked, bool fullScreen = false)
    {
        if (!await Document.StartRunAsync(target))
            return false;
        if (trust)
            _scripting.TrustWorld();
        RunMode.IsLocked = locked;
        RunMode.Enter();
        if (fullScreen)
            SetFullScreen(true);
        return true;
    }

    private readonly StackPanel _toasts;
    private readonly Border _band = new() { Height = 5, IsVisible = false };

    /// <summary>The band naming the world's cluster; null while there is none.</summary>
    public IBrush? Band => _band.IsVisible ? _band.Background : null;

    private void UpdateBand()
    {
        var brush = Document.NamedBy is { } named ? ControlViews.Brush(named.Color) ?? Brushes.Gray : null;
        _band.Background = brush;
        _band.IsVisible = brush is not null;
    }

    /// <summary>Messages currently shown as toasts in run mode.</summary>
    public IReadOnlyList<string> Toasts => [.. _toasts.Children.OfType<Border>().Select(b => (b.Child as TextBlock)?.Text ?? "")];

    /// <summary>
    /// A small message in the bottom-right corner that fades after a few seconds (Spec 3 §2). At most
    /// three show at once; all stay listed under ☰ → Messages.
    /// </summary>
    private void ShowToast(DiagnosticEntry entry) => ShowToast(entry.Message, Color.FromRgb(0x33, 0x33, 0x33), TimeSpan.FromSeconds(5));

    private void ShowToast(string text, Color background, TimeSpan shownFor)
    {
        var toast = new Border
        {
            Background = new SolidColorBrush(background),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, MaxWidth = 360, MaxLines = 6 },
            Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(600) }],
        };
        _toasts.Children.Add(toast);
        while (_toasts.Children.Count > 3)
            _toasts.Children.RemoveAt(0);
        Avalonia.Threading.DispatcherTimer.RunOnce(() => toast.Opacity = 0, shownFor);
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _toasts.Children.Remove(toast), shownFor + TimeSpan.FromSeconds(0.7));
    }

    private readonly SemaphoreSlim _asking = new(1, 1);

    /// <summary>Shows Windows notifications; tests replace it.</summary>
    public Action<PopupMessage> SystemNotify { get; set; }

    // Spec 17 §6: a message in the corner, and a Windows notification that also shows when minimized.
    private void ShowPopup(PopupMessage message)
    {
        var text = message.Title.Length == 0 ? message.Detail : message.Detail.Length == 0 ? message.Title : $"{message.Title}\n{message.Detail}";
        var critical = message.Severity == AlertSeverity.Critical;
        ShowToast(text, critical ? Color.FromRgb(0x8C, 0x00, 0x1A) : Color.FromRgb(0x33, 0x33, 0x33), TimeSpan.FromSeconds(critical ? 12 : 6));
        SystemNotify(message);
    }

    private async Task<string?> AskTextAsync(string title, string message, CancellationToken cancellationToken)
    {
        await _asking.WaitAsync(cancellationToken);
        try
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            return await Dialogs.PromptTextAsync(title.Length > 0 ? title : "ObjectWorld", message, "");
        }
        finally
        {
            _asking.Release();
        }
    }

    // A script's Confirm: one question at a time, with the window brought back to ask it.
    /// <summary>A script's <c>PickAsync</c>. A script that is stopped meanwhile takes the dialog with it.</summary>
    private async Task<string?> AskFileAsync(string name, Core.Mounts.IMountSource mount, CancellationToken cancellationToken)
    {
        await _asking.WaitAsync(cancellationToken);
        try
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            var dialog = new MountPickDialog(name, mount);
            using var stop = cancellationToken.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close(null)));
            return await dialog.ShowDialog<string?>(this);
        }
        finally
        {
            _asking.Release();
        }
    }

    private async Task<bool> AskAsync(string title, string message, CancellationToken cancellationToken)
    {
        await _asking.WaitAsync(cancellationToken);
        try
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            return await Dialogs.ConfirmAsync(title.Length > 0 ? title : "Confirm", message, "Yes");
        }
        finally
        {
            _asking.Release();
        }
    }

    private readonly LayoutTransformControl _canvasScale;
    private readonly ScrollViewer _canvasScroller;
    private Guid? _runSizedWorld;

    /// <summary>The desktop's current visual scale: 1 in the editor, from <c>runScale</c> in run mode.</summary>
    public double CanvasScale { get; private set; } = 1;

    private void ApplyShellMode()
    {
        var running = RunMode.IsRunning;
        foreach (var control in _editorChrome)
            control.IsVisible = !running;
        ApplyRunBar();
        if (!running)
            _toasts.Children.Clear();
        Frame.CanvasOnly = running;
        if (running)
            RestoreRunWindowSize();
        else
            RememberRunWindowSize();
        ApplyRunScale();
    }

    private readonly Panel _runBarDocked = new();
    private readonly Panel _runBarOverlay = new();

    /// <summary>The run bar's auto-hide in full screen run mode (Spec 8 §2).</summary>
    public RunBarAutoHide RunBarHiding { get; }

    /// <summary>True while the run bar floats over the desktop and hides itself.</summary>
    public bool RunBarAutoHides => RunBarHiding.Enabled;

    /// <summary>True while the run bar can be seen: in run mode, and not slid away in full screen.</summary>
    public bool RunBarShown => RunMode.IsRunning && RunBarHiding.IsShown;

    // A hidden bar slides above the top edge rather than collapsing, so it stays in the automation tree.
    private readonly TranslateTransform _runBarSlide = new();

    private void ApplyRunBar()
    {
        if (RunBarHiding is null)
            return; // during construction
        var running = RunMode.IsRunning;
        RunBarHiding.Enabled = running && IsFullScreen;
        var slot = RunBarHiding.Enabled ? _runBarOverlay : _runBarDocked;
        if (_runBar.Parent != slot)
        {
            (_runBar.Parent as Panel)?.Children.Remove(_runBar);
            slot.Children.Add(_runBar);
        }
        _runBar.IsVisible = running;
        var shown = RunBarHiding.IsShown;
        _runBarSlide.Y = shown ? 0 : -(_runBar.Bounds.Height > 0 ? _runBar.Bounds.Height : 28) - 2;
        _runBar.IsHitTestVisible = shown;
    }

    /// <summary>Scales and centers the desktop for run mode (Spec 3 §5); identity in the editor.</summary>
    /// <summary>Run mode's Reload: the world from its file, or the running app from its document.</summary>
    public async Task<bool> ReloadAsync()
    {
        if (RunMode.RestartTest())
            return true;
        if (_shell.EditingAppId is not { } app)
            return await Document.ReloadAsync();
        if (!await _shell.RequireMountsAsync(_shell.DocumentWorld, app) || _shell.EditingAppId != app)
            return false;
        _shell.RestartAppRun();
        return true;
    }

    /// <summary>The app editor's frame and breadcrumb.</summary>
    public AppEditorChrome AppEditor { get; }

    /// <summary>A stretching desktop fills the canvas; in the app editor, the app's window.</summary>
    private void ApplyViewport() => ViewHost.Viewport = RunMode?.IsRunning != true && _shell.AppWindowSize is { } size
        ? new Size(size.Width, size.Height)
        : _canvasScroller.Viewport;

    private void ApplyRunScale()
    {
        if (_shell.World.IsClosed)
            return;
        var mode = RunMode?.IsRunning == true && !ViewHost.Stretches
            ? _shell.World.GetSnapshot(_shell.World.RootId).GetProperty(PropertyKeys.RunScale).AsString().ToLowerInvariant()
            : RunScales.None;
        var desktop = ViewHost.DesktopCanvas;
        var viewport = _canvasScroller.Bounds.Size;
        CanvasScale = RunScaling.Scale(mode, desktop.Width, desktop.Height, viewport.Width, viewport.Height);
        _canvasScale.LayoutTransform = CanvasScale == 1 ? null : new ScaleTransform(CanvasScale, CanvasScale);
        var running = RunMode?.IsRunning == true;
        _canvasScale.HorizontalAlignment = running && mode != RunScales.FillWidth ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _canvasScale.VerticalAlignment = running && mode != RunScales.FillWidth ? VerticalAlignment.Center : VerticalAlignment.Top;
        _canvasScroller.HorizontalScrollBarVisibility = running && mode is RunScales.Fit or RunScales.FillWidth ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        _canvasScroller.VerticalScrollBarVisibility = running && mode == RunScales.Fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    /// <summary>Run mode reopens a world at the window size, and in or out of full screen, as it last had there.</summary>
    private void RestoreRunWindowSize()
    {
        _runSizedWorld = Document.CurrentId;
        if (_runSizedWorld is not { } id || Panes.RunWindowSize(id) is not { } size)
            return;
        if (!size.FullScreen)
            SetFullScreen(false);
        if (WindowState == WindowState.Normal)
            (Width, Height) = (size.Width, size.Height);
        if (size.FullScreen)
            SetFullScreen(true);
    }

    /// <summary>Leaving run mode: remembers its size and full screen state, then returns to the editor's full screen state.</summary>
    private void RememberRunWindowSize()
    {
        if (_runSizedWorld is { } id)
        {
            var normal = _beforeFullScreen is { } before && IsFullScreen
                ? before.State == WindowState.Normal ? (before.Width, before.Height) : ((double, double)?)null
                : WindowState == WindowState.Normal ? (Width, Height) : null;
            if (normal is { } n)
                Panes.SaveRunWindowSize(id, n.Item1, n.Item2, IsFullScreen);
            else if (IsFullScreen || Panes.RunWindowSize(id) is not null)
            {
                var kept = Panes.RunWindowSize(id);
                Panes.SaveRunWindowSize(id, kept?.Width ?? Width, kept?.Height ?? Height, IsFullScreen);
            }
            if (RunMode?.IsRunning == false)
                SetFullScreen(Panes.Layout.FullScreen);
        }
        _runSizedWorld = null;
    }

    /// <summary>
    /// Run mode's thin bar: the world's title, its trust state with Trust, and the ☰ menu with Open…,
    /// Safe mode, Secrets…, Edit this world and Exit (Spec 3 §2). Open… and Edit this world are hidden
    /// when locked.
    /// </summary>
    private Button? _runMenuButton;

    /// <summary>Opens the run bar's ☰ menu (Alt in full screen run mode), showing the bar.</summary>
    public void OpenRunMenu()
    {
        RunBarHiding.SetMenuOpen(true);
        if (_runMenuButton is { Flyout: { } flyout } button)
            flyout.ShowAt(button);
    }

    private Control BuildRunBar()
    {
        var title = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var trustText = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) };
        ToolTip.SetTip(trustText, PermissionsWarning);
        var trust = new Button { Content = "Trust", Padding = new Thickness(8, 0), Height = 22, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(trust, PermissionsWarning);
        trust.Click += (_, _) => RunMode.Trust();

        var open = new MenuItem { Header = "Open…" };
        open.Click += async (_, _) => await ShowLibraryAsync();
        var safe = new MenuItem { Header = "Safe mode", ToggleType = MenuItemToggleType.CheckBox };
        safe.Click += (_, _) => _scripting.SafeMode = !_scripting.SafeMode;
        var secrets = new MenuItem { Header = "Secrets…" };
        secrets.Click += async (_, _) => await new SecretsWindow(new SecretsViewModel(_scripting.Secrets)).ShowDialog(this);
        var edit = new MenuItem { Header = "Edit this world", InputGesture = new KeyGesture(Key.F5) };
        edit.Click += (_, _) => RunMode.Exit();
        var messages = new MenuItem { Header = "Messages" };
        messages.SubmenuOpened += (_, _) => FillMessages();
        void FillMessages() => messages.ItemsSource = MessageItems();
        object[] MessageItems() => RunMode.Messages.Count == 0
            ? new object[] { new MenuItem { Header = "No messages", IsEnabled = false } }
            : RunMode.Messages.Reverse().Select(m => (object)new MenuItem { Header = $"{m.Timestamp.ToLocalTime():t}  {m.Message}" }).ToArray();
        FillMessages();
        var exit = new MenuItem { Header = "Exit" };
        exit.Click += (_, _) => Close();
        var fullScreen = new MenuItem { Header = "Full screen", ToggleType = MenuItemToggleType.CheckBox, InputGesture = new KeyGesture(Key.F11) };
        fullScreen.Click += (_, _) => ToggleFullScreen();
        var helpItem = new MenuItem { Header = "Help" };
        helpItem.Click += (_, _) => ShowHelpWindow();
        var reload = new Button { Content = "⟳", Padding = new Thickness(8, 0), Height = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) };
        ToolTip.SetTip(reload, "Reload: drop changes made while running and read the world again");
        Avalonia.Automation.AutomationProperties.SetName(reload, "Reload");
        reload.Click += async (_, _) => await ReloadAsync();
        var menuFlyout = new MenuFlyout { ItemsSource = new object[] { open, safe, secrets, messages, edit, fullScreen, helpItem, new Separator(), exit } };
        menuFlyout.Opened += (_, _) => RunBarHiding.SetMenuOpen(true);
        menuFlyout.Closed += (_, _) => RunBarHiding.SetMenuOpen(false);
        menuFlyout.Opening += (_, _) =>
        {
            FillMessages();
            safe.IsChecked = _scripting.SafeMode;
            fullScreen.IsChecked = IsFullScreen;
            open.IsVisible = edit.IsVisible = fullScreen.IsVisible = !RunMode.IsLocked;
        };
        var menuButton = new Button { Content = "☰", Padding = new Thickness(8, 0), Height = 22, VerticalAlignment = VerticalAlignment.Center, Flyout = menuFlyout };
        Avalonia.Automation.AutomationProperties.SetName(menuButton, "Menu");
        _runMenuButton = menuButton;

        var test = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 6, 0) };
        var errorsMenu = new MenuFlyout();
        errorsMenu.Opened += (_, _) => RunBarHiding.SetMenuOpen(true);
        errorsMenu.Closed += (_, _) => RunBarHiding.SetMenuOpen(false);
        errorsMenu.Opening += (_, _) => errorsMenu.ItemsSource = MessageItems();
        var errors = new Button { Padding = new Thickness(8, 0), Height = 22, VerticalAlignment = VerticalAlignment.Center, Flyout = errorsMenu };
        ToolTip.SetTip(errors, "Show the log of this test");

        void Sync()
        {
            title.Text = RunMode.Title;
            test.IsVisible = errors.IsVisible = RunMode.TestMounts is not null;
            if (RunMode.TestMounts is { } kind)
            {
                test.Text = $"Test mounts: {kind}";
                ToolTip.SetTip(test, $"{TestMounts.Describe(kind)} Nothing the world does now is saved.");
                errors.Content = RunMode.ScriptErrors == 1 ? "1 script error" : $"{RunMode.ScriptErrors} script errors";
                Avalonia.Automation.AutomationProperties.SetName(errors, $"{errors.Content}, show the log");
            }
            trustText.Text = RunMode.TrustText;
            trust.IsVisible = RunMode.CanTrust;
            trustText.Foreground = RunMode.TrustText == "Trusted" ? Brushes.Gray : new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C));
        }
        RunMode.PropertyChanged += (_, _) => Sync();
        Sync();
        return new Border
        {
            Height = 28,
            Padding = new Thickness(8, 0, 4, 0),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new DockPanel
            {
                Children = { WithDock(menuButton, Dock.Right), WithDock(reload, Dock.Right), WithDock(trust, Dock.Right), WithDock(trustText, Dock.Right), WithDock(errors, Dock.Right), WithDock(test, Dock.Right), title },
            },
        };
    }
    public HostToolsViewModel Tools { get; }
    public RibbonViewModel Ribbon { get; }
    public PaneLayoutViewModel Panes { get; }
    public ObjectMenu ObjectMenu { get; }

    public EditOperations Edits { get; }

    private IBrush? _plainCanvas;

    /// <summary>Faint dots every grid step while snapping is on; the plain desktop color otherwise.</summary>
    private void ShowGrid()
    {
        var canvas = ViewHost.DesktopCanvas;
        _plainCanvas ??= canvas.Background;
        if (!_shell.SnapToGrid)
        {
            canvas.Background = _plainCanvas;
            return;
        }
        var size = ShellViewModel.GridSize;
        var color = (_plainCanvas as ISolidColorBrush)?.Color ?? Color.FromRgb(0xE4, 0xE9, 0xEF);
        canvas.Background = new DrawingBrush
        {
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, size, size, RelativeUnit.Absolute),
            Drawing = new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing { Brush = new SolidColorBrush(color), Geometry = new RectangleGeometry(new Rect(0, 0, size, size)) },
                    new GeometryDrawing { Brush = new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xCC)), Geometry = new RectangleGeometry(new Rect(0, 0, 1, 1)) },
                },
            },
        };
    }
    public PaneFrame Frame { get; }

    /// <summary>Workspace and Diagnostics as tabs, with a collapse button; hidden until asked for.</summary>
    private Control BuildDeveloperPane()
    {
        var workspace = new TabItem { Header = TabHeader("Workspace"), Content = new WorkspaceView(_scripting) };
        var diagnostics = new TabItem
        {
            Header = TabHeader("Diagnostics"),
            Content = new DiagnosticsView(_shell) { FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 12 },
        };
        var sharedCode = new TabItem
        {
            Header = TabHeader("Shared code"),
            Content = new SharedCodeView(_shell.SharedCode, _scripting.Language, Dialogs),
        };
        var busTab = new TabItem { Header = TabHeader("Bus"), Content = new BusView(_scripting.BusPane, Dialogs) };
        var tabs = new TabControl { Items = { workspace, diagnostics, sharedCode, busTab }, Padding = new Thickness(8, 0, 8, 6) };
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs) // not a list inside a tab
                Panes.DeveloperTab = tabs.SelectedItem == diagnostics ? DeveloperTab.Diagnostics
                    : tabs.SelectedItem == sharedCode ? DeveloperTab.SharedCode
                    : tabs.SelectedItem == busTab ? DeveloperTab.Bus
                    : DeveloperTab.Workspace;
        };
        Panes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PaneLayoutViewModel.DeveloperTab))
                tabs.SelectedItem = Panes.DeveloperTab switch
                {
                    DeveloperTab.Diagnostics => diagnostics,
                    DeveloperTab.SharedCode => sharedCode,
                    DeveloperTab.Bus => busTab,
                    _ => workspace,
                };
        };
        _shell.SharedCode.ShowRequested += (_, _) => Panes.ShowDeveloper(DeveloperTab.SharedCode);
        var collapse = PaneFrame.CollapseButton("ChevronDown", "Hide developer tools (Ctrl+`)", Panes.ToggleDeveloper);
        collapse.Margin = new Thickness(0, 4, 6, 0);
        collapse.VerticalAlignment = VerticalAlignment.Top;
        collapse.HorizontalAlignment = HorizontalAlignment.Right;
        return new Grid { Children = { tabs, collapse } };
    }

    public const string PermissionsWarning =
        "Scripts run as C# with your full user permissions (files, network, processes). Only open and trust worlds you would run as a program.";

    /// <summary>"Saved", "Saving…" or "Not saved: …" in the status bar.</summary>
    private Control BuildSaveIndicator()
    {
        var text = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        ToolTip.SetTip(text, "Worlds save themselves a few seconds after each change. Ctrl+S saves right away.");
        void Sync()
        {
            text.Text = Document.SaveStatus;
            text.Foreground = Document.State == SaveState.Failed ? new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)) : Brushes.Gray;
        }
        Document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DocumentViewModel.SaveStatus) or nameof(DocumentViewModel.State))
                Sync();
        };
        Sync();
        return text;
    }

    /// <summary>"Trusted" or "Untrusted: behaviors off" in the status bar; the full warning is its tooltip.</summary>
    private Control BuildTrustIndicator()
    {
        var text = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        ToolTip.SetTip(text, PermissionsWarning);
        void Sync()
        {
            (text.Text, text.Foreground) = _scripting.SafeMode
                ? ("Safe mode: behaviors off", new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C)))
                : _scripting.IsTrusted ? ("Trusted", (IBrush)Brushes.Gray)
                : ("Untrusted: behaviors off", new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C)));
        }
        _scripting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ScriptingViewModel.IsTrusted) or nameof(ScriptingViewModel.SafeMode) or nameof(ScriptingViewModel.Session))
                Sync();
        };
        Sync();
        return text;
    }

    /// <summary>"⚠ 2" in the status bar while there are warnings or errors the user hasn't looked at.</summary>
    private Control BuildProblemsBadge()
    {
        var badge = new Button
        {
            Padding = new Thickness(6, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C)),
            IsVisible = false,
        };
        ToolTip.SetTip(badge, "New warnings or errors. Click to open Diagnostics.");
        badge.Click += (_, _) => Panes.ShowDeveloper(DeveloperTab.Diagnostics);
        Panes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(PaneLayoutViewModel.UnseenProblems))
                return;
            badge.Content = Icons.WithText("Warning", Panes.UnseenProblems.ToString(System.Globalization.CultureInfo.CurrentCulture), 14, 4);
            badge.IsVisible = Panes.UnseenProblems > 0;
        };
        return badge;
    }

    private sealed record Placement(WindowState State, double Width, double Height, PixelPoint Position);

    private Placement? _beforeFullScreen;

    /// <summary>True while the window fills its monitor with no title bar (Spec 8 §1).</summary>
    public bool IsFullScreen => WindowState == WindowState.FullScreen;

    /// <summary>Raised after full screen is entered or left.</summary>
    public event Action? FullScreenChanged;

    /// <summary>
    /// View → Full screen (F11): fills the monitor the window is on, or returns to the normal (same size
    /// and position) or maximized state the window had before. Never changes the shell mode, canvas mode
    /// or selection.
    /// </summary>
    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);

    /// <inheritdoc cref="ToggleFullScreen"/>
    public void SetFullScreen(bool fullScreen)
    {
        if (fullScreen == IsFullScreen)
            return;
        if (fullScreen)
        {
            var state = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            _beforeFullScreen = new Placement(state, Width, Height, Position);
            WindowState = WindowState.FullScreen;
        }
        else
        {
            var before = _beforeFullScreen ?? new Placement(WindowState.Normal, Width, Height, Position);
            _beforeFullScreen = null;
            WindowState = before.State;
            if (before.State == WindowState.Normal)
            {
                (Width, Height) = (before.Width, before.Height);
                Position = before.Position;
            }
        }
        if (RunMode?.IsRunning == false)
            Panes.SetEditorFullScreen(fullScreen);
        FullScreenChanged?.Invoke();
    }

    /// <summary>Puts the window where the user left it, if that is still on a screen.</summary>
    private void RestorePlacement()
    {
        var saved = Panes.Layout;
        if (saved.WindowWidth is { } width && saved.WindowHeight is { } height)
        {
            Width = Math.Max(640, width);
            Height = Math.Max(480, height);
        }
        if (saved.WindowX is { } x && saved.WindowY is { } y)
        {
            var point = new PixelPoint(x, y);
            if (Screens.All.Any(s => s.WorkingArea.Contains(point)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = point;
            }
        }
        if (saved.Maximized)
            WindowState = WindowState.Maximized;
        if (saved.FullScreen)
            SetFullScreen(true);
    }

    /// <summary>The Files pane (Spec 41 §8), on the files of the world shown: an app's own while the app is edited.</summary>
    public FilesViewModel FilesModel { get; }

    /// <summary>On this computer (Spec 42 §3): the user's own folders, which no world can see.</summary>
    public PersonalMountsViewModel PersonalMounts { get; }

    /// <summary>Mounts (Spec 42 §4): the folders the world, or the app being edited, asks for.</summary>
    public DeclaredMountsViewModel DeclaredMounts { get; }

    /// <summary>Folders beside the library that ObjectWorld keeps things in; they can't be mounted.</summary>
    public IReadOnlyList<string> OwnFolders { get; set; } = [];

    private Grid FilesTab()
    {
        var files = new FilesView(FilesModel, FileViews, Dialogs, _settings) { Mounted = PersonalMounts, Declared = DeclaredMounts };
        var mounts = PersonalMountsView.Section(DeclaredMounts);
        Grid.SetRow(mounts, 1);
        var computer = new Expander
        {
            Header = "On this computer", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            Content = new PersonalMountsView(PersonalMounts) { Height = 280 },
        };
        Grid.SetRow(computer, 2);
        return new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { files, mounts, computer } };
    }

    public Rendering.FileViewRegistry FileViews { get; }
    public FileWindows FileWindows { get; }

    /// <summary>Turns on Edit in another program (Spec 41 §8). Without it nothing here can start a program with a file.</summary>
    /// <param name="folder">Where the temporary copies go.</param>
    public ExternalEdits EnableExternalEdits(string folder, IProgramLauncher launcher)
    {
        var edits = new ExternalEdits(folder, launcher, Dialogs);
        var timer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) => await edits.PollAsync();
        edits.Changed += (_, _) => timer.IsEnabled = edits.Count > 0;
        Closed += (_, _) =>
        {
            timer.Stop();
            edits.Dispose();
        };
        FilesModel.IsImported = () => Document.CurrentId is not { } id || Document.Library.Find(id)?.Origin is not { } origin || !(origin == "created" || origin.StartsWith("sample:", StringComparison.Ordinal));
        return FilesModel.External = edits;
    }

    private readonly ExplorerMemory _filesMemory;
    private Guid _filesWorld;

    private static FilesHost FilesHostOf(ShellViewModel shell) =>
        new(shell.World, shell.Run, shell.History.BeginGroup, message => shell.ShowStatus(message, isError: true));

    private void SaveFilesView()
    {
        // An app being edited has no state of its own to keep this in.
        if (_filesWorld != default)
            _filesMemory.SaveFiles(_filesWorld, FilesModel.State);
    }

    /// <summary>The explorer, the tools and the files, plus a tab for each open extension panel.</summary>
    private Control BuildLeftDock(Control explorer, Control toolsPanel)
    {
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = TabHeader("Explorer"), Content = explorer });
        tabs.Items.Add(new TabItem { Header = TabHeader("Tools"), Content = toolsPanel });
        tabs.Items.Add(new TabItem { Header = TabHeader("Files"), Content = FilesTab() });
        // The Explorer | Tools switch is remembered (Spec 28 §2); extension panels' tabs don't change it.
        tabs.SelectedIndex = Panes.LeftTools ? 1 : 0;
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs && tabs.SelectedIndex is 0 or 1)
                Panes.SetLeftTools(tabs.SelectedIndex == 1);
        };
        Panes.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PaneLayoutViewModel.LeftTools) && tabs.SelectedIndex != (Panes.LeftTools ? 1 : 0))
                tabs.SelectedIndex = Panes.LeftTools ? 1 : 0;
        };
        var tabsByPanel = new Dictionary<OpenPanel, TabItem>();

        Tools.OpenPanels.CollectionChanged += (_, _) =>
        {
            foreach (var (open, tab) in tabsByPanel.Where(p => !Tools.OpenPanels.Contains(p.Key)).ToList())
            {
                tabs.Items.Remove(tab);
                tabsByPanel.Remove(open);
            }
            foreach (var open in Tools.OpenPanels.Where(p => !tabsByPanel.ContainsKey(p)))
            {
                var close = new Button { Content = "×", Padding = new Thickness(4, 0), Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
                ToolTip.SetTip(close, "Close panel");
                close.Click += (_, _) => Tools.Close(open.Panel.Id);
                var header = new StackPanel { Orientation = Orientation.Horizontal, Children = { TabHeader(open.Title), close } };
                if (open.Panel.Definition.Description is { } description)
                    ToolTip.SetTip(header, description);
                var tab = new TabItem { Header = header, Content = open.Content };
                open.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(OpenPanel.Content))
                        tab.Content = open.Content;
                };
                tabsByPanel[open] = tab;
                tabs.Items.Add(tab);
            }
        };
        Tools.ActivateRequested += (_, open) =>
        {
            if (tabsByPanel.TryGetValue(open, out var tab))
                tabs.SelectedItem = tab;
        };
        return tabs;
    }

    private static TextBlock TabHeader(string text) => new() { Text = text, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };

    // The Tools panel needs the ribbon's commands, which are made after the dock is built.
    private readonly ContentControl _toolsHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    public IDialogService Dialogs { get; }

    /// <summary>Open world… : the library dialog.</summary>
    public Task ShowLibraryAsync() => new LibraryWindow(new LibraryViewModel(Document, Dialogs)).ShowDialog(this);

    /// <summary>World → App library…: insert apps saved on this machine, import and export app files (Spec 16).</summary>
    public Task ShowAppLibraryAsync() => new AppLibraryWindow(Apps).ShowDialog(this);

    /// <summary>Lists earlier versions of the open world and restores the chosen one.</summary>
    private async Task ShowVersionsAsync()
    {
        var versions = Document.Versions;
        if (versions.Count == 0)
        {
            _shell.ShowStatus("This world has no earlier versions yet. One is kept at most every 5 minutes while you work.");
            return;
        }
        var list = new ListBox
        {
            ItemsSource = versions.Select(DocumentViewModel.Describe).ToList(),
            SelectedIndex = 0,
            Height = 260,
        };
        var restore = new Button { Content = "Restore", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var dialog = new Window
        {
            Title = "Restore an earlier version",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "The current version is kept in the history too, so you can come back to it.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray },
                    list,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { restore, cancel } },
                },
            },
        };
        restore.Click += (_, _) => dialog.Close(list.SelectedIndex);
        cancel.Click += (_, _) => dialog.Close(-1);
        if (await dialog.ShowDialog<int>(this) is var index and >= 0 && index < versions.Count)
            await Document.RestoreVersionAsync(versions[index]);
    }

    /// <summary>File → Recent worlds: the last 10 opened, rebuilt each time it opens.</summary>
    private MenuItem RecentMenu()
    {
        var recent = new MenuItem { Header = "_Recent worlds" };
        void Fill()
        {
            var worlds = Document.RecentWorlds(10);
            recent.ItemsSource = worlds.Count == 0
                ? new object[] { new MenuItem { Header = "No other worlds yet", IsEnabled = false } }
                : worlds.Select(w =>
                {
                    var item = new MenuItem { Header = w.Title };
                    item.Click += async (_, _) => await Document.OpenAsync(w.Id);
                    return (object)item;
                }).ToArray();
        }
        recent.SubmenuOpened += (_, _) => Fill();
        Fill();
        return recent;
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
            ItemsSource = (object[])
            [
                Item("_New world", () => { Document.New(); return Task.CompletedTask; }, "Ctrl+N"),
                Item("_Open world…", ShowLibraryAsync, "Ctrl+O"),
                RecentMenu(),
                new Separator(),
                Item("_Duplicate world", () => Document.DuplicateAsync()),
                Item("_Rename world…", Document.RenameAsync),
                Item("Restore an _earlier version…", ShowVersionsAsync),
                new Separator(),
                .. Tools.Commands.Where(c => c.Definition.IsWorldCommand).Select(c => Item(c.Definition.Label, () => Tools.RunAsync(c))),
                Item("_App library…", ShowAppLibraryAsync),
                Item("_Import world…", () => Document.ImportAsync()),
                Item("_Run world…", () => RunWorldFileAsync()),
                Item("E_xport world…", Document.ExportAsync),
                Item("World _state…", Document.ShowStateAsync),
                Item("Export state…", () => Document.ExportStateAsync()),
                Item("Import state…", () => Document.ImportStateAsync()),
                new MenuItem
                {
                    Header = "Open sa_mple world",
                    ItemsSource = Document.AvailableSamples.Select(s => Item(s.Title, () => Document.OpenSampleAsync(s.Key))).ToList(),
                },
                new Separator(),
                Item("_Save now", () => { Document.SaveNow(); return Task.CompletedTask; }, "Ctrl+S"),
                new Separator(),
                Item("E_xit", () => { Close(); return Task.CompletedTask; }),
            ],
        };
        var toolItems = new List<object>
        {
            new MenuItem { Header = "Sett_ings", ItemsSource = new object[] { Item("World _files…", ShowWorldFilesSettingsAsync) } },
            Item("_Secrets…", async () =>
            {
                await new SecretsWindow(new SecretsViewModel(_scripting.Secrets)).ShowDialog(this);
                _shell.Inspector.RefreshSecretNames();
            }),
        };
        if (Tools.Commands.Any(c => !c.Definition.IsWorldCommand))
            toolItems.Add(new Separator());
        foreach (var command in Tools.Commands.Where(c => !c.Definition.IsWorldCommand))
        {
            var item = Item(command.Definition.Label, () => Tools.RunAsync(command));
            ToolTip.SetTip(item, command.Definition.Description ?? $"From {command.ExtensionId}");
            toolItems.Add(item);
        }
        // Arrange commands (they were in the ribbon's Arrange group; Spec 28 §4).
        MenuItem Command(string id, string header, string? gesture = null)
        {
            var command = Ribbon.Find(id)!;
            var item = Item(header, () => Ribbon.ExecuteAsync(command), gesture);
            if (command.IsToggle)
                item.ToggleType = MenuItemToggleType.CheckBox;
            if (command.Description is { } description)
                ToolTip.SetTip(item, description);
            void Sync()
            {
                item.IsEnabled = command.IsEnabled;
                if (command.IsToggle)
                    item.IsChecked = command.IsChecked;
            }
            command.PropertyChanged += (_, _) => Sync();
            Sync();
            return item;
        }
        toolItems.InsertRange(0, [Command("arrange.front", "Bring to _front"), Command("arrange.back", "Send to _back"), Command("arrange.delete", "_Delete"), Command("arrange.snap", "S_nap to grid"), new Separator()]);
        var tools = new MenuItem { Header = "_Tools", ItemsSource = toolItems };
        var modeMenu = new MenuItem
        {
            Header = "_Mode",
            ItemsSource = new object[] { Command("mode.interact", "_Interact mode"), Command("mode.safe", "_Safe mode"), Command("mode.trust", "_Trust this world") },
        };

        MenuItem PaneToggle(string header, string gesture, Func<bool> isOpen, Action toggle)
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, InputGesture = KeyGesture.Parse(gesture), IsChecked = isOpen() };
            item.Click += (_, _) => toggle();
            Panes.PropertyChanged += (_, _) => item.IsChecked = isOpen();
            return item;
        }
        var runItem = new MenuItem { Header = "_Run mode", InputGesture = new KeyGesture(Key.F5) };
        ToolTip.SetTip(runItem, "Show only the world, in interact mode. Esc or F5 returns to the editor.");
        runItem.Click += (_, _) => RunMode.Enter();
        var testItem = new MenuItem
        {
            Header = "_Test mounts",
            ItemsSource = Enum.GetValues<TestMountKind>().Select(kind =>
            {
                var item = new MenuItem { Header = $"_{kind}" };
                ToolTip.SetTip(item, TestMounts.Describe(kind));
                item.Click += (_, _) => RunMode.Test(kind);
                return item;
            }).ToArray(),
        };
        ToolTip.SetTip(testItem, "Run a copy of the world, or the app being edited, with stand-ins instead of the folders it asks for. Nothing it does is saved.");
        var fullScreenItem = new MenuItem { Header = "_Full screen", ToggleType = MenuItemToggleType.CheckBox, InputGesture = new KeyGesture(Key.F11) };
        ToolTip.SetTip(fullScreenItem, "Give the whole screen to ObjectWorld. F11 again returns.");
        fullScreenItem.Click += (_, _) => ToggleFullScreen();
        FullScreenChanged += () => fullScreenItem.IsChecked = IsFullScreen;
        var panelItems = new List<object>
        {
            runItem,
            testItem,
            fullScreenItem,
            new Separator(),
            PaneToggle("_Explorer", "Ctrl+D1", () => !Panes.LeftCollapsed && !Panes.LeftTools, () => Panes.ToggleLeftTab(false)),
            PaneToggle("_Tools panel", "Ctrl+D2", () => !Panes.LeftCollapsed && Panes.LeftTools, () => Panes.ToggleLeftTab(true)),
            PaneToggle("_Inspector", "Ctrl+D3", () => !Panes.InspectorCollapsed, Panes.ToggleInspector),
            PaneToggle("_Developer tools", "Ctrl+OemTilde", () => !Panes.DeveloperCollapsed, Panes.ToggleDeveloper),
            new Separator(),
        };
        foreach (var panel in Tools.Panels)
        {
            var item = new MenuItem { Header = panel.Definition.Title, ToggleType = MenuItemToggleType.CheckBox };
            ToolTip.SetTip(item, panel.Definition.Description ?? $"From {panel.ExtensionId}");
            item.Click += (_, _) => Tools.Toggle(panel.Id);
            Tools.OpenPanels.CollectionChanged += (_, _) => item.IsChecked = Tools.IsOpen(panel.Id);
            panelItems.Add(item);
        }
        if (Tools.Panels.Count == 0)
            panelItems.Add(new MenuItem { Header = "No extension panels installed", IsEnabled = false });
        var comfortable = new MenuItem { Header = "Comfortable explorer rows", ToggleType = MenuItemToggleType.CheckBox, IsChecked = Panes.ExplorerComfortable };
        ToolTip.SetTip(comfortable, "Taller explorer rows with the type on the right. Off is the compact default.");
        comfortable.Click += (_, _) => Panes.SetExplorerComfortable(!Panes.ExplorerComfortable);
        Panes.PropertyChanged += (_, _) => comfortable.IsChecked = Panes.ExplorerComfortable;
        panelItems.Add(new Separator());
        panelItems.Add(comfortable);
        var view = new MenuItem { Header = "_View", ItemsSource = panelItems };
        var help = new MenuItem
        {
            Header = "_Help",
            ItemsSource = new object[]
            {
                Item("_Help topics", () => { ShowHelp(); return Task.CompletedTask; }, "F1"),
                Item("E_xport help…", () => ExportHelpAsync()),
                new Separator(),
                Item("_Extensions…", () => new ExtensionsWindow(_extensions).ShowDialog(this)),
                Item("_About ObjectWorld", () => AboutWindow().ShowDialog(this)),
            },
        };
        var undo = Item("_Undo", () => { _shell.History.Undo(); return Task.CompletedTask; }, "Ctrl+Z");
        var redo = Item("_Redo", () => { _shell.History.Redo(); return Task.CompletedTask; }, "Ctrl+Y");
        void SyncEdit()
        {
            undo.Header = _shell.History.UndoDescription is { } u ? $"_Undo {u}" : "_Undo";
            redo.Header = _shell.History.RedoDescription is { } r ? $"_Redo {r}" : "_Redo";
            undo.IsEnabled = _shell.History.CanUndo;
            redo.IsEnabled = _shell.History.CanRedo;
        }
        _shell.History.PropertyChanged += (_, _) => SyncEdit();
        SyncEdit();
        var edit = new MenuItem
        {
            Header = "_Edit",
            ItemsSource = new object[]
            {
                undo, redo, new Separator(),
                Item("Cu_t", () => Edits.CutAsync(), "Ctrl+X"),
                Item("_Copy", () => Edits.CopyAsync(), "Ctrl+C"),
                Item("_Paste", () => Edits.PasteAsync(), "Ctrl+V"),
                Item("_Duplicate", () => { Edits.Duplicate(); return Task.CompletedTask; }, "Ctrl+D"),
            },
        };
        return new Menu { ItemsSource = new[] { file, edit, modeMenu, view, tools, help } };
    }

    private static Window AboutWindow()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        var window = new Window
        {
            Title = "About ObjectWorld",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "ObjectWorld", FontSize = 18, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = $"Version {version} · extension SDK {Extensibility.ExtensionSdk.Version}", Foreground = Brushes.Gray },
                    new TextBlock { Text = PermissionsWarning, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = "Worlds opened from a file stay untrusted until you trust them, and safe mode turns all behaviors off.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray },
                    close,
                },
            },
        };
        close.Click += (_, _) => window.Close();
        return window;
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

    /// <summary>The host's own ribbon commands; types, panels and extension commands are added by the ribbon.</summary>
    private IReadOnlyList<ShellCommand> BuildHostCommands()
    {
        bool HasSelection() => _shell.SelectedSnapshot is { } s && s.TypeKey is not (Core.Schema.TypeKeys.Desktop or Core.Schema.TypeKeys.World);
        bool CanArrange() => HasSelection() && _shell.SelectedSnapshot!.ParentId is not null && _shell.World.Types.Get(_shell.SelectedSnapshot.TypeKey).IsVisual;
        const string world = RibbonGroups.World, mode = RibbonGroups.Mode, arrange = RibbonGroups.Arrange;
        return
        [
            new("world.new", "New", world, () => { Document.New(); }, description: "Create a new world in your library (Ctrl+N)") { Icon = "DocumentAdd" },
            new("world.open", "Open…", world, ShowLibraryAsync, description: "Open a world from your library (Ctrl+O)") { Icon = "FolderOpen" },
            new("world.save", "Save now", world, () => { Document.SaveNow(); }, description: "Worlds save themselves a few seconds after each change; this saves right away (Ctrl+S)") { Icon = "Save" },
            new("world.duplicate", "Duplicate world", world, () => { _ = Document.DuplicateAsync(); }) { Icon = "CopyAdd" },
            new("world.rename", "Rename world…", world, Document.RenameAsync) { Icon = "TextT" },
            new("world.import", "Import world…", world, () => Document.ImportAsync(), description: "Bring a world file into your library; it starts untrusted") { Icon = "ArrowDown" },
            new("world.state", "World state…", world, Document.ShowStateAsync, description: "See the size of this world's state and clear it") { Icon = "Database" },
            new("world.exportState", "Export state…", world, () => Document.ExportStateAsync(), description: "Save this world's state to a file") { Icon = "Send" },
            new("world.importState", "Import state…", world, () => Document.ImportStateAsync(), description: "Replace this world's state with a state file") { Icon = "ArrowDown" },
            new("world.export", "Export world…", world, Document.ExportAsync, description: "Save a copy of this world to a file") { Icon = "Send" },
            new("world.sample", "Open sample world", world, () => Document.OpenSampleAsync()) { Icon = "Document" },
            new("apps.library", "App library…", world, ShowAppLibraryAsync, description: "Insert an app saved on this machine into the world, or import and export app files") { Icon = "Apps" },

            new("mode.interact", "Interact mode", mode,
                () => _shell.Mode = _shell.Mode == CanvasMode.Interact ? CanvasMode.Design : CanvasMode.Interact,
                isChecked: () => _shell.Mode == CanvasMode.Interact,
                description: "Off: design mode (select, drag, resize). On: interact mode (buttons click, text boxes edit).") { Icon = "CursorClick" },
            new("mode.safe", "Safe mode", mode, () => _scripting.SafeMode = !_scripting.SafeMode, isChecked: () => _scripting.SafeMode,
                description: "Disable all authored behaviors and pause clocks. Workspace scripts still run when you press Run.") { Icon = "Shield" },
            new("mode.trust", "Trust this world", mode, () => _scripting.TrustWorld(), canExecute: () => !_scripting.IsTrusted,
                description: "Let this world's behaviors run for this session. Only trust worlds from sources you trust.") { Icon = "ShieldCheckmark" },

            new("edit.undo", "Undo", RibbonGroups.Edit, () => { _shell.History.Undo(); }, canExecute: () => _shell.History.CanUndo,
                description: "Undo your last edit (Ctrl+Z). Changes made by scripts, clocks and queries are not undone.") { Icon = "ArrowUndo" },
            new("edit.redo", "Redo", RibbonGroups.Edit, () => { _shell.History.Redo(); }, canExecute: () => _shell.History.CanRedo,
                description: "Redo the edit you last undid (Ctrl+Y)") { Icon = "ArrowRedo" },

            new("edit.cut", "Cut", RibbonGroups.Edit, () => Edits.CutAsync(), canExecute: () => Edits.CanCopy,
                description: "Copy the selected object and remove it (Ctrl+X)") { Icon = "Cut" },
            new("edit.copy", "Copy", RibbonGroups.Edit, () => Edits.CopyAsync(), canExecute: () => Edits.CanCopy,
                description: "Copy the selected object with its children, behaviors and references (Ctrl+C)") { Icon = "Copy" },
            new("edit.paste", "Paste", RibbonGroups.Edit, () => Edits.PasteAsync(),
                description: "Paste copied objects into the selected panel or onto the desktop (Ctrl+V)") { Icon = "ClipboardPaste" },
            new("edit.duplicate", "Duplicate", RibbonGroups.Edit, () => { Edits.Duplicate(); }, canExecute: () => Edits.CanCopy,
                description: "Make a copy of the selected object next to it (Ctrl+D)") { Icon = "CopyAdd" },

            new("arrange.front", "Bring to front", arrange, () => { _shell.BringToFront(); }, canExecute: CanArrange) { Icon = "ArrowUp" },
            new("arrange.back", "Send to back", arrange, () => { _shell.SendToBack(); }, canExecute: CanArrange) { Icon = "ArrowDown" },
            new("arrange.delete", "Delete", arrange, () => { _shell.DeleteSelected(); }, canExecute: HasSelection, description: "Delete the selected object and its children (Delete)") { Icon = "Delete" },
            new("arrange.snap", "Snap to grid", arrange, () => _shell.SnapToGrid = !_shell.SnapToGrid, isChecked: () => _shell.SnapToGrid,
                description: "Moves and resizes on the canvas land on an 8px grid. Arrow keys nudge the selection 1px (10px with Shift).") { Icon = "GridDots" },

            new("tools.secrets", "Secrets…", RibbonGroups.Tools, async () =>
            {
                await new SecretsWindow(new SecretsViewModel(_scripting.Secrets)).ShowDialog(this);
                _shell.Inspector.RefreshSecretNames();
            }, description: "Connection strings and API keys, stored encrypted for your user") { Icon = "Key" },
        ];
    }

    private void UpdateStatus()
    {
        _status.Text = _shell.StatusMessage ?? "Ready";
        _status.Foreground = _shell.StatusIsError ? new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)) : Brushes.Gray;
    }

    /// <summary>
    /// Arrow keys nudge the selection in design mode, unless a list, text box or other control has focus.
    /// Handled on the way down (tunnel), before keyboard navigation claims the arrows.
    /// </summary>
    private void OnArrowKey(object? sender, KeyEventArgs e)
    {
        if (RunMode.IsRunning)
            return; // arrow keys belong to the controls
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) || _shell.Mode != CanvasMode.Design || !OnCanvasOrWindow(e.Source)
            || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        var (dx, dy) = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), _ => (0, step) };
        e.Handled = Edits.Nudge(dx, dy);
    }

    private bool OnCanvasOrWindow(object? source) =>
        source == this || (source is Visual visual &&
            (visual == ViewHost.DesktopCanvas || Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(visual).Contains(ViewHost.DesktopCanvas)));

    private static Func<Task<bool>> Toggle(Action toggle) => () =>
    {
        toggle();
        return Task.FromResult(true);
    };

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Run mode (Spec 3 §1): F5 toggles it, Esc leaves it (neither when locked); no editor shortcuts.
        if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None)
        {
            RunMode.Toggle();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None)
        {
            if (RunMode.IsRunning)
                ShowHelpWindow();
            else
                ShowHelp(e.Source);
            e.Handled = true;
            return;
        }
        // Full screen (Spec 8 §2): F11 toggles it; in run mode Esc leaves full screen first, then run
        // mode. Locked run mode ignores both, so a kiosk screen stays full screen.
        if (e.Key == Key.F11 && e.KeyModifiers == KeyModifiers.None)
        {
            if (!(RunMode.IsRunning && RunMode.IsLocked))
                ToggleFullScreen();
            e.Handled = true;
            return;
        }
        // Window objects (Spec 10 §5): Ctrl+F4, Alt+Space and Ctrl+Tab act on the interactive canvas.
        if (e.Key is Key.F4 or Key.Space or Key.Tab && Rendering.WindowKeys.Handle(this, e.Key, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        if (RunMode.IsRunning)
        {
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                if (RunMode.IsLocked)
                    e.Handled = true;
                else if (IsFullScreen)
                {
                    SetFullScreen(false);
                    e.Handled = true;
                }
                else
                    e.Handled = RunMode.Exit();
            }
            else if (e.Key is Key.LeftAlt or Key.RightAlt && RunBarHiding.Enabled)
            {
                OpenRunMenu();
                e.Handled = true;
            }
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Func<Task<bool>>? command = e.Key switch
            {
                Key.S => Toggle(() => Document.SaveNow()),
                Key.O => async () => { await ShowLibraryAsync(); return true; },
                Key.N => Toggle(() => Document.New()),
                Key.D1 => Toggle(() => Panes.ToggleLeftTab(false)),
                Key.D2 => Toggle(() => Panes.ToggleLeftTab(true)),
                Key.D3 => Toggle(Panes.ToggleInspector),
                Key.OemTilde => Toggle(Panes.ToggleDeveloper),
                // Text boxes keep their own undo; elsewhere these undo world edits.
                Key.Z when !Code.CodeEditor.IsTextInput(e.Source) && e.KeyModifiers.HasFlag(KeyModifiers.Shift) => Toggle(() => _shell.History.Redo()),
                Key.Z when !Code.CodeEditor.IsTextInput(e.Source) => Toggle(() => _shell.History.Undo()),
                Key.Y when !Code.CodeEditor.IsTextInput(e.Source) => Toggle(() => _shell.History.Redo()),
                Key.C when !Code.CodeEditor.IsTextInput(e.Source) => Edits.CopyAsync,
                Key.X when !Code.CodeEditor.IsTextInput(e.Source) => Edits.CutAsync,
                Key.V when !Code.CodeEditor.IsTextInput(e.Source) => Edits.PasteAsync,
                Key.D when !Code.CodeEditor.IsTextInput(e.Source) => Toggle(() => Edits.Duplicate()),
                _ => null,
            };
            if (command is not null)
            {
                e.Handled = true;
                await command();
                return;
            }
        }

        // The Menu key and Shift+F10 open the menu of the selected object (Spec 33 §1); text boxes keep their own.
        if ((e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift)) && !Code.CodeEditor.IsTextInput(e.Source) && ViewHost.OpenMenuForSelection())
        {
            e.Handled = true;
            return;
        }

        // Leave Delete alone while the user is editing text.
        if (e.Key == Key.Delete && !Code.CodeEditor.IsTextInput(e.Source) && _shell.Mode == CanvasMode.Design)
        {
            _shell.DeleteSelected();
            e.Handled = true;
        }
    }
}
