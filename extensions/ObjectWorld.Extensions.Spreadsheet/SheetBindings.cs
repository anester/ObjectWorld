using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// The <c>sheet:</c> binding source (Spec 37.2.2): <c>{sheet:Budget!Sheet1!B2}</c> is a cell's displayed text, <c>{sheet:Budget!Total}</c>
/// a defined name that points at one cell. Read-only. A sheet, cell or name that isn't there shows <c>#REF!</c> or <c>#NAME?</c>,
/// and the binding recovers when it comes back. A range is <c>#VALUE!</c> (use a data source for ranges).
/// </summary>
internal static class SheetBindings
{
    public const string Prefix = "sheet";

    public static WorldValue Read(ObjectSnapshot target, string tail)
    {
        var text = target.GetProperty("workbook").AsString();
        Workbook book;
        try
        {
            book = text.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(text);
            WorkbookEngine.For(book).RecalculateAll();
        }
        catch (Exception ex) when (ex is WorkbookFormatException or WorkbookException) { return WorldValue.Of("#REF!"); }
        return WorldValue.Of(Resolve(book, tail.Trim(), 0));
    }

    private static string Resolve(Workbook book, string reference, int depth)
    {
        var bang = reference.LastIndexOf('!');
        if (bang < 0)
        {
            if (depth > 4) return "#REF!";
            return book.Names.TryGetValue(reference, out var target) ? Resolve(book, target.TrimStart('='), depth + 1) : "#NAME?";
        }
        var sheetName = reference[..bang].Trim();
        if (sheetName.Length >= 2 && sheetName[0] == '\'' && sheetName[^1] == '\'') sheetName = sheetName[1..^1].Replace("''", "'");
        if (book.FindSheet(sheetName) is not { } sheet) return "#REF!";
        var address = reference[(bang + 1)..].Trim().Replace("$", "");
        if (address.Contains(':', StringComparison.Ordinal)) return "#VALUE!";
        if (!CellAddress.TryParse(address, out var cell)) return "#REF!";
        var value = sheet.Get(cell);
        return value is null ? "" : NumberFormat.Format(value.Value, book.Styles[value.Style].NumFmt).Text;
    }
}
