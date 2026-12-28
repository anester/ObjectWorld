using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Views.Code;
using ObjectWorld.Desktop.Views.Markdown;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// Edits the referenced Document (Spec 34): source with highlighting and a preview for text, Markdown, HTML and XML,
/// and a typed grid for tables. Typing is stored when it pauses and when focus leaves. Nothing in a document runs:
/// the HTML preview is Markdown made from a safe subset, and only http(s) links open, through the host.
/// </summary>
public sealed class DocumentEditorView : ObjectView
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(600);

    private readonly CodeEditor _editor = new(language: null);
    private readonly MarkdownView _preview = new();
    private readonly ScrollViewer _previewScroll;
    private readonly DispatcherTimer _timer;
    private readonly Grid _sourcePane = new();
    private readonly TableGrid _gridPane;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brushes.DarkOrange };
    private readonly Button _edit = new() { Content = "Edit" };
    private readonly Button _split = new() { Content = "Split" };
    private readonly Button _previewOnly = new() { Content = "Preview" };
    private readonly Button _format = new() { Content = "Format" };
    private readonly Border _frame;
    private readonly Control _body;
    private readonly ReferencedFile _file;
    private FileView? _fileView;
    private (WorldRuntime World, FileId Id, string? Type, bool ReadOnly)? _shownFile;
    private ObjectSnapshot? _snapshot;
    private ObjectId? _docId;
    private string _kind = "";
    private string _stored = "";
    private bool _applying;
    private string _mode = "split";

    public DocumentEditorView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Context.World.Changed += OnWorldChanged;
        _file = new ReferencedFile(context, Load);
        _timer = new DispatcherTimer { Interval = Pause };
        _timer.Tick += (_, _) => Commit();
        _editor.TextChanged += (_, _) =>
        {
            if (_applying || !Editable)
                return;
            _timer.Stop();
            _timer.Start();
            Refresh();
        };
        _editor.TextArea.LostFocus += (_, _) => Commit();
        _preview.LinkClicked += (_, target) =>
        {
            if (Interactive && MarkdownView.IsLink(target) && target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                Context.OpenUrl(target);
        };
        _previewScroll = new ScrollViewer { Content = _preview, Padding = new Avalonia.Thickness(8), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        _edit.Click += (_, _) => SetMode("edit");
        _split.Click += (_, _) => SetMode("split");
        _previewOnly.Click += (_, _) => SetMode("preview");
        _format.Click += (_, _) => FormatXml();
        _gridPane = new TableGrid(() => Editable, StoreTable, Show);
        _gridPane.ExportRequested += (_, csv) => ExportRequested?.Invoke(this, csv);
        AutomationProperties.SetName(_editor, "Document text");

        _sourcePane.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        _sourcePane.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        Avalonia.Controls.Grid.SetColumn(_editor, 0);
        Avalonia.Controls.Grid.SetColumn(_previewScroll, 1);
        _sourcePane.Children.Add(_editor);
        _sourcePane.Children.Add(_previewScroll);

        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new Control[] { _edit, _split, _previewOnly, _format })
        {
            b.Margin = new Avalonia.Thickness(0, 0, 4, 4);
            bar.Children.Add(b);
        }
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        Avalonia.Controls.Grid.SetRow(_message, 1);
        Avalonia.Controls.Grid.SetRow(_warning, 2);
        Avalonia.Controls.Grid.SetRow(_sourcePane, 3);
        Avalonia.Controls.Grid.SetRow(_gridPane, 3);
        body.Children.Add(bar);
        body.Children.Add(_message);
        body.Children.Add(_warning);
        body.Children.Add(_sourcePane);
        body.Children.Add(_gridPane);
        _body = body;
        _frame = new Border { BorderBrush = Brushes.Silver, BorderThickness = new Avalonia.Thickness(1), Child = body };
        SetContent(_frame);
    }

    /// <summary>Raised when the CSV of the table is wanted by the host (the view itself never writes files).</summary>
    public event EventHandler<string>? ExportRequested;

    protected override Control InteractiveContent => _frame;

    public CodeEditor Editor => _editor;
    public MarkdownView Preview => _preview;
    public DocumentTable Table => _gridPane.Table;
    public string Message => _message.IsVisible ? _message.Text ?? "" : "";
    public string Warning => _warning.IsVisible ? _warning.Text ?? "" : "";
    public bool ShowsGrid => _gridPane.IsVisible;
    public bool ShowsPreview => _previewScroll.IsVisible;
    public bool ShowsSource => _editor.IsVisible;
    public bool CanFormat => _format.IsVisible;

    private bool Interactive => Context.Mode == CanvasMode.Interact && !IsDisposed;
    private bool Editable => Interactive && !_editor.IsReadOnly && _docId is not null;

    private void SetMode(string mode)
    {
        _mode = mode;
        if (Interactive)
            Context.Run(new SetPropertyCommand(Id, "mode", WorldValue.Of(mode)));
        Layout();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _mode = snapshot.GetProperty("mode").AsString();
        _editor.WordWrap = snapshot.GetProperty("wordWrap").AsBool();
        AutomationProperties.SetName(this, snapshot.Name ?? "Document editor");
        Load();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!IsDisposed && _docId is { } doc && change.ObjectId == doc)
            Load();
    }

    /// <summary>Reads the referenced document into the view.</summary>
    private void Load()
    {
        if (_snapshot is null)
            return;
        ObjectSnapshot? doc = null;
        _docId = null;
        if (_snapshot.References.TryGetValue("document", out var target) && Context.World.TryGetSnapshot(target) is { } found)
        {
            doc = found;
            _docId = target;
        }
        _file.Look(doc is null ? _snapshot.GetProperty(LinkedFileDefinition.FileProperty).AsString() : "");
        ShowFile();
        if (_fileView is not null)
            return;
        if (doc is null)
        {
            _editor.IsReadOnly = true;
            _kind = "";
            Show(_file.Problem ?? "No document: set the document reference, or choose a file, in the inspector.");
            Layout();
            return;
        }
        _kind = doc.GetProperty("kind").AsString();
        var problem = doc.GetProperty(LinkedFileDefinition.StatusProperty).AsString();
        _editor.IsReadOnly = doc.GetProperty(PropertyKeys.ReadOnly).AsBool() || problem.Length > 0;
        if (DocumentKinds.IsText(_kind))
        {
            _editor.SyntaxHighlighting = SourceHighlighting.For(_kind switch { "markdown" => SourceLanguages.Markdown, "html" => SourceLanguages.Html, "xml" => SourceLanguages.Xml, _ => "" });
            var text = doc.GetProperty("content").AsString();
            if (text != _stored)
            {
                _timer.Stop();
                _stored = text;
                if (_editor.Text != text)
                {
                    _applying = true;
                    try { _editor.Text = text; }
                    finally { _applying = false; }
                }
            }
        }
        else
        {
            _gridPane.Table = DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out var error);
            Show(error);
        }
        Layout();
        Refresh();
        if (problem.Length > 0)
            Show(problem);
    }

    /// <summary>Puts the file's own editor in place of the document's, or takes it away.</summary>
    private void ShowFile()
    {
        // While designing, and where it can't be changed, the file is only shown.
        (WorldRuntime, FileId, string?, bool)? wanted = _file is { World: { } world, Entry: { } entry } ? (world, entry.Id, entry.TypeId, _file.IsReadOnly || Context.Mode != CanvasMode.Interact) : null;
        if (_shownFile == wanted)
            return;
        _shownFile = wanted;
        _fileView?.Dispose();
        _fileView = null;
        if (wanted is var (files, id, type, readOnly) && Context is ViewModels.ShellViewModel { FileServices: { } services })
            _fileView = new FileView(services.Views, new WorldFileContext(files, id, _file.Run, readOnly) { OpenUrl = url => Context.OpenUrl(url) }, type, files.Types);
        _frame.Child = _fileView is null ? _body : _fileView;
    }

    /// <summary>The editor of a file that is shown without a document; null otherwise.</summary>
    public Control? FileEditor => _fileView?.Child;

    private void Show(string? text)
    {
        _message.Text = text;
        _message.IsVisible = !string.IsNullOrEmpty(text);
    }

    private void Layout()
    {
        var table = _kind == DocumentKinds.Table;
        var text = _kind.Length > 0 && !table;
        _gridPane.IsVisible = table;
        _sourcePane.IsVisible = text;
        var previewable = _kind is "markdown" or "html";
        var mode = previewable ? _mode : "edit";
        _editor.IsVisible = mode != "preview";
        _previewScroll.IsVisible = previewable && mode != "edit";
        _sourcePane.ColumnDefinitions[0].Width = _editor.IsVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _sourcePane.ColumnDefinitions[1].Width = _previewScroll.IsVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _edit.IsVisible = _split.IsVisible = _previewOnly.IsVisible = previewable;
        _format.IsVisible = _kind == DocumentKinds.Xml;
    }

    /// <summary>Updates what's derived from the text: the preview, the XML problem and the secret warning.</summary>
    private void Refresh()
    {
        if (!DocumentKinds.IsText(_kind) || _kind.Length == 0)
        {
            _warning.IsVisible = false;
            return;
        }
        var text = _editor.Text ?? "";
        if (_kind == DocumentKinds.Markdown)
            _preview.Markdown = text;
        else if (_kind == DocumentKinds.Html)
            _preview.Markdown = DocumentText.HtmlToMarkdown(text);
        Show(_kind == DocumentKinds.Xml ? DocumentText.XmlProblem(text) : null);
        _warning.Text = DocumentText.SecretWarning;
        _warning.IsVisible = DocumentText.LooksLikeASecret(text);
    }

    /// <summary>Stores what has been typed, if anything is waiting. A refusal (such as the size limit) is shown and reported.</summary>
    public void Commit()
    {
        _timer.Stop();
        if (!Editable || _editor.Text == _stored || !DocumentKinds.IsText(_kind))
            return;
        var text = _editor.Text;
        var result = Context.Run(new SetPropertyCommand(_docId!.Value, "content", WorldValue.Of(text)));
        if (result.Succeeded)
            _stored = text;
        else
        {
            Show(result.Error);
            Context.ReportError(result.Error ?? "The document can't be stored.", Id);
        }
    }

    private void FormatXml()
    {
        if (!Editable)
            return;
        try
        {
            var formatted = DocumentText.FormatXml(_editor.Text);
            _editor.Text = formatted;
            Commit();
        }
        catch (WorldException ex)
        {
            Show(ex.Message);
        }
    }

    // ---- The table ----

    public TableGrid Grid => _gridPane;

    private string? StoreTable(DocumentTable table)
    {
        var result = Context.Run(new SetPropertiesCommand(_docId!.Value, new Dictionary<string, WorldValue>
        {
            ["columns"] = WorldValue.Of(table.ColumnsText()),
            ["content"] = WorldValue.Of(table.ContentText()),
        }));
        if (result.Succeeded)
            return null;
        Context.ReportError(result.Error ?? "The table can't be stored.", Id);
        return result.Error ?? "The table can't be stored.";
    }

    public override void Dispose()
    {
        _timer.Stop();
        _fileView?.Dispose();
        _file.Dispose();
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
