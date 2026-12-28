using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>The editor, or run mode: only the canvas, in interact mode, with a thin bar (Spec 3).</summary>
public enum ShellMode
{
    Edit,
    Run,
}

/// <summary>
/// Switches the main window between the editor and run mode. Run mode is a view change: the same
/// world, views, undo history and trust. It forces interact mode, hides the selection (restored on
/// return) and suspends saving, so the world file is never written while running. Started from the
/// app editor it runs the app instead, and returning discards what the run changed.
/// </summary>
public sealed class RunModeViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly DocumentViewModel _document;
    private readonly ScriptingViewModel _scripting;
    private CanvasMode _editorCanvasMode;
    private ObjectId? _editorSelection;

    public RunModeViewModel(ShellViewModel shell, DocumentViewModel document, ScriptingViewModel scripting)
    {
        _shell = shell;
        _document = document;
        _scripting = scripting;
        shell.PropertyChanged += (_, e) =>
        {
            // Nothing switches a running world back to design mode or selects in it.
            if (Mode != ShellMode.Run)
                return;
            if (e.PropertyName == nameof(ShellViewModel.Mode) && shell.Mode != CanvasMode.Interact)
                shell.Mode = CanvasMode.Interact;
            else if (e.PropertyName == nameof(ShellViewModel.SelectedId) && shell.SelectedId is not null)
                shell.SelectedId = null;
        };
        scripting.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ScriptingViewModel.IsTrusted) or nameof(ScriptingViewModel.SafeMode) or nameof(ScriptingViewModel.Session))
                OnPropertyChanged(nameof(TrustText));
        };
        document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DocumentViewModel.Title))
                OnPropertyChanged(nameof(Title));
        };
        shell.WorldReplaced += (_, _) => AttachLog();
        scripting.AppLaunched += AttachInstance;
        AttachLog();
    }

    /// <summary>Most messages kept for ☰ → Messages.</summary>
    public const int MaxMessages = 100;

    private int _scriptErrors;
    private readonly List<DiagnosticsLog> _instanceLogs = [];

    /// <summary>Which stand-ins the mounts have now (Run → Test mounts); null when the world just runs.</summary>
    public TestMountKind? TestMounts => IsRunning ? _shell.TestMounts : null;

    /// <summary>Errors of scripts and bindings since the test began, in the world and in its running apps.</summary>
    public int ScriptErrors => _scriptErrors;

    private readonly List<DiagnosticEntry> _messages = [];
    private DiagnosticsLog? _log;

    /// <summary>Warnings and errors since run mode started, newest last (☰ → Messages).</summary>
    public IReadOnlyList<DiagnosticEntry> Messages => _messages;

    /// <summary>Raised on the UI thread for each warning or error while running, to show as a toast.</summary>
    public event Action<DiagnosticEntry>? MessageArrived;

    private void AttachLog()
    {
        if (_log is not null)
            _log.EntryAdded -= OnEntryAdded;
        _log = _shell.World.Diagnostics;
        _log.EntryAdded += OnEntryAdded;
        if (_shell.TestMounts is not null)
            foreach (var entry in _log.Entries)
                OnEntryAdded(entry); // the copy's scripts have started by now
        foreach (var log in _instanceLogs)
            log.EntryAdded -= OnInstanceEntryAdded;
        _instanceLogs.Clear();
        OnPropertyChanged(nameof(TestMounts)); // another world ends a test
    }

    // Only for a test: an app's messages otherwise stay in its own log.
    private void AttachInstance(Hosting.AppInstance instance)
    {
        if (_shell.TestMounts is null)
            return;
        var log = instance.World.Diagnostics;
        log.EntryAdded += OnInstanceEntryAdded;
        foreach (var entry in log.Entries)
            OnInstanceEntryAdded(entry);
        _instanceLogs.Add(log);
    }

    private void OnInstanceEntryAdded(DiagnosticEntry entry)
    {
        if (_shell.TestMounts is not null)
            OnEntryAdded(entry);
    }

    // Entries may be logged from background threads (a failing query, a behavior).
    private void OnEntryAdded(DiagnosticEntry entry)
    {
        if (entry.Severity < DiagnosticSeverity.Warning)
            return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!IsRunning || _shell.TestMounts is not null && _messages.Exists(m => ReferenceEquals(m, entry)))
                return;
            _messages.Add(entry);
            if (_messages.Count > MaxMessages)
                _messages.RemoveAt(0);
            if (entry.Severity >= DiagnosticSeverity.Error || entry.Category == "binding")
            {
                _scriptErrors++;
                OnPropertyChanged(nameof(ScriptErrors));
            }
            MessageArrived?.Invoke(entry);
        });
    }

    public ShellMode Mode { get; private set; } = ShellMode.Edit;

    public bool IsRunning => Mode == ShellMode.Run;

    /// <summary>Locked run mode (<c>--locked</c>): no way back to the editor and no Open… (Spec 3 §4).</summary>
    public bool IsLocked { get; set; }

    public string Title => _document.Title;

    /// <summary>The thin bar's trust text; Trust is offered while it isn't "Trusted".</summary>
    public string TrustText => _scripting.SafeMode ? "Safe mode: behaviors are off"
        : _scripting.IsTrusted ? "Trusted"
        : "Untrusted: behaviors are off";

    public bool CanTrust => !_scripting.IsTrusted;

    public void Trust() => _scripting.TrustWorld();

    /// <summary>Enters run mode; does nothing when already running.</summary>
    public void Enter()
    {
        var entering = EnterAsync();
        if (entering.IsCompleted)
            entering.GetAwaiter().GetResult();
    }

    /// <summary>Enters run mode. An app that is being edited is asked its required folders first (Spec 42 §5); false when that was cancelled.</summary>
    public async Task<bool> EnterAsync()
    {
        if (Mode == ShellMode.Run)
            return true;
        if (_shell.EditingAppId is { } app)
        {
            if (!await _shell.RequireMountsAsync(_shell.DocumentWorld, app) || _shell.EditingAppId != app)
                return false;
            if (Mode == ShellMode.Run)
                return true;
        }
        EnterNow(null);
        return true;
    }

    /// <summary>
    /// Run → Test mounts (Spec 42 §6): runs a copy of the world, or the app being edited, with stand-ins instead of the real folders. No
    /// folder is asked for, and nothing it does is kept. False when that can't be done, which was said.
    /// </summary>
    public bool Test(TestMountKind kind) => !IsRunning && EnterNow(kind);

    /// <summary>Starts the test again from the world as it was; false when no test runs.</summary>
    public bool RestartTest()
    {
        if (TestMounts is null)
            return false;
        _messages.Clear();
        _scriptErrors = 0;
        _shell.RestartMountTest();
        Raise();
        return true;
    }

    private bool EnterNow(TestMountKind? test)
    {
        var (canvasMode, selection) = (_shell.Mode, _shell.SelectedId);
        if (test is { } kind)
        {
            if (!_document.BeginMountTest(kind))
                return false;
        }
        // In the app editor, what runs is the app, as one instance (Spec 12 §3).
        else if (_shell.IsEditingApp)
        {
            _shell.BeginAppRun();
            _document.SaveNow();
        }
        (_editorCanvasMode, _editorSelection) = (canvasMode, selection);
        _messages.Clear();
        _scriptErrors = 0;
        _document.SavingSuspended = true;
        Mode = ShellMode.Run;
        _shell.SelectedId = null;
        _shell.Mode = CanvasMode.Interact;
        Raise();
        return true;
    }

    /// <summary>Back to the editor (Esc, F5, Edit this world). Refused when locked.</summary>
    public bool Exit()
    {
        if (Mode == ShellMode.Edit)
            return true;
        if (IsLocked)
            return false;
        Mode = ShellMode.Edit;
        if (!_document.EndMountTest())
            _shell.EndAppRun();
        _shell.Mode = _editorCanvasMode;
        if (_editorSelection is { } selected && _shell.World.Contains(selected))
            _shell.SelectedId = selected;
        _document.SavingSuspended = false; // changes made while running are saved like any other
        Raise();
        return true;
    }

    /// <summary>F5: run mode on or off.</summary>
    public bool Toggle()
    {
        if (Mode == ShellMode.Edit)
        {
            Enter();
            return true;
        }
        return Exit();
    }

    private void Raise()
    {
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(TestMounts));
        OnPropertyChanged(nameof(ScriptErrors));
        OnPropertyChanged(nameof(TrustText));
    }
}

/// <summary>How run mode scales the desktop to the window (Spec 3 §5). Visual only: coordinates don't change.</summary>
public static class RunScaling
{
    public const double MaxFitScale = 2.0;

    /// <param name="runScale">The world's <c>runScale</c>: none, fit or fill-width.</param>
    /// <param name="desktop">The desktop's designed width and height.</param>
    /// <param name="viewport">The space the window gives it.</param>
    public static double Scale(string runScale, double desktopWidth, double desktopHeight, double viewportWidth, double viewportHeight)
    {
        if (!(desktopWidth > 0 && desktopHeight > 0 && viewportWidth > 0 && viewportHeight > 0))
            return 1;
        return runScale.ToLowerInvariant() switch
        {
            Core.Schema.RunScales.Fit => Math.Min(MaxFitScale, Math.Min(viewportWidth / desktopWidth, viewportHeight / desktopHeight)),
            Core.Schema.RunScales.FillWidth => viewportWidth / desktopWidth,
            _ => 1,
        };
    }
}
