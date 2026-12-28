using Avalonia.Controls;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>The Spreadsheet view object: a <see cref="WorkbookPane"/> on the Spreadsheet it refers to, with what needs the world's other objects.</summary>
public sealed class SpreadsheetView : ObjectView, IWorkbookSource
{
    private readonly WorkbookPane _pane;
    private ObjectId? _source;

    public SpreadsheetView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _pane = new WorkbookPane(this);
        _pane.GridControl.InsertChartRequested = InsertChart;
        _pane.Toolbar.MakeTableRequested = () => MakeTableDocument();
        _pane.Toolbar.TableNames = TableDocumentNames;
        _pane.Toolbar.FillFromTableRequested = name => FillFromTableDocument(name);
        SetContent(_pane);
        Context.World.Changed += OnWorldChanged;
    }

    protected override Control? InteractiveContent => _pane.GridControl;

    public WorkbookPane Pane => _pane;
    public SheetGridControl GridControl => _pane.GridControl;
    public Workbook? Workbook => _pane.Workbook;
    public SpreadsheetFindPanel FindPanel => _pane.FindPanel;
    public string NameBoxText => _pane.NameBoxText;
    public string StatusText => _pane.StatusText;
    public string MessageText => _pane.MessageText;
    public string FormulaBarText => _pane.FormulaBarText;
    public string HintText => _pane.HintText;
    public string ActiveSheetName => _pane.ActiveSheetName;
    public IReadOnlyList<string> TabNames => _pane.TabNames;

    public bool CommitFormulaBar(string text) => _pane.CommitFormulaBar(text);
    public bool GoTo(string? text) => _pane.GoTo(text);
    public bool SelectSheet(string name) => _pane.SelectSheet(name);
    public bool AddSheetFromUi() => _pane.AddSheetFromUi();
    public bool DeleteSheetFromUi(Sheet sheet) => _pane.DeleteSheetFromUi(sheet);
    public Task<bool> RequestDeleteSheetAsync(Sheet sheet) => _pane.RequestDeleteSheetAsync(sheet);
    public string? ImportXlsx(byte[] bytes, string fileName, bool replace) => _pane.ImportXlsx(bytes, fileName, replace);
    public int ImportCsvText(string text, CsvImportSettings settings) => _pane.ImportCsvText(text, settings);

    // ---- The workbook of the referenced Spreadsheet ----

    private ObjectSnapshot? Book => _source is { } id ? Context.World.TryGetSnapshot(id) : null;

    string? IWorkbookSource.Text => Book is { } book && FileStatus(book).Length == 0 ? book.GetProperty("workbook").AsString() : null;

    string? IWorkbookSource.Problem => Book is { } book ? FileStatus(book) : "Pick a Spreadsheet as this view's workbook in the inspector.";

    bool IWorkbookSource.IsReadOnly => Book?.GetProperty(PropertyKeys.ReadOnly).AsBool() != false;

    string? IWorkbookSource.Save(string text)
    {
        if (_source is not { } id) return "There is no spreadsheet to save to.";
        var result = Context.RunUserEdit(new SetPropertyCommand(id, "workbook", WorldValue.Of(text)));
        return result.Succeeded ? null : result.Error ?? "The change was refused.";
    }

    void IWorkbookSource.ReportError(string message) => Context.ReportError(message, Id);
    void IWorkbookSource.ShowInfo(string message) => Context.ShowInfo(message);

    private static string FileStatus(ObjectSnapshot book) => book.GetProperty(LinkedFileDefinition.StatusProperty).AsString();

    protected override void Update(ObjectSnapshot snapshot)
    {
        _source = snapshot.References.TryGetValue("workbook", out var target) ? target : null;
        _pane.Reload();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!IsDisposed && _source is { } source && change.ObjectId == source) _pane.Reload();
    }

    // ---- With the world's other objects ----

    private IReadOnlyList<string> TableDocumentNames() =>
    [
        .. Context.World.CaptureSnapshot().Objects.Values
            .Where(o => o.TypeKey == TypeKeys.Document && o.GetProperty("kind").AsString() == ObjectWorld.Core.Documents.DocumentKinds.Table && o.Name is { Length: > 0 })
            .Select(o => o.Name!).Order(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Data ▸ Make table document from selection (Spec 40.5): typed columns, the first row as names when it is all text.</summary>
    public bool MakeTableDocument()
    {
        var sheet = GridControl.Sheet;
        var range = GridControl.Selection.Last;
        if (range.IsSingleCell && SelectedUsedRange(sheet) is { } used) range = used;
        var header = SheetDataRuntime.LooksLikeHeader(sheet, range);
        if (SheetTables.FromRange(sheet, range, header, out var problem) is not { } table)
        {
            Context.ReportError(problem ?? "That can't be made into a table.", Id);
            return false;
        }
        var taken = Context.World.CaptureSnapshot().Objects.Values.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        var name = sheet.Name.Length > 0 ? sheet.Name : "Table";
        for (var i = 2; taken.Contains(name); i++) name = $"{sheet.Name} {i}";
        var result = Context.Run(new CreateObjectCommand(TypeKeys.Document, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["kind"] = WorldValue.Of(ObjectWorld.Core.Documents.DocumentKinds.Table),
            ["columns"] = WorldValue.Of(table.Columns),
            ["content"] = WorldValue.Of(table.Content),
        }));
        if (result.Succeeded) Context.ShowInfo($"Made the table document '{name}'.");
        return result.Succeeded;
    }

    private static CellRange? SelectedUsedRange(Sheet sheet) =>
        CellRange.TryParse(ScriptValues.UsedRange(sheet), out var used) ? used : null;

    /// <summary>Data ▸ Fill from table document: the column names, then the rows, at the active cell, as one undo step.</summary>
    public bool FillFromTableDocument(string name)
    {
        var doc = Context.World.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == TypeKeys.Document && o.Name == name);
        if (doc is null || doc.GetProperty("kind").AsString() != ObjectWorld.Core.Documents.DocumentKinds.Table)
        {
            Context.ReportError($"There is no table document named '{name}'.", Id);
            return false;
        }
        var table = ObjectWorld.Core.Documents.DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out _);
        if (table.Columns.Count == 0) { Context.ReportError($"'{name}' has no columns.", Id); return false; }
        var rows = GridControl.PutInputs(SheetTables.ToCells(table), boldHeader: true);
        if (rows == 0 && GridControl.Notice is { Length: > 0 } notice) Context.ReportError(notice, Id);
        return rows > 0;
    }

    /// <summary>"Insert chart from selection" (Spec 40.4): a Spreadsheet range for the cells and a chart next to this view bound to it.</summary>
    private void InsertChart(CellRange range)
    {
        if (_source is not { } book || Context.World.TryGetSnapshot(Id) is not { } me) return;
        var sheetName = GridControl.Sheet.Name;
        var quoted = sheetName.Any(c => !char.IsLetterOrDigit(c) && c != '_') ? $"'{sheetName.Replace("'", "''")}'" : sheetName;
        var address = $"{quoted}!{range}";
        var header = SheetDataRuntime.LooksLikeHeader(GridControl.Sheet, range);
        var data = SheetDataRuntime.Read(GridControl.Sheet.Owner, address, header, DateTimeOffset.UtcNow);
        if (data is null || data.Columns.Count == 0) { Context.ReportError("There is nothing to chart in that selection."); return; }
        var numeric = data.Columns.Skip(1).Where(c => c.Kind == ValueKind.Double).Select(c => c.Name).Take(8).ToList();
        if (numeric.Count == 0 && data.Columns[0].Kind == ValueKind.Double) numeric.Add(data.Columns[0].Name);
        if (numeric.Count == 0) { Context.ReportError("The selection has no numbers to chart."); return; }

        string Unique(string name)
        {
            var taken = Context.World.CaptureSnapshot().Objects.Values.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
            var candidate = name;
            for (var i = 2; taken.Contains(candidate); i++) candidate = $"{name} {i}";
            return candidate;
        }
        var bookName = Context.World.TryGetSnapshot(book)?.Name ?? "Spreadsheet";
        var created = Context.Run(new CreateObjectCommand(SpreadsheetExtension.RangeTypeKey, Unique($"{bookName} data"),
            InitialProperties: new Dictionary<string, WorldValue> { ["range"] = WorldValue.Of(address), ["header"] = WorldValue.Of(header) }));
        if (!created.Succeeded || created.ObjectId is not { } rangeId) return;
        Context.Run(new SetReferenceCommand(rangeId, "workbook", book));
        var x = me.GetProperty(PropertyKeys.X).AsDouble() + me.GetProperty(PropertyKeys.Width).AsDouble() + 16;
        var chart = Context.Run(new CreateObjectCommand("charts.chart", Unique($"{bookName} chart"), me.ParentId,
            InitialProperties: new Dictionary<string, WorldValue>
            {
                [PropertyKeys.X] = WorldValue.Of(x),
                [PropertyKeys.Y] = me.GetProperty(PropertyKeys.Y),
                ["xColumn"] = WorldValue.Of(numeric.Contains(data.Columns[0].Name) ? "" : data.Columns[0].Name),
                ["yColumns"] = WorldValue.Of(string.Join(", ", numeric)),
            }));
        if (chart.Succeeded && chart.ObjectId is { } chartId)
        {
            Context.Run(new SetReferenceCommand(chartId, "source", rangeId));
            Context.SelectedId = chartId;
        }
        else Context.ReportError(chart.Error ?? "The chart can't be made (is the Charts extension installed?).");
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
