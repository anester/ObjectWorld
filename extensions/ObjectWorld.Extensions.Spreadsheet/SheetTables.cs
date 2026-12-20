using System.Globalization;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Cells to a table document and back (Spec 40.5). A column is number, true/false, date or text by what all its cells hold.</summary>
public static class SheetTables
{
    /// <summary>The <c>columns</c> and <c>content</c> of a table document holding the range, or null with the reason in <paramref name="problem"/>.</summary>
    public static (string Columns, string Content)? FromRange(Sheet sheet, CellRange area, bool header, out string? problem)
    {
        problem = null;
        var result = SheetDataRuntime.Read(sheet.Owner, $"'{sheet.Name.Replace("'", "''")}'!{area}", header, DateTimeOffset.UtcNow);
        if (result is null || result.Columns.Count == 0) { problem = "There is nothing in that range."; return null; }
        if (result.Columns.Count > DocumentLimits.MaxColumns) { problem = $"A table document can have at most {DocumentLimits.MaxColumns} columns; the range has {result.Columns.Count}."; return null; }
        if (result.RowCount > DocumentLimits.MaxRows) { problem = $"A table document can have at most {DocumentLimits.MaxRows:N0} rows; the range has {result.RowCount:N0}."; return null; }
        var table = DocumentTable.Create(result.Columns.Select(c => new DocumentColumn(c.Name, c.Kind switch
        {
            ValueKind.Double => DocumentColumnType.Number,
            ValueKind.Bool => DocumentColumnType.Bool,
            ValueKind.DateTime => DocumentColumnType.Date,
            _ => DocumentColumnType.Text,
        }, DocumentColumn.NoChoices)));
        for (var r = 0; r < result.RowCount; r++)
        {
            var row = new string?[result.Columns.Count];
            for (var c = 0; c < row.Length; c++)
                row[c] = result.GetValue(r, c) switch
                {
                    NullValue => null,
                    DoubleValue d => d.Value.ToString("R", CultureInfo.InvariantCulture),
                    BoolValue b => b.Value ? "true" : "false",
                    DateTimeValue t => t.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    var v => v.AsString(),
                };
            table.Rows.Add(row);
        }
        return (table.ColumnsText(), table.ContentText());
    }

    /// <summary>The header row and the rows of a table document as cell input, ready for <see cref="SheetGridControl.PutInputs"/>.</summary>
    public static List<List<ParsedInput>> ToCells(DocumentTable table)
    {
        var rows = new List<List<ParsedInput>> { table.Columns.Select(c => new ParsedInput(CellValue.Of(c.Name))).ToList() };
        foreach (var row in table.Rows)
            rows.Add([.. table.Columns.Select((column, i) => Cell(column, row[i]))]);
        return rows;
    }

    private static ParsedInput Cell(DocumentColumn column, string? text)
    {
        if (string.IsNullOrEmpty(text)) return new ParsedInput(CellValue.Empty);
        switch (column.Type)
        {
            case DocumentColumnType.Number when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n):
                return new ParsedInput(CellValue.Of(n));
            case DocumentColumnType.Bool:
                return new ParsedInput(CellValue.Of(text == "true"));
            case DocumentColumnType.Date when DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d):
                return new ParsedInput(CellValue.Of(CellInput.ToSerial(d)), null, "yyyy-mm-dd");
            default:
                return new ParsedInput(CellValue.Of(text));
        }
    }
}
