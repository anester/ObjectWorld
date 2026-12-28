using Avalonia.Controls;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>What the window gives the canvases it shows, so an object can show files (Spec 41 §8).</summary>
/// <param name="Open">Opens a file in its own window and gives what closes it; the last argument allows no changes.</param>
public sealed record FileServices(FileTypeCatalog Types, FileViewRegistry Views, IDialogService Dialogs, Func<WorldRuntime, FileId, Func<WorldCommand, CommandResult>, string?, bool, Action?> Open, Action<string, byte[]>? ShowMounted = null, FileSets? Sets = null, Func<FileSetRequest, WorldRuntime, Action>? ShowTogether = null);

/// <summary>The File browser control (Spec 41 §8): the Files pane's view, held inside one folder.</summary>
public sealed class FileBrowserView : ObjectView
{
    private readonly Border _frame = new() { BorderBrush = Brushes.Silver, BorderThickness = new Avalonia.Thickness(1), Background = Brushes.White, ClipToBounds = true };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(8), Foreground = Brushes.Gray };
    private readonly FilesViewModel? _model;
    private readonly FilesView? _view;
    private readonly DeclaredMountsViewModel? _mounts;
    private readonly Grid? _content;
    private readonly WorldRuntime _files;
    private readonly WorldFileAccess _access;
    private readonly List<Action> _opened = [];
    private FileAccessLevel _level;
    private string _folder = "/";
    private bool _allowEdit;

    public FileBrowserView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _files = (context as ShellViewModel)?.FilesWorld ?? context.World;
        _access = context.World.WorldFiles;
        SetContent(_frame);
        if (context is not ShellViewModel { FileServices: { } services } shell)
        {
            _message.Text = "Files can't be shown here.";
            _frame.Child = _message;
            return;
        }
        _model = new FilesViewModel(new FilesHost(_files, Run, _files == context.World ? shell.History.BeginGroup : _ => null, message => context.ReportError(message, id)), services.Types, services.Dialogs);
        // Only what this world or app declared itself (Spec 42 §4); the user's own folders are never here.
        _mounts = new DeclaredMountsViewModel(shell, _model, services.Dialogs);
        _mounts.OpenRequested += (name, contents) => services.ShowMounted?.Invoke(name, contents);
        _model.Sets = _mounts.Sets = services.ShowTogether is null ? null : services.Sets;
        // It closes with this world or app, and an app reads the world's files through what it may do with them.
        _mounts.TogetherRequested += request => services.ShowTogether!(request, context.World);
        _view = new FilesView(_model, services.Views, services.Dialogs) { Declared = _mounts };
        var section = PersonalMountsView.Section(_mounts);
        Grid.SetRow(section, 1);
        _content = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { _view, section } };
        _model.SelectionChanged += (_, _) =>
        {
            if (Context.Mode != CanvasMode.Interact || IsDisposed)
                return;
            var file = _model.Selection is [var only] ? _model.Files.Find(only) : null;
            Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of(file is null ? "" : _model.Files.PathOf(file.Id))));
            Context.RaiseObjectEvent(Id, SlotNames.SelectionChanged, file is null ? WorldValue.Null : Describe(file));
        };
        _model.OpenRequested += (file, type) =>
        {
            if (Context.Mode != CanvasMode.Interact || IsDisposed || _model.Files.Find(file) is not { } entry)
                return;
            Context.RaiseObjectEvent(Id, SlotNames.FileOpened, Describe(entry));
            if (services.Open(_files, file, Run, type, !_model.AllowEdit) is { } close)
                _opened.Add(close);
        };
        _model.TogetherRequested += (view, files) =>
        {
            if (Context.Mode != CanvasMode.Interact || IsDisposed)
                return;
            var entries = files.Select(_model.Files.Find).OfType<FileEntry>().ToList();
            foreach (var entry in entries)
                Context.RaiseObjectEvent(Id, SlotNames.FileOpened, Describe(entry));
            _opened.Add(services.ShowTogether!(new FileSetRequest(view, [.. entries.Select(e => new WorldFileItem(_access, _model.Files.PathOf(e.Id)))]), context.World));
        };
        _access.Changed += OnFilesChanged;
    }

    /// <summary>In an app every change goes through what the app may do with the world's files, looked up at that moment.</summary>
    private CommandResult Run(WorldCommand command)
    {
        if (command is not FileCommand file || _files == Context.World)
            return Context.Run(command);
        try { return _access.Run(file); }
        catch (WorldFileException ex) { return CommandResult.Failure(ex.Message); }
    }

    public FilesViewModel? Model => _model;
    public string? Message => _frame.Child == _message ? _message.Text : null;

    protected override Control? InteractiveContent => _content;

    /// <summary>The folders this browser's world or app asks for.</summary>
    public DeclaredMountsViewModel? Mounts => _mounts;

    private WorldValue Describe(FileEntry file) => WorldValue.Map(new Dictionary<string, WorldValue>
    {
        ["id"] = WorldValue.Of(file.Id.Value.ToString()),
        ["path"] = WorldValue.Of(_model!.Files.PathOf(file.Id)),
        ["name"] = WorldValue.Of(file.Name),
        ["type"] = WorldValue.Of(file.TypeId ?? ""),
        ["size"] = WorldValue.Of(file.Size),
        ["isFolder"] = WorldValue.Of(file.IsFolder),
    });

    private void OnFilesChanged(System.Collections.Immutable.ImmutableArray<FileChange> changes, object? by)
    {
        if (IsDisposed)
            return;
        if (_access.Level < _level)
            CloseOpened(); // a window opened with more than is allowed now
        Limit(); // the folder may be there now, or gone
    }

    private void CloseOpened()
    {
        foreach (var close in _opened)
            close();
        _opened.Clear();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        if (_model is null)
            return;
        _folder = snapshot.GetProperty("folder").AsString().Trim();
        _allowEdit = snapshot.GetProperty("allowEdit").AsBool();
        var icons = snapshot.GetProperty("view").AsString() == "icons";
        if (_model.Icons != icons)
            _model.SetIcons(icons);
        Limit(snapshot.GetProperty("fileTypes").AsString());
        Avalonia.Automation.AutomationProperties.SetName(_view!, snapshot.Name ?? "File browser");
    }

    /// <summary>Holds the view inside the folder. A folder that isn't there shows nothing: never what is above it.</summary>
    private void Limit(string? extensions = null)
    {
        FileId? root = null;
        _level = _access.Level;
        _model!.AllowEdit = _allowEdit && _level == FileAccessLevel.Full;
        if (_level == FileAccessLevel.None)
        {
            _message.Text = "This app may not use the world's files.";
            _frame.Child = _message;
            return;
        }
        if (_folder is not ("" or "/"))
        {
            FileEntry? found = null;
            try { found = _files.Files.At(_folder.StartsWith('/') ? _folder : "/" + _folder); }
            catch (WorldFileException) { }
            if (found is not { IsFolder: true })
            {
                _message.Text = $"There is no folder '{_folder}'.";
                _frame.Child = _message;
                return;
            }
            root = found.Id;
        }
        _model.Limit(root, extensions?.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(e => e.TrimStart('*').TrimStart('.').ToLowerInvariant()).ToList() ?? _model.Extensions);
        _frame.Child = _content;
    }

    public override void Dispose()
    {
        _access.Changed -= OnFilesChanged;
        _mounts?.Dispose();
        _view?.Dispose();
        _model?.Dispose();
        base.Dispose();
    }
}
