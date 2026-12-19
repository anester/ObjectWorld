using System.Text.Json.Nodes;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A refusal that names the limit or rule, and changes nothing.</summary>
public sealed class WorkbookException(string message) : Exception(message);

/// <summary>The workbook could not be read. <see cref="IsNewer"/> is true when it was written by a later version, which must never be rewritten.</summary>
public sealed class WorkbookFormatException(string message, bool isNewer = false) : Exception(message)
{
    public bool IsNewer { get; } = isNewer;
}

public sealed class Cell
{
    public CellValue Value { get; set; }
    /// <summary>The formula without the leading =, or null for a plain value.</summary>
    public string? Formula { get; set; }
    public int Style { get; set; }
    public SortedDictionary<string, JsonNode?>? Extra { get; set; }

    public bool IsStored => !Value.IsEmpty || Formula is not null || Style != 0;

    public Cell Clone() => new()
    {
        Value = Value, Formula = Formula, Style = Style,
        Extra = Extra is null ? null : new SortedDictionary<string, JsonNode?>(Extra.ToDictionary(e => e.Key, e => e.Value?.DeepClone()), StringComparer.Ordinal),
    };

    public bool SameAs(Cell? other)
    {
        if (other is null) return !IsStored;
        return Value == other.Value && Formula == other.Formula && Style == other.Style
            && (Extra?.Count ?? 0) == (other.Extra?.Count ?? 0)
            && (Extra is null || Extra.All(e => other.Extra!.TryGetValue(e.Key, out var o) && e.Value?.ToJsonString() == o?.ToJsonString()));
    }
}

/// <summary>Size, hidden state and format of a whole row or column.</summary>
public sealed class LineInfo
{
    public double? Size { get; set; }
    public bool Hidden { get; set; }
    public int Style { get; set; }
    public SortedDictionary<string, JsonNode?>? Extra { get; set; }
}

public sealed class Sheet
{
    private readonly Dictionary<CellAddress, Cell> _cells = [];

    internal Sheet(Workbook owner, string name)
    {
        Owner = owner;
        Name = name;
    }

    public Workbook Owner { get; }
    public string Name { get; internal set; }
    public string? TabColor { get; set; }
    public bool Hidden { get; set; }
    public int FrozenRows { get; set; }
    public int FrozenColumns { get; set; }
    public SortedDictionary<int, LineInfo> Columns { get; } = [];
    public SortedDictionary<int, LineInfo> Rows { get; } = [];
    public SortedDictionary<string, JsonNode?> Extra { get; } = new(StringComparer.Ordinal);

    public int CellCount => _cells.Count;
    public IEnumerable<KeyValuePair<CellAddress, Cell>> Cells => _cells;

    public Cell? Get(CellAddress address) => _cells.GetValueOrDefault(address);

    /// <summary>Stores a cell (or removes it when it holds nothing), refusing past the limits.</summary>
    public void Set(CellAddress address, Cell cell)
    {
        if (!address.IsValid) throw new WorkbookException($"{address} is outside the grid (rows 1 to {SpreadsheetLimits.MaxRows:N0}, columns A to XFD).");
        CheckCell(cell);
        if (!cell.IsStored)
        {
            _cells.Remove(address);
            return;
        }
        var isNew = !_cells.ContainsKey(address);
        if (isNew)
        {
            if (_cells.Count + 1 > SpreadsheetLimits.MaxCellsPerSheet)
                throw new WorkbookException(SpreadsheetLimits.TooMany("filled cells on this sheet", _cells.Count + 1, SpreadsheetLimits.MaxCellsPerSheet));
            var total = Owner.CellCount + 1;
            if (total > SpreadsheetLimits.MaxCellsPerWorkbook)
                throw new WorkbookException(SpreadsheetLimits.TooMany("filled cells in the workbook", total, SpreadsheetLimits.MaxCellsPerWorkbook));
        }
        _cells[address] = cell;
    }

    public void Clear(CellAddress address) => _cells.Remove(address);

    /// <summary>The cells in saving order: by row, then column.</summary>
    public IEnumerable<KeyValuePair<CellAddress, Cell>> OrderedCells() => _cells.OrderBy(c => c.Key);

