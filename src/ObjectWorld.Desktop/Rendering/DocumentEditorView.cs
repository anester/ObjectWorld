using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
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
    /// <summary>Rows drawn at once in the grid; the filter narrows the rest.</summary>
    public const int RowWindow = 200;

    private readonly CodeEditor _editor = new(language: null);
    private readonly MarkdownView _preview = new();
    private readonly ScrollViewer _previewScroll;
    private readonly DispatcherTimer _timer;
    private readonly Grid _sourcePane = new();
    private readonly StackPanel _gridPane = new();
    private readonly StackPanel _grid = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brushes.DarkOrange };
    private readonly Button _edit = new() { Content = "Edit" };
    private readonly Button _split = new() { Content = "Split" };
    private readonly Button _previewOnly = new() { Content = "Preview" };
    private readonly Button _format = new() { Content = "Format" };
    private readonly Button _exportCsv = new() { Content = "Export CSV" };
    private readonly TextBox _filter = new() { PlaceholderText = "Filter rows", Width = 160 };
    private readonly Border _frame;
    private ObjectSnapshot? _snapshot;
    private ObjectId? _docId;
    private string _kind = "";
    private string _stored = "";
    private bool _applying;
    private DocumentTable _table = DocumentTable.Empty();
    private int _sortColumn = -1;
    private bool _sortDescending;
    private string _mode = "split";

    public DocumentEditorView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Context.World.Changed += OnWorldChanged;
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
        _exportCsv.Click += (_, _) => ExportRequested?.Invoke(this, ExportCsv());
        _filter.TextChanged += (_, _) => BuildGrid();
        AutomationProperties.SetName(_filter, "Filter rows");
        AutomationProperties.SetName(_editor, "Document text");

        _sourcePane.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        _sourcePane.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        Grid.SetColumn(_editor, 0);
        Grid.SetColumn(_previewScroll, 1);
        _sourcePane.Children.Add(_editor);
        _sourcePane.Children.Add(_previewScroll);

        _gridPane.Children.Add(new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });

        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new Control[] { _edit, _split, _previewOnly, _format, _exportCsv, _filter })
        {
            b.Margin = new Avalonia.Thickness(0, 0, 4, 4);
            bar.Children.Add(b);
        }
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        Grid.SetRow(_message, 1);
        Grid.SetRow(_warning, 2);
        Grid.SetRow(_sourcePane, 3);
        Grid.SetRow(_gridPane, 3);
        body.Children.Add(bar);
        body.Children.Add(_message);
        body.Children.Add(_warning);
        body.Children.Add(_sourcePane);
        body.Children.Add(_gridPane);
        _frame = new Border { BorderBrush = Brushes.Silver, BorderThickness = new Avalonia.Thickness(1), Child = body };
        SetContent(_frame);
    }

    /// <summary>Raised when the CSV of the table is wanted by the host (the view itself never writes files).</summary>
    public event EventHandler<string>? ExportRequested;

    protected override Control InteractiveContent => _frame;

    public CodeEditor Editor => _editor;
    public MarkdownView Preview => _preview;
    public DocumentTable Table => _table;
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
        if (doc is null)
        {
            _editor.IsReadOnly = true;
            _kind = "";
            Show("No document: set the document reference in the inspector.");
            Layout();
            return;
        }
        _kind = doc.GetProperty("kind").AsString();
        _editor.IsReadOnly = doc.GetProperty(PropertyKeys.ReadOnly).AsBool();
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
            _table = DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out var error);
            BuildGrid();
            Show(error);
        }
        Layout();
        Refresh();
    }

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
        _filter.IsVisible = table;
        _exportCsv.IsVisible = table;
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

    public string ExportCsv() => DocumentText.ExportCsv(_table);

    // ---- The table grid ----

    private IEnumerable<int> VisibleRows()
    {
        var filter = _filter.Text?.Trim() ?? "";
        var rows = Enumerable.Range(0, _table.Rows.Count)
            .Where(r => filter.Length == 0 || _table.Rows[r].Any(c => c?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true));
        if (_sortColumn >= 0 && _sortColumn < _table.Columns.Count)
        {
            var column = _table.Columns[_sortColumn];
            IComparable Key(int r) => _table.Rows[r][_sortColumn] is { Length: > 0 } t
                ? column.Type == DocumentColumnType.Number ? double.Parse(t, System.Globalization.CultureInfo.InvariantCulture) : t
                : (column.Type == DocumentColumnType.Number ? double.NegativeInfinity : "");
            rows = _sortDescending ? rows.OrderByDescending(Key) : rows.OrderBy(Key);
        }
        return rows;
    }

    private void BuildGrid()
    {
        if (_kind != DocumentKinds.Table)
            return;
        _grid.Children.Clear();
        var editable = Editable;
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        for (var c = 0; c < _table.Columns.Count; c++)
        {
            var index = c;
            var column = _table.Columns[c];
            var title = new Button { Content = column.Name + (_sortColumn == c ? (_sortDescending ? " ▼" : " ▲") : ""), Width = 110, Margin = new Avalonia.Thickness(0, 0, 2, 2) };
            AutomationProperties.SetName(title, $"Sort by {column.Name}");
            title.Click += (_, _) =>
            {
                _sortDescending = _sortColumn == index && !_sortDescending;
                _sortColumn = index;
                BuildGrid();
            };
            head.Children.Add(title);
        }
        if (editable)
        {
            var addColumn = new Button { Content = "+ Column" };
            addColumn.Click += (_, _) => AddColumn();
            head.Children.Add(addColumn);
        }
        _grid.Children.Add(head);
        var shown = 0;
        foreach (var r in VisibleRows())
        {
            if (shown++ >= RowWindow)
            {
                _grid.Children.Add(new TextBlock { Text = $"Showing the first {RowWindow} of the matching rows; use the filter to find the others.", Margin = new Avalonia.Thickness(0, 4) });
                break;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            for (var c = 0; c < _table.Columns.Count; c++)
            {
                var rowIndex = r;
                var colIndex = c;
                var box = new TextBox { Text = _table.Rows[r][c] ?? "", Width = 110, IsReadOnly = !editable, Margin = new Avalonia.Thickness(0, 0, 2, 2) };
                AutomationProperties.SetName(box, $"{_table.Columns[c].Name} row {r + 1}");
                box.LostFocus += (_, _) => EditCell(rowIndex, colIndex, box);
                box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) EditCell(rowIndex, colIndex, box); };
                row.Children.Add(box);
            }
            if (editable)
            {
                var rowIndex = r;
                var remove = new Button { Content = "×" };
                AutomationProperties.SetName(remove, $"Remove row {r + 1}");
                remove.Click += (_, _) => RemoveRow(rowIndex);
                row.Children.Add(remove);
            }
            _grid.Children.Add(row);
        }
        if (editable)
        {
            var add = new Button { Content = "+ Row" };
            AutomationProperties.SetName(add, "Add row");
            add.Click += (_, _) => AddRow();
            _grid.Children.Add(add);
        }
    }

    /// <summary>Sets a cell from the text typed in it; a value the column can't hold is refused, shown, and the old one put back.</summary>
    public bool EditCell(int row, int column, TextBox? box = null)
    {
        var text = box?.Text ?? "";
        return SetCell(row, column, text, box);
    }

    public bool SetCell(int row, int column, string text, TextBox? box = null)
    {
        if (!Editable || row >= _table.Rows.Count || column >= _table.Columns.Count)
            return false;
        var value = text.Length == 0 ? null : text;
        if (_table.Rows[row][column] == value)
            return true;
        if (_table.Columns[column].Check(value) is { } problem)
        {
            Show($"{_table.Columns[column].Name}: {problem}");
            if (box is not null)
                box.Text = _table.Rows[row][column] ?? "";
            return false;
        }
        var previous = _table.Rows[row][column];
        _table.Rows[row][column] = value;
        return Store(() => _table.Rows[row][column] = previous);
    }

    public bool AddRow()
    {
        if (!Editable)
            return false;
        if (_table.Rows.Count >= DocumentLimits.MaxRows)
        {
            Show($"A table can have at most {DocumentLimits.MaxRows} rows.");
            return false;
        }
        _table.Rows.Add(new string?[_table.Columns.Count]);
        return Store(() => _table.Rows.RemoveAt(_table.Rows.Count - 1));
    }

    public bool RemoveRow(int row)
    {
        if (!Editable || row >= _table.Rows.Count)
            return false;
        var removed = _table.Rows[row];
        _table.Rows.RemoveAt(row);
        return Store(() => _table.Rows.Insert(row, removed));
    }

    /// <summary>Adds a text column named column1, column2, … (rename and retype it in the document's Columns property).</summary>
    public bool AddColumn(string? name = null, DocumentColumnType type = DocumentColumnType.Text)
    {
        if (!Editable)
            return false;
        if (_table.Columns.Count >= DocumentLimits.MaxColumns)
        {
            Show($"A table can have at most {DocumentLimits.MaxColumns} columns.");
            return false;
        }
        name ??= Enumerable.Range(1, 1000).Select(n => $"column{n}").First(n => _table.IndexOf(n) < 0);
        if (_table.IndexOf(name) >= 0)
        {
            Show($"There is already a column named {name}.");
            return false;
        }
        _table.Columns.Add(new DocumentColumn(name, type, DocumentColumn.NoChoices));
        var old = _table.Rows.ToList();
        _table.Rows.Clear();
        _table.Rows.AddRange(old.Select(r => (string?[])[.. r, null]));
        return Store(() =>
        {
            _table.Columns.RemoveAt(_table.Columns.Count - 1);
            _table.Rows.Clear();
            _table.Rows.AddRange(old);
        });
    }

    public bool RemoveColumn(int column)
    {
        if (!Editable || column >= _table.Columns.Count)
            return false;
        var removed = _table.Columns[column];
        var old = _table.Rows.ToList();
        _table.Columns.RemoveAt(column);
        _table.Rows.Clear();
        _table.Rows.AddRange(old.Select(r => r.Where((_, i) => i != column).ToArray()));
        return Store(() =>
        {
            _table.Columns.Insert(column, removed);
            _table.Rows.Clear();
            _table.Rows.AddRange(old);
        });
    }

    /// <summary>Writes the table back; on a refusal the change is undone and the reason shown.</summary>
    private bool Store(Action undo)
    {
        var result = Context.Run(new SetPropertiesCommand(_docId!.Value, new Dictionary<string, WorldValue>
        {
            ["columns"] = WorldValue.Of(_table.ColumnsText()),
            ["content"] = WorldValue.Of(_table.ContentText()),
        }));
        if (!result.Succeeded)
        {
            undo();
            Show(result.Error);
            Context.ReportError(result.Error ?? "The table can't be stored.", Id);
            BuildGrid();
            return false;
        }
        Show(null);
        return true;
    }

    public override void Dispose()
    {
        _timer.Stop();
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
