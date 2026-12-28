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
/// <param name="Open">Opens a file in its own window; the last argument allows no changes.</param>
public sealed record FileServices(FileTypeCatalog Types, FileViewRegistry Views, IDialogService Dialogs, Func<WorldRuntime, FileId, Func<WorldCommand, CommandResult>, string?, bool, bool> Open);

/// <summary>The File browser control (Spec 41 §8): the Files pane's view, held inside one folder.</summary>
public sealed class FileBrowserView : ObjectView
{
    private readonly Border _frame = new() { BorderBrush = Brushes.Silver, BorderThickness = new Avalonia.Thickness(1), Background = Brushes.White, ClipToBounds = true };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(8), Foreground = Brushes.Gray };
    private readonly FilesViewModel? _model;
    private readonly FilesView? _view;
    private string _folder = "/";
    private bool _allowEdit;

    public FileBrowserView(IRenderContext context, ObjectId id) : base(context, id)
    {
        SetContent(_frame);
        if (context is not ShellViewModel { FileServices: { } services } shell)
        {
            _message.Text = "Files can't be shown here.";
            _frame.Child = _message;
            return;
        }
        _model = new FilesViewModel(new FilesHost(context.World, context.Run, shell.History.BeginGroup, message => context.ReportError(message, id)), services.Types, services.Dialogs);
        _view = new FilesView(_model, services.Views, services.Dialogs);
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
            services.Open(Context.World, file, Context.Run, type, !_allowEdit);
        };
        context.World.Changed += OnWorldChanged;
    }

    public FilesViewModel? Model => _model;
    public string? Message => _frame.Child == _message ? _message.Text : null;

    protected override Control? InteractiveContent => _view;

    private WorldValue Describe(FileEntry file) => WorldValue.Map(new Dictionary<string, WorldValue>
    {
        ["id"] = WorldValue.Of(file.Id.Value.ToString()),
        ["path"] = WorldValue.Of(_model!.Files.PathOf(file.Id)),
        ["name"] = WorldValue.Of(file.Name),
        ["type"] = WorldValue.Of(file.TypeId ?? ""),
        ["size"] = WorldValue.Of(file.Size),
        ["isFolder"] = WorldValue.Of(file.IsFolder),
    });

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.FilesChanged && !IsDisposed)
            Limit(); // the folder may be there now, or gone
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        if (_model is null)
            return;
        _folder = snapshot.GetProperty("folder").AsString().Trim();
        _allowEdit = snapshot.GetProperty("allowEdit").AsBool();
        _model.AllowEdit = _allowEdit;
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
        if (_folder is not ("" or "/"))
        {
            FileEntry? found = null;
            try { found = Context.World.Files.At(_folder.StartsWith('/') ? _folder : "/" + _folder); }
            catch (WorldFileException) { }
            if (found is not { IsFolder: true })
            {
                _message.Text = $"There is no folder '{_folder}'.";
                _frame.Child = _message;
                return;
            }
            root = found.Id;
        }
        _model!.Limit(root, extensions?.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(e => e.TrimStart('*').TrimStart('.').ToLowerInvariant()).ToList() ?? _model.Extensions);
        _frame.Child = _view;
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        _view?.Dispose();
        _model?.Dispose();
        base.Dispose();
    }
}
