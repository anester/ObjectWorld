using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A cell reference found in formula text: <c>B7</c>, <c>$B$7</c>, <c>Sheet2!B7</c> or <c>'My sheet'!B7</c>.</summary>
public readonly record struct FormulaReference(string? Sheet, int Column, bool ColumnAbsolute, int Row, bool RowAbsolute);

/// <summary>
/// Finds and rewrites cell references in formula text without parsing the formula (Spec 37 §6: pasting adjusts relative references,
/// cutting makes references follow). Text in quotes is left alone, and so are names such as <c>LOG10(</c>.
/// </summary>
public static partial class FormulaReferences
{
    [GeneratedRegex(@"(?<![A-Za-z0-9_.$'])(?<sheet>(?:'(?:[^']|'')+'|[A-Za-z_][A-Za-z0-9_.]*)!)?(?<ca>\$?)(?<col>[A-Za-z]{1,3})(?<ra>\$?)(?<row>[0-9]{1,7})(?![A-Za-z0-9_(.])")]
    private static partial Regex ReferencePattern();

    /// <summary>Rewrites every reference with <paramref name="map"/> (new column and row), or to #REF! when it returns null.</summary>
    public static string Map(string formula, Func<FormulaReference, (int Column, int Row)?> map)
    {
        var result = new StringBuilder(formula.Length);
        var i = 0;
        while (i < formula.Length)
        {
            if (formula[i] == '"')
            {
                var end = i + 1;
                while (end < formula.Length)
                {
                    if (formula[end] == '"')
                    {
                        if (end + 1 < formula.Length && formula[end + 1] == '"') { end += 2; continue; }
                        break;
                    }
                    end++;
                }
                end = Math.Min(end + 1, formula.Length);
                result.Append(formula, i, end - i);
                i = end;
                continue;
            }
            var next = formula.IndexOf('"', i);
            var stop = next < 0 ? formula.Length : next;
            result.Append(MapPlain(formula[i..stop], map));
            i = stop;
        }
        return result.ToString();
    }

    private static string MapPlain(string text, Func<FormulaReference, (int Column, int Row)?> map) =>
        ReferencePattern().Replace(text, m =>
        {
            var column = CellAddress.ParseColumn(m.Groups["col"].Value);
            var row = int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture);
            if (column == 0 || row is < 1 or > SpreadsheetLimits.MaxRows) return m.Value;
            var prefix = m.Groups["sheet"].Value;
            string? sheet = null;
            if (prefix.Length > 0)
            {
                sheet = prefix[..^1];
                if (sheet.StartsWith('\'')) sheet = sheet[1..^1].Replace("''", "'");
            }
            var reference = new FormulaReference(sheet, column, m.Groups["ca"].Length > 0, row, m.Groups["ra"].Length > 0);
            if (map(reference) is not { } moved || moved.Column is < 1 or > SpreadsheetLimits.MaxColumns || moved.Row is < 1 or > SpreadsheetLimits.MaxRows)
                return "#REF!";
            return prefix + m.Groups["ca"].Value + CellAddress.ColumnName(moved.Column) + m.Groups["ra"].Value + moved.Row.ToString(CultureInfo.InvariantCulture);
        });

    /// <summary>The formula as it reads after being copied by (rows, columns): relative parts move, absolute parts stay.</summary>
    public static string Shift(string formula, int rows, int columns) =>
        Map(formula, r => (r.ColumnAbsolute ? r.Column : r.Column + columns, r.RowAbsolute ? r.Row : r.Row + rows));
}
