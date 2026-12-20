using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// Shows the referenced Spreadsheet's first sheet: name box, the grid with scrollbars, and a status bar. The selection and scroll
/// position live here, not in the workbook, so several views of one workbook don't disturb each other.
/// </summary>
public sealed class SpreadsheetView : ObjectView
{
    private readonly SheetGridControl _grid = new();
    private readonly TextBox _nameBox = new() { Width = 110, MinHeight = 24, Margin = new Avalonia.Thickness(4, 2) };
    private readonly TextBox _formulaBar = new() { MinHeight = 24, Margin = new Avalonia.Thickness(0, 2, 4, 2), AcceptsReturn = false };
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };
    private readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(8, 2), FontSize = 11 };
    private readonly TextBlock _hint = new() { Margin = new Avalonia.Thickness(8, 0), FontSize = 11, IsVisible = false, Foreground = Avalonia.Media.Brushes.DimGray };
    private readonly TextBlock _message = new() { Margin = new Avalonia.Thickness(8, 2), IsVisible = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly SpreadsheetToolbar _toolbar;
    private readonly SpreadsheetFindPanel _findPanel;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button _addSheet = new() { Content = "+", Padding = new Avalonia.Thickness(8, 2), Margin = new Avalonia.Thickness(4, 0, 0, 0) };
    private Sheet? _active;
    private Sheet? _pendingDelete;
    private Sheet? _dragSheet;
    private ObjectId? _source;
    private string _loaded = "\0";
    private Workbook? _workbook;
    private bool _syncing;

    public SpreadsheetView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _toolbar = new SpreadsheetToolbar(_grid);
        _findPanel = new SpreadsheetFindPanel(_grid, JumpTo);
        var top = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_nameBox, Dock.Left);
        top.Children.Add(_nameBox);
        top.Children.Add(_formulaBar);
        _message.Foreground = Avalonia.Media.Brushes.Firebrick;

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetColumn(_vertical, 1);
        Grid.SetRow(_horizontal, 1);
        body.Children.Add(_grid);
        body.Children.Add(_vertical);
        body.Children.Add(_horizontal);

        var root = new DockPanel();
        DockPanel.SetDock(_hint, Dock.Top);
        DockPanel.SetDock(_findPanel, Dock.Top);
        DockPanel.SetDock(_toolbar, Dock.Top);
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        root.Children.Add(_findPanel);
        root.Children.Add(_toolbar);
        root.Children.Add(_message);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);
        var tabBar = new DockPanel { Margin = new Avalonia.Thickness(4, 2) };
        DockPanel.SetDock(_addSheet, Dock.Right);
        tabBar.Children.Add(_addSheet);
        tabBar.Children.Add(new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        DockPanel.SetDock(tabBar, Dock.Bottom);
        root.Children.Add(tabBar);
        root.Children.Add(top);
        root.Children.Add(_hint);
        root.Children.Add(body);
        SetContent(root);

        _grid.Selection.Changed += OnSelectionChanged;
        _grid.ScrollChanged += SyncScrollBars;
        _vertical.ValueChanged += (_, e) => { if (!_syncing) _grid.SetScroll(_grid.ScrollX, e.NewValue); };
        _horizontal.ValueChanged += (_, e) => { if (!_syncing) _grid.SetScroll(e.NewValue, _grid.ScrollY); };
        _nameBox.KeyDown += OnNameBoxKey;
        _formulaBar.KeyDown += OnFormulaBarKey;
        _grid.EditChanged += OnEditChanged;
        _formulaBar.TextChanged += (_, _) => ShowHint(_formulaBar.Text ?? "", _formulaBar.CaretIndex);
        _formulaBar.KeyUp += (_, _) => ShowHint(_formulaBar.Text ?? "", _formulaBar.CaretIndex);
        _grid.SheetsChanged += OnSheetsChanged;
        _grid.FindRequested += replace => _findPanel.Show(replace);
        _grid.SheetSwitchRequested += SwitchSheet;
        _addSheet.Click += (_, _) => AddSheetFromUi();
        _grid.CellsChanged += Save;
        _grid.InsertChartRequested = InsertChart;
        _grid.PasteSpecialRequested = () => _ = PasteSpecialAsync();
        _grid.LineSizeRequested = (columns, first, last) => _ = LineSizeAsync(columns, first, last);
        _grid.SortRequested = () => _ = SortAsync();
        _grid.FormatCellsRequested = () => _ = FormatCellsAsync();
        _toolbar.ImportCsvRequested = () => _ = ImportFileFromUiAsync();
        _toolbar.ExportRequested = whole => _ = ExportFromUiAsync(whole);
        _toolbar.MakeTableRequested = () => MakeTableDocument();
        _toolbar.TableNames = TableDocumentNames;
        _toolbar.FillFromTableRequested = name => FillFromTableDocument(name);
        _grid.NoticeChanged += () =>
        {
            _message.Text = _grid.Notice;
            _message.IsVisible = true;
        };
        Context.World.Changed += OnWorldChanged;
        OnSelectionChanged();
    }

    protected override Control? InteractiveContent => _grid;

    public SheetGridControl GridControl => _grid;
    public Workbook? Workbook => _workbook;
    public string NameBoxText => _nameBox.Text ?? "";
    public string StatusText => _status.Text ?? "";
    public string MessageText => _message.IsVisible ? _message.Text ?? "" : "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _source = snapshot.References.TryGetValue("workbook", out var target) ? target : null;
        Reload();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!IsDisposed && _source is { } source && change.ObjectId == source) Reload();
    }

    private void Reload()
    {
        var snapshot = _source is { } id ? Context.World.TryGetSnapshot(id) : null;
        if (snapshot is null)
        {
            _workbook = null;
            _loaded = "\0";
            _message.Text = "Pick a Spreadsheet as this view's workbook in the inspector.";
            _message.IsVisible = true;
            _grid.Show(Workbook.CreateEmpty().Sheets[0]);
            _active = null;
            RebuildTabs();
            return;
        }
        _grid.ReadOnly = snapshot.GetProperty(PropertyKeys.ReadOnly).AsBool();
        _formulaBar.IsReadOnly = _grid.ReadOnly;
        var text = snapshot.GetProperty("workbook").AsString();
        if (text == _loaded) return;
        _loaded = text;
        try
        {
            _workbook = text.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(text);
            _message.IsVisible = false;
            Formulas.WorkbookEngine.For(_workbook).RecalculateAll();
            var keep = _active is null ? null : _workbook.FindSheet(_active.Name);
            _active = keep is { Hidden: false } ? keep : _workbook.Sheets.FirstOrDefault(s => !s.Hidden) ?? _workbook.Sheets[0];
            _grid.Show(_active);
        }
        catch (Exception ex) when (ex is WorkbookFormatException or WorkbookException)
        {
            _workbook = null;
            _message.Text = "This workbook can't be shown: " + ex.Message;
            _message.IsVisible = true;
            _grid.Show(Workbook.CreateEmpty().Sheets[0]);
            _active = null;
        }
        RebuildTabs();
        OnSelectionChanged();
    }

    public SpreadsheetFindPanel FindPanel => _findPanel;

    /// <summary>Shows the sheet and cell of a find result.</summary>
    private void JumpTo(FoundCell found)
    {
        if (!ReferenceEquals(found.Sheet, _active) && !found.Sheet.Hidden) ShowSheet(found.Sheet);
        _grid.Selection.Select(found.Address);
    }

    public string FormulaBarText => _formulaBar.Text ?? "";

    /// <summary>The formula bar's action: Enter stores the text in the active cell, Escape puts the cell's own text back.</summary>
    public bool CommitFormulaBar(string text)
    {
        _grid.SetEditText(text);
        var ok = _grid.Commit(1, 0);
        if (!ok) ShowEditError();
        else _grid.Focus();
        return ok;
    }

    private void OnFormulaBarKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitFormulaBar(_formulaBar.Text ?? "");
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _grid.CancelEdit();
            ShowActiveCellText();
            _grid.Focus();
            e.Handled = true;
        }
    }

    private void ShowHint(string text, int caret)
    {
        var hint = Formulas.FormulaHelp.Hint(text, caret);
        _hint.Text = hint ?? "";
        _hint.IsVisible = hint is not null;
    }

    public string HintText => _hint.IsVisible ? _hint.Text ?? "" : "";

    private void OnEditChanged()
    {
        if (_grid.IsEditing) ShowHint(_grid.EditText, _grid.EditCaret);
        if (_grid.IsEditing && _formulaBar.Text != _grid.EditText) _formulaBar.Text = _grid.EditText;
        else if (!_grid.IsEditing) ShowActiveCellText();
        ShowEditError();
    }

    private void ShowEditError()
    {
        if (_grid.EditError is { } error)
        {
            _message.Text = error;
            _message.IsVisible = true;
        }
        else if (_workbook is not null) _message.IsVisible = false;
    }

    private void ShowActiveCellText()
    {
        var cell = _grid.Sheet.Get(_grid.Selection.Active);
        _formulaBar.Text = CellInput.EditText(cell, _grid.Sheet.Owner.Styles[cell?.Style ?? 0].NumFmt);
    }

    /// <summary>Writes the workbook back to the object. The view doesn't reload what it just wrote, so scroll and selection stay.</summary>
    private void Save()
    {
        if (_workbook is null || _source is not { } id) return;
        if (_grid.EditError is null && _message.IsVisible && _message.Text == _grid.Notice) _message.IsVisible = false;
        string text;
        try { text = WorkbookSerializer.Write(_workbook); }
        catch (WorkbookException ex)
        {
            _message.Text = ex.Message;
            _message.IsVisible = true;
            return;
        }
        var previous = _loaded;
        _loaded = text;
        var result = Context.RunUserEdit(new SetPropertyCommand(id, "workbook", WorldValue.Of(text)));
        if (!result.Succeeded)
        {
            _loaded = previous;
            _message.Text = result.Error ?? "The change was refused.";
            _message.IsVisible = true;
        }
    }

    // ---- Dialogs (Spec 40.8) ----

    private async Task PasteSpecialAsync()
    {
        if (await SheetDialog.AskAsync(this, new PasteSpecialDialog()) is { } dialog)
            await _grid.PasteFromClipboardAsync(dialog.Mode, dialog.Transpose);
        _grid.Focus();
    }

    private async Task LineSizeAsync(bool columns, int first, int last)
    {
        if (await SheetDialog.AskAsync(this, new LineSizeDialog(columns, _grid.LineSize(columns, first))) is { Size: { } size })
            _grid.SetLineSize(columns, first, last, size);
        _grid.Focus();
    }

    private async Task SortAsync()
    {
        var range = _grid.SortRange;
        var titles = Enumerable.Range(range.FirstColumn, Math.Min(range.LastColumn - range.FirstColumn + 1, 200))
            .Select(c => _grid.Sheet.Get(new CellAddress(range.FirstRow, c)) is { } cell ? SheetGridControl.DisplayText(cell.Value) : "").ToList();
        if (await SheetDialog.AskAsync(this, new SortDialog(range, titles, _grid.SortRangeHasHeader)) is { } dialog)
            _grid.Sort(dialog.Keys, dialog.HasHeader);
        if (_grid.Notice is { Length: > 0 } notice) Context.ReportError(notice, Id);
        _grid.Focus();
    }

    private async Task FormatCellsAsync()
    {
        if (await SheetDialog.AskAsync(this, new FormatCellsDialog(_grid.CurrentFormat())) is { } dialog)
            _grid.ApplyFormat(dialog.Settings);
        _grid.Focus();
    }

    /// <summary>Delete from the tab menu: a sheet with data asks first, saying what is lost; an empty one just goes.</summary>
    public async Task<bool> RequestDeleteSheetAsync(Sheet sheet)
    {
        if (sheet.CellCount > 0)
        {
            var message = $"Delete the sheet '{sheet.Name}'? It has {sheet.CellCount:N0} filled cells, which go with it. Undo brings them back.";
            if (await SheetDialog.AskAsync(this, new ConfirmDialog("Delete sheet", message, "Delete")) is null) return false;
            _pendingDelete = sheet;
        }
        return DeleteSheetFromUi(sheet);
    }

    /// <summary>Data ▸ Import…: an xlsx file adds its sheets or replaces the workbook; csv, tsv and text go to the CSV dialog.</summary>
    private async Task ImportFileFromUiAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Import",
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Spreadsheets and text") { Patterns = ["*.xlsx", "*.csv", "*.tsv", "*.txt"] }],
        });
        if (files.Count == 0) return;
        var bytes = await ReadLimitedAsync(files[0]);
        if (bytes is null) return;
        if (!files[0].Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            if (top is not Window owner) return;
            var csv = new CsvImportDialog(bytes, files[0].Name);
            await csv.ShowDialog(owner);
            if (csv.Accepted) ImportCsvText(csv.Text, csv.Settings);
            return;
        }
        if (await SheetDialog.AskAsync(this, new ImportModeDialog(files[0].Name)) is not { } mode) return;
        var report = ImportXlsx(bytes, files[0].Name, mode.Replace);
        if (report is not null) await SheetDialog.AskAsync(this, new ImportReportDialog("Import report", report));
    }

    private async Task<byte[]?> ReadLimitedAsync(Avalonia.Platform.Storage.IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        if (stream.CanSeek && stream.Length > SpreadsheetLimits.MaxImportFileBytes)
        {
            Context.ReportError(SpreadsheetLimits.TooLong("The file", stream.Length, SpreadsheetLimits.MaxImportFileBytes), Id);
            return null;
        }
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    /// <summary>Puts the sheets of an xlsx file into the workbook as one undo step. Returns the report text, or null (with the reason in the message bar) when nothing changed.</summary>
    public string? ImportXlsx(byte[] bytes, string fileName, bool replace)
    {
        if (_workbook is null || _source is not { } id) return null;
        if (_grid.ReadOnly) { Context.ReportError("This spreadsheet is read-only.", Id); return null; }
        if (_grid.IsEditing && !_grid.Commit()) return null;
        try
        {
            var imported = Xlsx.Read(bytes, out var report);
            string how;
            Workbook result;
            if (replace) { result = imported; how = "replaced this workbook"; }
            else
            {
                result = WorkbookSerializer.Read(WorkbookSerializer.Write(_workbook));
                var names = XlsxFiles.AddSheets(result, imported);
                how = "added " + string.Join(", ", names.Select(n => "'" + n + "'"));
            }
            var text = WorkbookSerializer.Write(result);
            var run = Context.RunUserEdit(new SetPropertyCommand(id, "workbook", WorldValue.Of(text)));
            if (!run.Succeeded) { Context.ReportError(run.Error ?? "The import was refused.", Id); return null; }
            return XlsxFiles.Describe(fileName, report, how);
        }
        catch (Exception ex) when (ex is XlsxException or WorkbookException or WorkbookFormatException)
        {
            Context.ReportError("Can't import " + fileName + ": " + ex.Message, Id);
            return null;
        }
    }

    /// <summary>Data ▸ Export…: the whole workbook or the current sheet as xlsx, written through a temporary name.</summary>
    private async Task ExportFromUiAsync(bool whole)
    {
        if (_workbook is null || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = whole ? "Export workbook" : "Export sheet",
            SuggestedFileName = (whole ? "workbook" : _grid.Sheet.Name) + ".xlsx",
            DefaultExtension = "xlsx",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType("Excel workbook") { Patterns = ["*.xlsx"] }],
        });
        if (file is null) return;
        try
        {
            var bytes = XlsxFiles.Export(_workbook, whole ? null : _grid.Sheet);
            if (file.Path is { IsAbsoluteUri: true, IsFile: true } uri && uri.LocalPath is { } path) XlsxFiles.WriteAtomically(path, bytes);
            else
            {
                await using var stream = await file.OpenWriteAsync();
                await stream.WriteAsync(bytes);
            }
            Context.ShowInfo("Exported " + file.Name + ".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorkbookException)
        {
            Context.ReportError("Can't export: " + ex.Message, Id);
        }
    }

    /// <summary>Puts CSV text at the active cell; a refusal is shown in the message bar.</summary>
    public int ImportCsvText(string text, CsvImportSettings settings)
    {
        var rows = _grid.ImportCsvText(text, settings);
        if (rows == 0 && _grid.Notice is { Length: > 0 } notice) Context.ReportError(notice, Id);
        return rows;
    }

    private IReadOnlyList<string> TableDocumentNames() =>
    [
        .. Context.World.CaptureSnapshot().Objects.Values
            .Where(o => o.TypeKey == TypeKeys.Document && o.GetProperty("kind").AsString() == ObjectWorld.Core.Documents.DocumentKinds.Table && o.Name is { Length: > 0 })
            .Select(o => o.Name!).Order(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Data ▸ Make table document from selection (Spec 40.5): typed columns, the first row as names when it is all text.</summary>
    public bool MakeTableDocument()
    {
        var sheet = _grid.Sheet;
        var range = _grid.Selection.Last;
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
        var rows = _grid.PutInputs(SheetTables.ToCells(table), boldHeader: true);
        if (rows == 0 && _grid.Notice is { Length: > 0 } notice) Context.ReportError(notice, Id);
        return rows > 0;
    }

    /// <summary>"Insert chart from selection" (Spec 40.4): a Spreadsheet range for the cells and a chart next to this view bound to it.</summary>
    private void InsertChart(CellRange range)
    {
        if (_source is not { } book || Context.World.TryGetSnapshot(Id) is not { } me) return;
        var sheetName = _grid.Sheet.Name;
        var quoted = sheetName.Any(c => !char.IsLetterOrDigit(c) && c != '_') ? $"'{sheetName.Replace("'", "''")}'" : sheetName;
        var address = $"{quoted}!{range}";
        var header = SheetDataRuntime.LooksLikeHeader(_grid.Sheet, range);
        var data = SheetDataRuntime.Read(_grid.Sheet.Owner, address, header, DateTimeOffset.UtcNow);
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

    private void OnSelectionChanged()
    {
        if (_grid.IsEditing) _grid.Commit();
        ShowActiveCellText();
        _toolbar.SyncToActiveCell();
        _nameBox.Text = _grid.Selection.NameBoxText;
        var stats = SelectionStats.Of(_grid.Sheet, _grid.Selection);
        _status.Text = stats.Count == 0
            ? "Ready"
            : $"Average: {stats.Average:G6}    Count: {stats.Count}    Sum: {stats.Sum:G10}";
    }

    private void OnNameBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _nameBox.Text = _grid.Selection.NameBoxText;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            GoTo(_nameBox.Text);
            e.Handled = true;
        }
    }

    /// <summary>The name box's action: jump to B7, B7:D20, A:A or 3:3. Anything else is refused and the box shows the selection again.</summary>
    public bool GoTo(string? text)
    {
        if (CellRange.TryParse(text, out var range) && _workbook is not null)
        {
            _grid.Selection.SelectRange(range);
            _grid.Focus();
            return true;
        }
        if (_workbook is not null && !string.IsNullOrWhiteSpace(text))
        {
            var name = text.Trim();
            if (_grid.NameTargetOf(name) is { } target)
            {
                if (!ReferenceEquals(target.Sheet, _active) && !target.Sheet.Hidden) ShowSheet(target.Sheet);
                _grid.Selection.SelectRange(target.Range);
                _grid.Focus();
                return true;
            }
            if (_grid.DefineName(name))
            {
                _nameBox.Text = name;
                _grid.Focus();
                return true;
            }
        }
        _nameBox.Text = _grid.Selection.NameBoxText;
        return false;
    }

    // ---- Sheet tabs (37.0.6) ----

    public string ActiveSheetName => _active?.Name ?? "";
    public IReadOnlyList<string> TabNames => _workbook is null ? [] : [.. _workbook.Sheets.Where(s => !s.Hidden).Select(s => s.Name)];

    /// <summary>Shows another sheet of the workbook (by name); its selection starts at A1 and scrolling at the top.</summary>
    public bool SelectSheet(string name)
    {
        if (_workbook?.FindSheet(name) is not { Hidden: false } sheet) return false;
        ShowSheet(sheet);
        return true;
    }

    private readonly Dictionary<Sheet, (CellRange Range, CellAddress Active, double ScrollX, double ScrollY)> _remembered = [];

    private void ShowSheet(Sheet sheet)
    {
        if (_grid.IsEditing && !_grid.Commit()) return;
        if (_active is not null) _remembered[_active] = (_grid.Selection.Last, _grid.Selection.Active, _grid.ScrollX, _grid.ScrollY);
        _active = sheet;
        _pendingDelete = null;
        _grid.Show(sheet);
        // A sheet shown before comes back with its selection and scroll position; a new one starts at A1.
        if (_remembered.TryGetValue(sheet, out var back))
        {
            _grid.Selection.SelectRange(back.Range, back.Active);
            _grid.SetScroll(back.ScrollX, back.ScrollY);
        }
        else
        {
            _grid.SetScroll(0, 0);
            _grid.Selection.Select(new CellAddress(1, 1));
        }
        RebuildTabs();
        OnSelectionChanged();
    }

    private void SwitchSheet(int delta)
    {
        if (_workbook is null || _active is null) return;
        var visible = _workbook.Sheets.Where(s => !s.Hidden).ToList();
        var at = visible.IndexOf(_active);
        if (at < 0 || visible.Count == 0) return;
        ShowSheet(visible[(at + delta + visible.Count) % visible.Count]);
    }

    /// <summary>The + button: adds a sheet after the last one and shows it.</summary>
    public bool AddSheetFromUi()
    {
        if (_grid.AddSheet() is not { } sheet) return false;
        ShowSheet(sheet);
        return true;
    }

    /// <summary>Delete from the tab menu: a sheet with data asks to be deleted a second time (the message says what is lost).</summary>
    public bool DeleteSheetFromUi(Sheet sheet)
    {
        var confirmed = ReferenceEquals(_pendingDelete, sheet);
        if (_grid.DeleteSheet(sheet, confirmed))
        {
            _pendingDelete = null;
            return true;
        }
        _pendingDelete = sheet.CellCount > 0 && !confirmed ? sheet : null;
        return false;
    }

    private void OnSheetsChanged()
    {
        if (_workbook is null) return;
        if (_active is null || !_workbook.Sheets.Contains(_active) || _active.Hidden)
            ShowSheet(_workbook.Sheets.FirstOrDefault(s => !s.Hidden) ?? _workbook.Sheets[0]);
        else RebuildTabs();
    }

    private void RebuildTabs()
    {
        _tabs.Children.Clear();
        if (_workbook is null) return;
        foreach (var sheet in _workbook.Sheets.Where(s => !s.Hidden))
        {
            var tab = new Button
            {
                Content = sheet.Name,
                Padding = new Avalonia.Thickness(10, 2),
                FontWeight = ReferenceEquals(sheet, _active) ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal,
                BorderThickness = new Avalonia.Thickness(0, 0, 0, ReferenceEquals(sheet, _active) ? 3 : 1),
                BorderBrush = TabBrush(sheet),
                Tag = sheet,
            };
            AutomationProperties.SetName(tab, "Sheet " + sheet.Name);
            tab.Click += (_, _) => { if (!ReferenceEquals(_active, sheet)) ShowSheet(sheet); };
            tab.DoubleTapped += (_, _) => BeginRename(tab, sheet);
            tab.PointerPressed += (_, e) => { if (e.GetCurrentPoint(tab).Properties.IsLeftButtonPressed) _dragSheet = sheet; };
            tab.PointerReleased += (_, e) => EndTabDrag(e.GetPosition(_tabs));
            tab.ContextMenu = TabMenu(sheet);
            _tabs.Children.Add(tab);
        }
    }

    private static Avalonia.Media.IBrush TabBrush(Sheet sheet) =>
        sheet.TabColor is { } c && Avalonia.Media.Color.TryParse(c, out var color) ? new Avalonia.Media.SolidColorBrush(color) : Avalonia.Media.Brushes.Gray;

    private void EndTabDrag(Avalonia.Point at)
    {
        var dragged = _dragSheet;
        _dragSheet = null;
        if (dragged is null || _workbook is null) return;
        var visible = _workbook.Sheets.Where(s => !s.Hidden).ToList();
        for (var i = 0; i < _tabs.Children.Count && i < visible.Count; i++)
        {
            var b = _tabs.Children[i].Bounds;
            if (at.X >= b.Left && at.X < b.Right && !ReferenceEquals(visible[i], dragged))
            {
                _grid.MoveSheet(dragged, _workbook.Sheets.IndexOf(visible[i]));
                return;
            }
        }
    }

    private void BeginRename(Button tab, Sheet sheet)
    {
        var box = new TextBox { Text = sheet.Name, MinWidth = 80 };
        tab.Content = box;
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (!_grid.RenameSheet(sheet, box.Text ?? "")) RebuildTabs();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                RebuildTabs();
            }
        };
        box.LostFocus += (_, _) => { if (tab.Content == box) RebuildTabs(); };
    }

    private ContextMenu TabMenu(Sheet sheet)
    {
        MenuItem Item(string header, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => action();
            return item;
        }
        var index = _workbook!.Sheets.IndexOf(sheet);
        var menu = new ContextMenu();
        menu.Items.Add(Item("Insert", () => { if (_grid.AddSheet(index: index) is { } added) ShowSheet(added); }));
        menu.Items.Add(Item("Delete", () => _ = RequestDeleteSheetAsync(sheet)));
        menu.Items.Add(Item("Rename", () => { if (_tabs.Children.OfType<Button>().FirstOrDefault(b => ReferenceEquals(b.Tag, sheet)) is { } b) BeginRename(b, sheet); }));
        menu.Items.Add(Item("Move left", () => _grid.MoveSheet(sheet, index - 1), index > 0));
        menu.Items.Add(Item("Move right", () => _grid.MoveSheet(sheet, index + 1), index < _workbook.Sheets.Count - 1));
        var colour = new MenuItem { Header = "Tab colour" };
        foreach (var (label, value) in new (string, string?)[] { ("None", null), ("Red", "#D93025"), ("Orange", "#F29900"), ("Green", "#1E8E3E"), ("Blue", "#1A73E8"), ("Purple", "#9334E6") })
            colour.Items.Add(Item(label, () => _grid.SetTabColor(sheet, value)));
        menu.Items.Add(colour);
        menu.Items.Add(Item("Hide", () => _grid.SetSheetHidden(sheet, true)));
        var unhide = new MenuItem { Header = "Unhide", IsEnabled = _workbook.Sheets.Any(s => s.Hidden) };
        foreach (var hidden in _workbook.Sheets.Where(s => s.Hidden).ToList())
            unhide.Items.Add(Item(hidden.Name, () => _grid.SetSheetHidden(hidden, false)));
        menu.Items.Add(unhide);
        return menu;
    }

    private void SyncScrollBars()
    {
        _syncing = true;
        var (w, h) = _grid.ScrollExtent;
        _vertical.Maximum = Math.Max(0, h - _grid.ViewportHeight);
        _vertical.ViewportSize = _grid.ViewportHeight;
        _vertical.Value = _grid.ScrollY;
        _horizontal.Maximum = Math.Max(0, w - _grid.ViewportWidth);
        _horizontal.ViewportSize = _grid.ViewportWidth;
        _horizontal.Value = _grid.ScrollX;
        _syncing = false;
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
