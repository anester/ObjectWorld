using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// A data source (Spec 37.2.2) over cells. On a <b>Spreadsheet</b> it is the first sheet's used range with the first row as the header;
/// a <b>Spreadsheet range</b> picks a sheet and range (<c>Sheet1!A1:D20</c>, a defined name, or empty for the first sheet's used range)
/// and says whether its first row is a header. A column is numbers, true/false, dates or text when every cell in it is; else text.
/// It reads again, a moment after the cells change, so a burst of edits makes one refresh.
/// </summary>
public sealed class SheetDataRuntime : DataSourceRuntime
{
    public static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(100);

    private readonly object _gate = new();
    private int _generation;
    private bool _disposed;

    public SheetDataRuntime(ObjectRuntimeContext context) : base(context)
    {
        context.World.Changed += OnWorldChanged;
        Refresh(TimeSpan.Zero);
    }

    private ObjectSnapshot? Book(ObjectSnapshot self) =>
        self.TypeKey == SpreadsheetExtension.TypeKey ? self
            : self.References.TryGetValue("workbook", out var id) ? Context.World.TryGetSnapshot(id) : null;

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind is not (WorldChangeKind.PropertiesChanged or WorldChangeKind.ReferencesChanged or WorldChangeKind.Deleted or WorldChangeKind.Created))
            return;
        if (Context.World.TryGetSnapshot(Context.Id) is not { } self)
            return;
        if (change.ObjectId == Context.Id || (self.References.TryGetValue("workbook", out var id) && id == change.ObjectId))
            Refresh(RefreshDelay);
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys) { }

    private void Refresh(TimeSpan delay)
    {
        int generation;
        lock (_gate)
        {
            if (_disposed) return;
            generation = ++_generation;
        }
        _ = Task.Run(async () =>
        {
            if (delay > TimeSpan.Zero) await Task.Delay(delay, Context.Services.Time).ConfigureAwait(false);
            lock (_gate)
            {
                if (_disposed || generation != _generation || Context.WorldClosing.IsCancellationRequested) return;
            }
            Publish(ReadNow());
        });
    }

    private DataResult? ReadNow()
    {
        if (Context.World.TryGetSnapshot(Context.Id) is not { } self || Book(self) is not { } book)
            return null;
        var text = book.GetProperty("workbook").AsString();
        try
        {
            var workbook = text.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(text);
            WorkbookEngine.For(workbook).RecalculateAll();
            var isRange = self.TypeKey == SpreadsheetExtension.RangeTypeKey;
            return Read(workbook, isRange ? self.GetProperty("range").AsString() : "", !isRange || self.GetProperty("header").AsBool(), Context.Services.Time.GetUtcNow());
        }
        catch (Exception ex) when (ex is WorkbookFormatException or WorkbookException) { return null; }
    }

    /// <summary>The table in a range of a workbook, or null when the range is empty or isn't there.</summary>
    public static DataResult? Read(Workbook book, string range, bool header, DateTimeOffset producedAt)
    {
        if (!TryResolve(book, range, out var sheet, out var area)) return null;
        var firstDataRow = header ? area.FirstRow + 1 : area.FirstRow;
        var names = new List<string>();
        for (var c = area.FirstColumn; c <= area.LastColumn && names.Count < DataResult.MaxColumns; c++)
        {
            var name = header && ScriptValues.ToObject(sheet.Get(new CellAddress(area.FirstRow, c)), book) is { } h && h.ToString()!.Trim().Length > 0
                ? h.ToString()!.Trim() : $"column{c - area.FirstColumn + 1}";
            var unique = name;
            for (var i = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); i++) unique = $"{name}{i}";
            names.Add(unique);
        }
        var rows = new List<object?[]>();
        for (var r = firstDataRow; r <= area.LastRow; r++)
            rows.Add([.. Enumerable.Range(0, names.Count).Select(i => ScriptValues.ToObject(sheet.Get(new CellAddress(r, area.FirstColumn + i)), book))]);
        var kinds = names.Select((_, c) => ColumnKind(rows.Select(r => r[c]))).ToList();
        var builder = new DataResultBuilder(names.Select((n, c) => new DataColumn(n, kinds[c])));
        foreach (var row in rows)
            if (!builder.AddRow([.. row.Select((v, c) => Convert(v, kinds[c]))])) break;
        return builder.Build(producedAt);
    }

    private static ValueKind ColumnKind(IEnumerable<object?> values)
    {
        var present = values.Where(v => v is not null).ToList();
        if (present.Count == 0) return ValueKind.String;
        if (present.All(v => v is double)) return ValueKind.Double;
        if (present.All(v => v is bool)) return ValueKind.Bool;
        if (present.All(v => v is DateTime)) return ValueKind.DateTime;
        return ValueKind.String;
    }

    private static WorldValue Convert(object? value, ValueKind kind) => value switch
    {
        null => WorldValue.Null,
        double d when kind == ValueKind.Double => WorldValue.Of(d),
        bool b when kind == ValueKind.Bool => WorldValue.Of(b),
        DateTime t when kind == ValueKind.DateTime => WorldValue.Of(new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc))),
        DateTime t => WorldValue.Of(t.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)),
        double d => WorldValue.Of(d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
        bool b => WorldValue.Of(b ? "TRUE" : "FALSE"),
        _ => WorldValue.Of(value.ToString()),
    };

    /// <summary>Whether the first row of a range looks like column names: all text, with something below it.</summary>
    public static bool LooksLikeHeader(Sheet sheet, CellRange area)
    {
        if (area.LastRow <= area.FirstRow) return false;
        for (var c = area.FirstColumn; c <= area.LastColumn; c++)
            if (sheet.Get(new CellAddress(area.FirstRow, c)) is not { Value.Kind: CellValueKind.Text }) return false;
        return true;
    }

    /// <summary>Finds the sheet and cells a range text means: empty is the first sheet's used range; a defined name is followed.</summary>
    public static bool TryResolve(Workbook book, string text, out Sheet sheet, out CellRange area)
    {
        sheet = book.Sheets[0];
        area = default;
        text = text.Trim().TrimStart('=');
        if (text.Length > 0 && !text.Contains('!', StringComparison.Ordinal) && !CellRange.TryParse(text, out _) && book.Names.TryGetValue(text, out var named))
            text = named.Trim().TrimStart('=');
        var address = text;
        var bang = text.LastIndexOf('!');
        if (bang >= 0)
        {
            var sheetName = text[..bang].Trim();
            if (sheetName.Length >= 2 && sheetName[0] == '\'' && sheetName[^1] == '\'') sheetName = sheetName[1..^1].Replace("''", "'");
            if (book.FindSheet(sheetName) is not { } found) return false;
            sheet = found;
            address = text[(bang + 1)..];
        }
        var used = ScriptValues.UsedRange(sheet);
        if (used.Length == 0) return false;
        if (address.Trim().Length == 0) address = used;
        if (address.Length == 0 || !CellRange.TryParse(address, out area)) return false;
        if (CellRange.TryParse(used, out var usedArea))
            area = new CellRange(new CellAddress(area.FirstRow, area.FirstColumn), new CellAddress(Math.Min(area.LastRow, usedArea.LastRow), Math.Min(area.LastColumn, usedArea.LastColumn)));
        return area.FirstRow <= area.LastRow && area.FirstColumn <= area.LastColumn;
    }

    public override ValueTask DisposeAsync()
    {
        lock (_gate) _disposed = true;
        Context.World.Changed -= OnWorldChanged;
        return base.DisposeAsync();
    }
}
