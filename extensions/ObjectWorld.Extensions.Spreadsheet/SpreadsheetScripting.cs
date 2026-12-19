using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Script handle for a Spreadsheet (Spec 37.2.1): <c>var s = World.Find&lt;SpreadsheetObject&gt;("Budget"); s.Sheet("Q1").Set("B2", 42);</c></summary>
public sealed class SpreadsheetObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The workbook as saved (JSON). Read it with <see cref="WorkbookSerializer.Read"/>.</summary>
    public string Workbook => GetString("workbook");

    /// <summary>The names of the sheets in order.</summary>
    public IReadOnlyList<string> SheetNames => [.. Load().Sheets.Select(s => s.Name)];

    /// <summary>A sheet by name (not case sensitive). Throws when there is none.</summary>
    public SheetHandle Sheet(string name)
    {
        if (Load().FindSheet(name) is not { } sheet) throw new WorldException($"There is no sheet named '{name}'.");
        return new SheetHandle(this, sheet.Name);
    }

    /// <summary>Adds an empty sheet at the end (1 to 31 characters, not used yet, at most 32 sheets).</summary>
    public SheetHandle AddSheet(string name)
    {
        Edit(book =>
        {
            if (book.Sheets.Count >= SpreadsheetLimits.MaxSheets) throw new WorkbookException(SpreadsheetLimits.TooMany("sheets", book.Sheets.Count + 1, SpreadsheetLimits.MaxSheets));
            if (string.IsNullOrWhiteSpace(name) || name.Length > SpreadsheetLimits.MaxSheetNameChars) throw new WorkbookException("A sheet name is 1 to 31 characters.");
            if (book.FindSheet(name) is not null) throw new WorkbookException($"There is already a sheet named '{name}'.");
            book.AddSheet(name);
        });
        return new SheetHandle(this, name);
    }

    /// <summary>Removes a sheet and what it holds; the last sheet can't be removed.</summary>
    public void RemoveSheet(string name) => Edit(book =>
    {
        if (book.FindSheet(name) is not { } sheet) throw new WorkbookException($"There is no sheet named '{name}'.");
        if (book.Sheets.Count == 1) throw new WorkbookException("The last sheet can't be removed.");
        book.RemoveSheet(sheet);
    });

    /// <summary>Replaces this workbook with the sheets of an xlsx file (bytes). Macros are never loaded; what can't be carried over is skipped. Returns a report; throws, changing nothing, when the file can't be read.</summary>
    public string ImportXlsx(byte[] bytes)
    {
        string report;
        Workbook book;
        try { book = Xlsx.Read(bytes, out var r); report = r.ToString(); }
        catch (XlsxException ex) { throw new WorldException(ex.Message); }
        WorkbookEngine.For(book).RecalculateAll();
        Set("workbook", WorldValue.Of(WorkbookSerializer.Write(book)));
        return report;
    }

    /// <summary>The workbook as an xlsx file (bytes); formulas are written with their cached values.</summary>
    public byte[] ExportXlsx() => Xlsx.Write(Load());

    internal Workbook Load()
    {
        var text = Workbook;
        var book = text.Length == 0 ? Spreadsheet.Workbook.CreateEmpty() : WorkbookSerializer.Read(text);
        WorkbookEngine.For(book).RecalculateAll();
        return book;
    }

    /// <summary>One change: load, apply, recalculate, save as one property write (one undo step in the world).</summary>
    internal void Edit(Action<Workbook> change)
    {
        var book = Load();
        change(book);
        WorkbookEngine.For(book).RecalculateAll();
        Set("workbook", WorldValue.Of(WorkbookSerializer.Write(book)));
    }

    internal T Read<T>(Func<Workbook, T> read) => read(Load());
}

/// <summary>One sheet of a Spreadsheet, for scripts.</summary>
public sealed class SheetHandle(SpreadsheetObject owner, string name)
{
    public string Name { get; } = name;

    /// <summary>The block of cells that hold something, like <c>A1:C10</c>, or "" when the sheet is empty.</summary>
    public string UsedRange => owner.Read(book => ScriptValues.UsedRange(Find(book)));

    /// <summary>A value: double, string, bool, DateTime (dates are numbers with a date format) or an error text like <c>#DIV/0!</c>; null for an empty cell.</summary>
    public object? Get(string address) => Range(address).Values is { Length: > 0 } v ? v[0, 0] : null;

    /// <summary>Sets one cell: a number, text, bool, DateTime, null (clears) or "=SUM(B3:B9)".</summary>
    public void Set(string address, object? value) => Range(address).Values = new object?[,] { { value } };

