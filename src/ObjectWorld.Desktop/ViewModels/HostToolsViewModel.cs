using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <param name="Id">Qualified with the extension: <c>{extensionId}/{panelId}</c>.</param>
public sealed record RegisteredPanel(string Id, string ExtensionId, PanelDefinition Definition);

/// <param name="Id">Qualified with the extension: <c>{extensionId}/{commandId}</c>.</param>
public sealed record RegisteredCommand(string Id, string ExtensionId, MenuCommandDefinition Definition);

/// <summary>An open extension panel and the control its factory made for the current world.</summary>
public sealed class OpenPanel(RegisteredPanel panel) : ObservableObject
{
    private Control _content = new TextBlock();

    public RegisteredPanel Panel { get; } = panel;
    public string Title => Panel.Definition.Title;

    public Control Content
    {
        get => _content;
        internal set => SetField(ref _content, value);
    }
}

/// <summary>
/// Extension panels and Tools-menu commands. Panels are created through one <see cref="IToolContext"/>
/// per world; when the shell opens another world, open panels are disposed and created again.
/// </summary>
public sealed class HostToolsViewModel : IDisposable
{
    private const string Category = "extension-ui";

    private readonly ShellViewModel _shell;
    private ToolContext _context;

    public HostToolsViewModel(ShellViewModel shell, IEnumerable<(string ExtensionId, HostUiRegistrations Registrations)> registrations)
    {
        _shell = shell;
        var list = registrations.ToList();
        Panels = [.. list.SelectMany(r => r.Registrations.Panels.Select(p => new RegisteredPanel($"{r.ExtensionId}/{p.Id}", r.ExtensionId, p)))];
        Commands = [.. list.SelectMany(r => r.Registrations.Commands.Select(c => new RegisteredCommand($"{r.ExtensionId}/{c.Id}", r.ExtensionId, c)))];
        _context = new ToolContext(shell);
        _shell.WorldReplaced += OnWorldReplaced;
    }

    public static HostToolsViewModel FromCatalog(ShellViewModel shell, ExtensionCatalog catalog) =>
        new(shell, catalog.GetFeaturesByExtension<HostUiRegistrations>());

    public IReadOnlyList<RegisteredPanel> Panels { get; }
    public IReadOnlyList<RegisteredCommand> Commands { get; }
    public ObservableCollection<OpenPanel> OpenPanels { get; } = [];

    /// <summary>The context panels and commands of the current world receive.</summary>
    public IToolContext Context => _context;

    /// <summary>Raised when a panel should be brought to the front, e.g. opened from the menu while already open.</summary>
    public event EventHandler<OpenPanel>? ActivateRequested;

    public bool IsOpen(string panelId) => OpenPanels.Any(p => p.Panel.Id == panelId);

    public OpenPanel Open(string panelId)
    {
        var existing = OpenPanels.FirstOrDefault(p => p.Panel.Id == panelId);
        if (existing is null)
        {
            var panel = Panels.FirstOrDefault(p => p.Id == panelId) ?? throw new ArgumentException($"No panel '{panelId}'.", nameof(panelId));
            existing = new OpenPanel(panel) { Content = CreateContent(panel) };
            OpenPanels.Add(existing);
        }
        ActivateRequested?.Invoke(this, existing);
        return existing;
    }

    public void Close(string panelId)
    {
        if (OpenPanels.FirstOrDefault(p => p.Panel.Id == panelId) is not { } open)
            return;
        OpenPanels.Remove(open);
        DisposeContent(open);
    }

    public void Toggle(string panelId)
    {
        if (IsOpen(panelId))
            Close(panelId);
        else
            Open(panelId);
    }

    /// <summary>Runs a menu command. Failures are shown in the status bar, never thrown.</summary>
    public async Task RunAsync(RegisteredCommand command)
    {
        var context = _context;
        try
        {
            await command.Definition.Run(context, context.WorldClosing);
        }
        catch (OperationCanceledException) when (context.WorldClosing.IsCancellationRequested)
        {
            // The world closed while the command ran.
        }
        catch (Exception ex)
        {
            if (!context.IsDisposed)
                context.ShowStatus($"{command.Definition.Label} failed: {ex.Message}", isError: true);
        }
    }

    private Control CreateContent(RegisteredPanel panel)
    {
        try
        {
            return panel.Definition.Create(_context) ?? throw new InvalidOperationException("The panel factory returned null.");
        }
        catch (Exception ex)
        {
            var message = $"The panel '{panel.Definition.Title}' from {panel.ExtensionId} failed to open: {ex.Message}";
            _shell.ShowStatus(message, isError: true);
            return new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(8), Foreground = Brushes.IndianRed };
        }
    }

    private void DisposeContent(OpenPanel open)
    {
        if (open.Content is not IDisposable disposable)
            return;
        try
        {
            disposable.Dispose();
        }
        catch (Exception ex)
        {
            _shell.World.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, Category,
                $"Disposing the panel '{open.Title}' from {open.Panel.ExtensionId} threw: {ex.Message}", _shell.World.WorldId);
        }
    }

    private void OnWorldReplaced(object? sender, EventArgs e)
    {
        foreach (var open in OpenPanels)
            DisposeContent(open);
        _context.Dispose();
        _context = new ToolContext(_shell);
        foreach (var open in OpenPanels)
            open.Content = CreateContent(open.Panel);
    }

    public void Dispose()
    {
        _shell.WorldReplaced -= OnWorldReplaced;
        foreach (var open in OpenPanels)
            DisposeContent(open);
        OpenPanels.Clear();
        _context.Dispose();
    }

    /// <summary>The shell as seen by one world's panels: fixed world, live selection.</summary>
    private sealed class ToolContext : ObservableObject, IToolContext, IDisposable
    {
        private readonly ShellViewModel _shell;

        public ToolContext(ShellViewModel shell)
        {
            _shell = shell;
            World = shell.World;
            _shell.PropertyChanged += OnShellChanged;
        }

        public WorldRuntime World { get; }
        public bool IsDisposed { get; private set; }
        public CancellationToken WorldClosing => World.Closing;

        private bool IsCurrent => !IsDisposed && ReferenceEquals(_shell.World, World);

        public ObjectId? SelectedId
        {
            get => IsCurrent ? _shell.SelectedId : null;
            set
            {
                if (IsCurrent)
                    _shell.SelectedId = value;
            }
        }

        public CommandResult Run(WorldCommand command) =>
            IsCurrent ? _userEdits > 0 ? _shell.Run(command) : _shell.RunUnrecorded(command) : CommandResult.Failure("This panel's world has been closed.");

        private int _userEdits;

        public IDisposable BeginUserEdit(string description)
        {
            if (!IsCurrent)
                return new Scope(() => { });
            var group = _shell.History.BeginGroup(description);
            _userEdits++;
            return new Scope(() =>
            {
                _userEdits--;
                group.Dispose();
            });
        }

        private sealed class Scope(Action end) : IDisposable
        {
            private Action? _end = end;

            public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
        }

        public void ShowStatus(string message, bool isError = false)
        {
            if (IsCurrent)
                _shell.ShowStatus(message, isError, Category);
        }

        private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedId) && IsCurrent)
                OnPropertyChanged(nameof(SelectedId));
        }

        public void Dispose()
        {
            IsDisposed = true;
            _shell.PropertyChanged -= OnShellChanged;
        }
    }
}
