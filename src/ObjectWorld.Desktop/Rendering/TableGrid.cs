using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core.Documents;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The typed grid of a table (Spec 34, 40.19): cells, rows, columns, filter, sorting, paste and CSV. It edits <see cref="Table"/> and
/// hands every change to its owner to store; a refusal undoes the change here and is shown.
/// </summary>
public sealed class TableGrid : StackPanel
{
    /// <summary>Rows drawn at once in the grid; the filter narrows the rest.</summary>
    public const int RowWindow = 200;

    private const double RowHeight = 34;
    private readonly Func<bool> _editable;
    private readonly Func<DocumentTable, string?> _store;
    private readonly Action<string?> _show;
    private readonly StackPanel _grid = new();
    private readonly StackPanel _frozen = new();
    private readonly Button _exportCsv = new() { Content = "Export CSV" };
    private readonly Button _importCsv = new() { Content = "Import CSV" };
    private readonly Avalonia.Controls.Primitives.ToggleButton _freeze = new() { Content = "Freeze first column" };
    private readonly TextBox _filter = new() { PlaceholderText = "Filter rows", Width = 160 };
    private DocumentTable _table = DocumentTable.Empty();
    private int _renaming = -1;
    private int _sortColumn = -1;
    private bool _sortDescending;

    /// <param name="editable">Whether the table can be changed now.</param>
    /// <param name="store">Stores a table; returns why it was refused, or null.</param>
    /// <param name="show">Shows a message, or clears it with null.</param>
    public TableGrid(Func<bool> editable, Func<DocumentTable, string?> store, Action<string?> show)
    {
        _editable = editable;
        _store = store;
        _show = show;
        _exportCsv.Click += (_, _) => ExportRequested?.Invoke(this, ExportCsv());
        _importCsv.Click += async (_, _) => await ImportFromFileAsync();
        _freeze.IsCheckedChanged += (_, _) => FreezeFirstColumn = _freeze.IsChecked == true;
        AutomationProperties.SetName(_importCsv, "Import CSV");
        AutomationProperties.SetName(_freeze, "Freeze first column");
        _filter.TextChanged += (_, _) => BuildGrid();
        AutomationProperties.SetName(_filter, "Filter rows");
        var bar = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new Control[] { _exportCsv, _importCsv, _freeze, _filter })
        {
            b.Margin = new Avalonia.Thickness(0, 0, 4, 4);
            bar.Children.Add(b);
        }
        Children.Add(bar);
        var scroller = new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        DockPanel.SetDock(_frozen, Dock.Left);
        Children.Add(new DockPanel { Children = { _frozen, scroller } });
    }

    /// <summary>Raised when the CSV of the table is wanted by the host (the view itself never writes files).</summary>
    public event EventHandler<string>? ExportRequested;

    /// <summary>The table shown; setting it draws it.</summary>
    public DocumentTable Table
    {
        get => _table;
        set
        {
            _table = value;
            BuildGrid();
        }
    }

    private bool Editable => _editable();

    private void Show(string? text) => _show(text);

    public string ExportCsv() => DocumentText.ExportCsv(_table);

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

    /// <summary>Draws the table again.</summary>
    public void BuildGrid()
    {
        _grid.Children.Clear();
        _frozen.Children.Clear();
        var freeze = _freezeFirst && _table.Columns.Count > 0;
        var editable = Editable;
        var head = new StackPanel { Orientation = Orientation.Horizontal, Height = RowHeight };
        for (var c = 0; c < _table.Columns.Count; c++)
        {
            var index = c;
            var column = _table.Columns[c];
            var target = freeze && c == 0 ? _frozen : head;
            if (_renaming == c && editable)
            {
                var rename = new TextBox { Text = column.Name, Width = 110, Margin = new Avalonia.Thickness(0, 0, 2, 2) };
                AutomationProperties.SetName(rename, $"Rename {column.Name}");
                void Finish()
                {
                    if (_renaming != index)
                        return;
                    _renaming = -1;
                    if (!RenameColumn(index, rename.Text ?? ""))
                        BuildGrid();
                }
                rename.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter) Finish();
                    else if (e.Key == Avalonia.Input.Key.Escape) { _renaming = -1; BuildGrid(); }
                };
                rename.LostFocus += (_, _) => Finish();
                target.Children.Add(rename);
                Dispatcher.UIThread.Post(() => { rename.Focus(); rename.SelectAll(); });
                continue;
            }
            var title = new Button { Content = column.Name + (_sortColumn == c ? (_sortDescending ? " ▼" : " ▲") : ""), Width = 110, Margin = new Avalonia.Thickness(0, 0, 2, 2) };
            AutomationProperties.SetName(title, $"Sort by {column.Name}");
            title.Click += (_, _) =>
            {
                _sortDescending = _sortColumn == index && !_sortDescending;
                _sortColumn = index;
                BuildGrid();
            };
            if (editable)
            {
                var menu = new ContextMenu();
                var rename = new MenuItem { Header = "Rename" };
                rename.Click += (_, _) => { _renaming = index; BuildGrid(); };
                var left = new MenuItem { Header = "Move left", IsEnabled = c > 0 };
                left.Click += (_, _) => MoveColumn(index, index - 1);
                var right = new MenuItem { Header = "Move right", IsEnabled = c < _table.Columns.Count - 1 };
                right.Click += (_, _) => MoveColumn(index, index + 1);
                menu.Items.Add(rename);
                menu.Items.Add(left);
                menu.Items.Add(right);
                title.ContextMenu = menu;
            }
            target.Children.Add(title);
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
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = RowHeight };
            for (var c = 0; c < _table.Columns.Count; c++)
            {
                var rowIndex = r;
                var colIndex = c;
                var box = new TextBox { Text = _table.Rows[r][c] ?? "", Width = 110, IsReadOnly = !editable, Margin = new Avalonia.Thickness(0, 0, 2, 2) };
                AutomationProperties.SetName(box, $"{_table.Columns[c].Name} row {r + 1}");
                box.LostFocus += (_, _) => EditCell(rowIndex, colIndex, box);
                box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) EditCell(rowIndex, colIndex, box); };
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.V && e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && editable)
                        _ = PasteFromClipboardAsync(box, rowIndex, colIndex, e);
                };
                if (freeze && c == 0)
                    _frozen.Children.Add(new Border { Height = RowHeight, Child = box });
                else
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

    /// <summary>Ctrl+V in a cell: text with tabs or line breaks goes in as a range from that cell; a single value is left to the text box.</summary>
    private async Task PasteFromClipboardAsync(TextBox box, int row, int column, Avalonia.Input.KeyEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        var text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard);
        if (text is null || (!text.Contains('\t') && !text.TrimEnd('\r', '\n').Contains('\n')))
            return;
        PasteAt(row, column, text);
    }

    /// <summary>The Import CSV button: asks for a file (read only), then replaces the table, or adds under it when the columns match.</summary>
    private async Task ImportFromFileAsync()
    {
        if (!Editable || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Import CSV",
            AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("CSV and text") { Patterns = ["*.csv", "*.tsv", "*.txt"] }],
        });
        if (files.Count == 0)
            return;
        await using var stream = await files[0].OpenReadAsync();
        if (stream.CanSeek && stream.Length > MaxImportBytes)
        {
            Show($"The file is larger than {MaxImportBytes / (1024 * 1024)} MB.");
            return;
        }
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        // The first line names the columns, as most files do; an empty table takes the file as it is.
        ImportCsv(await reader.ReadToEndAsync(), header: true, replace: _table.Columns.Count == 0 || _table.Rows.Count == 0);
    }

    /// <summary>The most a CSV file may be to import.</summary>
    public const long MaxImportBytes = 20 * 1024 * 1024;

    /// <summary>The cells of a range as tab-separated text, rows on lines (what Copy puts on the clipboard).</summary>
    public string CopyRange(int row1, int column1, int row2, int column2)
    {
        var rows = new List<IReadOnlyList<string?>>();
        for (var r = Math.Max(0, Math.Min(row1, row2)); r <= Math.Min(_table.Rows.Count - 1, Math.Max(row1, row2)); r++)
        {
            var cells = new List<string?>();
            for (var c = Math.Max(0, Math.Min(column1, column2)); c <= Math.Min(_table.Columns.Count - 1, Math.Max(column1, column2)); c++)
                cells.Add(_table.Rows[r][c] ?? "");
            rows.Add(cells);
        }
        return Csv.Write(rows, '\t');
    }

    /// <summary>
    /// Puts tab-separated text with its top left cell at a row and column, adding rows as needed. All or nothing: a cell the column
    /// can't hold, or text that runs past the last column or the row limit, refuses the whole paste and says why.
    /// </summary>
    public bool PasteAt(int row, int column, string text)
    {
        if (!Editable || row < 0 || column < 0 || column >= _table.Columns.Count)
            return false;
        var records = Csv.Parse(text.TrimEnd('\r', '\n'), '\t');
        if (records.Count == 0)
            return false;
        if (row + records.Count > DocumentLimits.MaxRows)
        {
            Show($"A table can have at most {DocumentLimits.MaxRows} rows.");
            return false;
        }
        if (column + records.Max(r => r.Count) > _table.Columns.Count)
        {
            Show($"That is {records.Max(r => r.Count)} columns wide and only {_table.Columns.Count - column} fit from here.");
            return false;
        }
        for (var r = 0; r < records.Count; r++)
            for (var c = 0; c < records[r].Count; c++)
                if (_table.Columns[column + c].Check(records[r][c].Length == 0 ? null : records[r][c]) is { } problem)
                {
                    Show($"{_table.Columns[column + c].Name} (row {row + r + 1}): {problem}");
                    return false;
                }
        var old = _table.Rows.Select(r => (string?[])r.Clone()).ToList();
        while (_table.Rows.Count < row + records.Count)
            _table.Rows.Add(new string?[_table.Columns.Count]);
        for (var r = 0; r < records.Count; r++)
            for (var c = 0; c < records[r].Count; c++)
                _table.Rows[row + r][column + c] = records[r][c].Length == 0 ? null : records[r][c];
        return Store(() => Restore(old));
    }

    private void Restore(List<string?[]> rows)
    {
        _table.Rows.Clear();
        _table.Rows.AddRange(rows);
    }

    /// <summary>Gives a column a new name; empty names and names another column has are refused.</summary>
    public bool RenameColumn(int column, string name)
    {
        name = name.Trim();
        if (!Editable || column < 0 || column >= _table.Columns.Count)
            return false;
        if (name.Length == 0 || name.Any(c => c is ':' or '\n' or '\r'))
        {
            Show("A column name can't be empty or hold a colon or a line break.");
            return false;
        }
        if (_table.IndexOf(name) is var other and >= 0 && other != column)
        {
            Show($"There is already a column named {name}.");
            return false;
        }
        var old = _table.Columns[column];
        _table.Columns[column] = old with { Name = name };
        return Store(() => _table.Columns[column] = old);
    }

    /// <summary>Moves a column so it ends up at <paramref name="to"/>, with its cells.</summary>
    public bool MoveColumn(int column, int to)
    {
        if (!Editable || column < 0 || column >= _table.Columns.Count || to < 0 || to >= _table.Columns.Count || to == column)
            return false;
        void Move(int from, int target)
        {
            var spec = _table.Columns[from];
            _table.Columns.RemoveAt(from);
            _table.Columns.Insert(target, spec);
            foreach (var row in _table.Rows)
            {
                var cell = row[from];
                var list = row.ToList();
                list.RemoveAt(from);
                list.Insert(target, cell);
                list.CopyTo(row);
            }
        }
        Move(column, to);
        return Store(() => Move(to, column));
    }

    /// <summary>The column the sample number shows first and keeps in place while the others scroll sideways.</summary>
    public bool FreezeFirstColumn
    {
        get => _freezeFirst;
        set
        {
            if (_freezeFirst == value)
                return;
            _freezeFirst = value;
            BuildGrid();
        }
    }

    private bool _freezeFirst;

    /// <summary>
    /// Puts CSV text (comma, semicolon or tab, found from the first line) in the table: replacing it, or adding rows under it when the
    /// number of columns matches. With <paramref name="header"/> the first line names the columns; a column of numbers becomes a number column.
    /// </summary>
    public bool ImportCsv(string text, bool header, bool replace)
    {
        if (!Editable)
            return false;
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = new[] { '\t', ';', ',' }.MaxBy(d => firstLine.Count(c => c == d));
        if (firstLine.IndexOf(delimiter) < 0)
            delimiter = ',';
        var records = Csv.Parse(text.TrimStart('\uFEFF'), delimiter);
        if (records.Count == 0 || records.All(r => r.All(c => c.Length == 0)))
        {
            Show("The text has no rows.");
            return false;
        }
        var width = records.Max(r => r.Count);
        var data = header ? records.Skip(1).ToList() : records;
        if (width > DocumentLimits.MaxColumns || data.Count > DocumentLimits.MaxRows)
        {
            Show($"A table can have at most {DocumentLimits.MaxColumns} columns and {DocumentLimits.MaxRows} rows.");
            return false;
        }
        var oldColumns = _table.Columns.ToList();
        var oldRows = _table.Rows.Select(r => (string?[])r.Clone()).ToList();
        if (!replace && _table.Columns.Count > 0)
        {
            if (width != _table.Columns.Count)
            {
                Show($"The text has {width} columns and the table has {_table.Columns.Count}; replace the table instead.");
                return false;
            }
            if (_table.Rows.Count + data.Count > DocumentLimits.MaxRows)
            {
                Show($"A table can have at most {DocumentLimits.MaxRows} rows.");
                return false;
            }
            for (var r = 0; r < data.Count; r++)
                for (var c = 0; c < width; c++)
                    if (_table.Columns[c].Check(Cell(data[r], c)) is { } problem)
                    {
                        Show($"{_table.Columns[c].Name} (line {r + 1 + (header ? 1 : 0)}): {problem}");
                        return false;
                    }
            _table.Rows.AddRange(data.Select(d => Enumerable.Range(0, width).Select(c => Cell(d, c)).ToArray()));
            return Store(() => Restore(oldRows));
        }
        var names = new List<string>();
        for (var c = 0; c < width; c++)
        {
            var name = header && c < records[0].Count ? records[0][c].Trim().Replace(':', '-') : "";
            if (name.Length == 0)
                name = $"column{c + 1}";
            for (var n = 2; names.Contains(name); n++)
                name = $"{name}{n}";
            names.Add(name);
        }
        var columns = Enumerable.Range(0, width).Select(c => new DocumentColumn(names[c],
            data.Count > 0 && data.All(d => Cell(d, c) is not { } v || double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) && data.Any(d => Cell(d, c) is not null)
                ? DocumentColumnType.Number : DocumentColumnType.Text, DocumentColumn.NoChoices)).ToList();
        _table.Columns.Clear();
        _table.Columns.AddRange(columns);
        _table.Rows.Clear();
        _table.Rows.AddRange(data.Select(d => Enumerable.Range(0, width).Select(c => Cell(d, c)).ToArray()));
        return Store(() =>
        {
            _table.Columns.Clear();
            _table.Columns.AddRange(oldColumns);
            Restore(oldRows);
        });
    }

    private static string? Cell(IReadOnlyList<string> record, int column) =>
        column < record.Count && record[column].Length > 0 ? record[column] : null;

    /// <summary>Stores the table; on a refusal the change is undone and the reason shown.</summary>
    private bool Store(Action undo)
    {
        if (_store(_table) is { } refused)
        {
            undo();
            Show(refused);
            BuildGrid();
            return false;
        }
        Show(null);
        return true;
    }
}