    public RangeHandle Range(string a1)
    {
        if (!CellRange.TryParse(a1, out var range)) throw new WorldException($"'{a1}' isn't a cell or range like B2 or A1:C10.");
        return new RangeHandle(owner, Name, range);
    }

    /// <summary>Puts CSV (or tab-separated) text on the sheet with its top left cell at <paramref name="at"/>. Numbers, true/false and yyyy-mm-dd dates become values; returns the rows read.</summary>
    public int ImportCsv(string text, string at = "A1", char separator = ',', IEnumerable<int>? textColumns = null)
    {
        var options = new CsvOptions { Separator = separator, TextColumns = new HashSet<int>(textColumns ?? []) };
        var rows = CsvFormat.Split(text, options);
        if (rows.Count == 0) return 0;
        var width = rows.Max(r => r.Count);
        var values = new object?[rows.Count, width];
        for (var r = 0; r < rows.Count; r++)
            for (var c = 0; c < rows[r].Count; c++)
            {
                var field = rows[r][c];
                var value = CsvFormat.Value(field, !options.TextColumns.Contains(c + 1));
                values[r, c] = value is string t && t.StartsWith('=') ? new LiteralText(t) : value;
            }
        if (!CellAddress.TryParse(at, out var start)) throw new WorldException($"'{at}' isn't a cell like A1.");
        var end = new CellAddress(start.Row + rows.Count - 1, start.Column + width - 1);
        if (!end.IsValid) throw new WorkbookException("The text doesn't fit on the sheet.");
        Range($"{start}:{end}").Values = values;
        return rows.Count;
    }

    /// <summary>The used range (or <paramref name="range"/>) as CSV text; numbers are written with full precision.</summary>
    public string ExportCsv(string? range = null, char separator = ',', bool bom = false)
    {
        var area = Range(range ?? (UsedRange is { Length: > 0 } used ? used : "A1"));
        var values = area.Values;
        var rows = new List<List<string>>();
        for (var r = 0; r < values.GetLength(0); r++)
        {
            var row = new List<string>();
            for (var c = 0; c < values.GetLength(1); c++)
                row.Add(values[r, c] switch
                {
                    null => "",
                    bool b => b ? "TRUE" : "FALSE",
                    DateTime d => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    double n => n.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    var other => other.ToString() ?? "",
                });
            rows.Add(row);
        }
        return CsvFormat.Join(rows, new CsvOptions { Separator = separator }, bom);
    }

    internal Sheet Find(Workbook book) => book.FindSheet(Name) ?? throw new WorldException($"The sheet '{Name}' is gone.");
}

/// <summary>A range of one sheet, for scripts. Reading and writing a range is one recalculation.</summary>
public sealed class RangeHandle(SpreadsheetObject owner, string sheetName, CellRange range)
{
    public string Address => ScriptValues.Describe(range);

    public object?[,] Values
    {
        get => owner.Read(book =>
        {
            var sheet = book.FindSheet(sheetName) ?? throw new WorldException($"The sheet '{sheetName}' is gone.");
            var (rows, columns) = Size();
            var result = new object?[rows, columns];
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < columns; c++)
                    result[r, c] = ScriptValues.ToObject(sheet.Get(new CellAddress(range.FirstRow + r, range.FirstColumn + c)), book);
            return result;
        });
        set
        {
            var rows = value.GetLength(0);
            var columns = value.GetLength(1);
            if ((long)rows * columns > SpreadsheetLimits.MaxCellsPerSheet) throw new WorkbookException(SpreadsheetLimits.TooMany("cells in one write", (long)rows * columns, SpreadsheetLimits.MaxCellsPerSheet));
            var (height, width) = Size();
            var single = rows == 1 && columns == 1;
            if (!single && (height, width) != (rows, columns) && (height, width) != (1, 1))
                throw new WorkbookException($"The values are {rows} by {columns} but the range {Address} is {height} by {width}.");
            Write(value, single && (height, width) != (1, 1));
        }
    }

    /// <summary>Empties the cells (formats stay).</summary>
    public void Clear() => Fill(null);

    /// <summary>Sets every cell of the range to one value.</summary>
    public void Fill(object? value) => owner.Edit(book =>
    {
        var sheet = SheetOf(book);
        foreach (var address in Addresses()) ScriptValues.Store(book, sheet, address, value);
    });

    /// <summary>A number format pattern for every cell of the range, like <c>0.00</c>.</summary>
    public string Format
    {
        set => owner.Edit(book =>
        {
            var sheet = SheetOf(book);
            foreach (var address in Addresses())
            {
                var old = sheet.Get(address);
                var style = book.Styles[old?.Style ?? 0].Clone();
                style.NumFmt = value;
                var cell = old?.Clone() ?? new Cell();
                cell.Style = book.InternStyle(style);
                sheet.Set(address, cell);
            }
        });
    }

    private (int Rows, int Columns) Size() => (range.LastRow - range.FirstRow + 1, range.LastColumn - range.FirstColumn + 1);

    private Sheet SheetOf(Workbook book) => book.FindSheet(sheetName) ?? throw new WorldException($"The sheet '{sheetName}' is gone.");

    private IEnumerable<CellAddress> Addresses()
    {
        var (rows, columns) = Size();
        if ((long)rows * columns > SpreadsheetLimits.MaxCellsPerSheet) throw new WorkbookException(SpreadsheetLimits.TooMany("cells in one range", (long)rows * columns, SpreadsheetLimits.MaxCellsPerSheet));
        for (var r = range.FirstRow; r <= range.LastRow; r++)
            for (var c = range.FirstColumn; c <= range.LastColumn; c++) yield return new CellAddress(r, c);
    }

    private void Write(object?[,] values, bool repeat) => owner.Edit(book =>
    {
        var sheet = SheetOf(book);
        var (height, width) = Size();
        var rows = repeat ? height : values.GetLength(0);
        var columns = repeat ? width : values.GetLength(1);
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
                ScriptValues.Store(book, sheet, new CellAddress(range.FirstRow + r, range.FirstColumn + c), repeat ? values[0, 0] : values[r, c]);
    });
}