    /// <summary>The bottom right of the filled cells, or null on an empty sheet.</summary>
    public CellAddress? UsedRange() =>
        _cells.Count == 0 ? null : new CellAddress(_cells.Keys.Max(a => a.Row), _cells.Keys.Max(a => a.Column));

    private void CheckCell(Cell cell)
    {
        if (cell.Style < 0 || cell.Style >= Owner.Styles.Count) throw new WorkbookException($"Style {cell.Style} does not exist.");
        if (cell.Formula is { } f && f.Length > SpreadsheetLimits.MaxFormulaChars)
            throw new WorkbookException(SpreadsheetLimits.TooLong("The formula", f.Length, SpreadsheetLimits.MaxFormulaChars));
        var v = cell.Value;
        if (v.Kind == CellValueKind.Number && !double.IsFinite(v.Number)) throw new WorkbookException("A number must be finite.");
        if (v.Kind is CellValueKind.Text or CellValueKind.Error && v.Text.Length > SpreadsheetLimits.MaxCellChars)
            throw new WorkbookException(SpreadsheetLimits.TooLong("The cell text", v.Text.Length, SpreadsheetLimits.MaxCellChars));
    }
}

/// <summary>Spec 37 §1: up to 32 sheets of sparse cells, a shared style table and defined names.</summary>
public sealed class Workbook
{
    private Dictionary<string, int>? _styleIndex;

    public Workbook()
    {
        Styles.Add(new CellStyle());
    }

    /// <summary>A workbook with one empty sheet, as a new spreadsheet starts.</summary>
    public static Workbook CreateEmpty()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Sheet1");
        return workbook;
    }

    public List<CellStyle> Styles { get; } = [];
    public List<Sheet> Sheets { get; } = [];
    public SortedDictionary<string, string> Names { get; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, JsonNode?> Extra { get; } = new(StringComparer.Ordinal);

    public int CellCount => Sheets.Sum(s => s.CellCount);

    public Sheet? FindSheet(string name) => Sheets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    public Sheet AddSheet(string name, int? index = null)
    {
        if (Sheets.Count >= SpreadsheetLimits.MaxSheets)
            throw new WorkbookException(SpreadsheetLimits.TooMany("sheets", Sheets.Count + 1, SpreadsheetLimits.MaxSheets));
        CheckSheetName(name, null);
        var sheet = new Sheet(this, name);
        Sheets.Insert(index ?? Sheets.Count, sheet);
        return sheet;
    }

    public void RenameSheet(Sheet sheet, string name)
    {
        CheckSheetName(name, sheet);
        sheet.Name = name;
    }

    public void RemoveSheet(Sheet sheet)
    {
        if (Sheets.Count == 1) throw new WorkbookException("A workbook needs at least one sheet.");
        Sheets.Remove(sheet);
    }

    public static string? SheetNameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "A sheet name can't be empty.";
        if (name.Length > SpreadsheetLimits.MaxSheetNameChars) return $"A sheet name is at most {SpreadsheetLimits.MaxSheetNameChars} characters.";
        if (name.IndexOfAny([':', '\\', '/', '?', '*', '[', ']']) >= 0) return "A sheet name can't contain : \\ / ? * [ ]";
        return null;
    }

    private void CheckSheetName(string name, Sheet? except)
    {
        if (SheetNameProblem(name) is { } problem) throw new WorkbookException(problem);
        if (Sheets.Any(s => s != except && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new WorkbookException($"There is already a sheet named {name} (names aren't case sensitive).");
    }

    /// <summary>The number of the style equal to this one, adding it when it's new. Equal styles are stored once.</summary>
    public int InternStyle(CellStyle style)
    {
        if (_styleIndex is null)
        {
            _styleIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < Styles.Count; i++) _styleIndex.TryAdd(Styles[i].Key, i);
        }
        var key = style.Key;
        if (_styleIndex.TryGetValue(key, out var found)) return found;
        Styles.Add(style.Clone());
        _styleIndex[key] = Styles.Count - 1;
        return Styles.Count - 1;
    }
}