/// <summary>Text that stays text even when it starts with = (imported cells).</summary>
internal sealed record LiteralText(string Text);

internal static class ScriptValues
{
    public static string Describe(CellRange r) => r.IsSingleCell ? new CellAddress(r.FirstRow, r.FirstColumn).ToString() : $"{new CellAddress(r.FirstRow, r.FirstColumn)}:{new CellAddress(r.LastRow, r.LastColumn)}";

    public static string UsedRange(Sheet sheet)
    {
        if (sheet.CellCount == 0) return "";
        var cells = sheet.Cells.Where(c => c.Value.IsStored).Select(c => c.Key).ToList();
        if (cells.Count == 0) return "";
        return Describe(new CellRange(new CellAddress(cells.Min(a => a.Row), cells.Min(a => a.Column)), new CellAddress(cells.Max(a => a.Row), cells.Max(a => a.Column))));
    }

    public static object? ToObject(Cell? cell, Workbook book)
    {
        if (cell is null || cell.Value.IsEmpty) return null;
        var v = cell.Value;
        return v.Kind switch
        {
            CellValueKind.Number => IsDate(book.Styles[cell.Style].NumFmt) ? CellInput.FromSerial(v.Number) : v.Number,
            CellValueKind.Boolean => v.Flag,
            _ => v.Text,
        };
    }

    private static bool IsDate(string? format) => format is not null && (format.Contains('y', StringComparison.OrdinalIgnoreCase) || format.Contains('d', StringComparison.OrdinalIgnoreCase) && !format.Contains('[')) ;

    public static void Store(Workbook book, Sheet sheet, CellAddress address, object? value)
    {
        var old = sheet.Get(address);
        var cell = new Cell { Style = old?.Style ?? 0, Extra = old?.Extra };
        switch (value)
        {
            case null: break;
            case LiteralText literal: cell.Value = CellValue.Of(literal.Text); break;
            case string text when text.StartsWith('=') && text.Length > 1:
                if (text.Length > SpreadsheetLimits.MaxFormulaChars) throw new WorkbookException("A formula is at most 8,192 characters.");
                if (!FormulaParser.TryParse(text[1..], out var node, out var problem)) throw new WorkbookException($"The formula in {address} can't be read: {problem}");
                cell.Formula = FormulaWriter.Write(node);
                break;
            case string text:
                if (text.Length > SpreadsheetLimits.MaxCellChars) throw new WorkbookException(SpreadsheetLimits.TooLong("A cell", text.Length, SpreadsheetLimits.MaxCellChars));
                cell.Value = text.Length == 0 ? default : CellValue.Of(text);
                break;
            case bool flag: cell.Value = CellValue.Of(flag); break;
            case DateTime date:
                cell.Value = CellValue.Of(CellInput.ToSerial(date));
                var style = book.Styles[cell.Style].Clone();
                if (style.NumFmt is null or "General") { style.NumFmt = "yyyy-mm-dd"; cell.Style = book.InternStyle(style); }
                break;
            case double or float or int or long or short or byte or decimal:
                cell.Value = CellValue.Of(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture));
                break;
            default: throw new WorkbookException($"A cell can hold a number, text, true/false, a date or a formula, not {value.GetType().Name}.");
        }
        if (cell.IsStored) sheet.Set(address, cell); else sheet.Clear(address);
    }
}
