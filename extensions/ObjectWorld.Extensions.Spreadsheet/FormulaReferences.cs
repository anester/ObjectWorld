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
    [GeneratedRegex(@"(?<![A-Za-z0-9_.$'])(?<sheet>(?:'(?:[^']|'')+'|[A-Za-z_][A-Za-z0-9_.]*)!)?(?<ca>\$?)(?<col>[A-Za-z]{1,3})(?<ra>\$?)(?<row>[0-9]{1,7})(?:(?<colon>:)(?<ca2>\$?)(?<col2>[A-Za-z]{1,3})(?<ra2>\$?)(?<row2>[0-9]{1,7}))?(?![A-Za-z0-9_(.])")]
    private static partial Regex ReferencePattern();

    /// <summary>
    /// Rewrites every reference or range <c>A1:B2</c>. <paramref name="replace"/> gets the first reference and, for a range, the second;
    /// it returns the new first and second, or null for #REF!.
    /// </summary>
    public static string Rewrite(string formula, Func<FormulaReference, FormulaReference?, (FormulaReference First, FormulaReference? Second)?> replace) =>
        Walk(formula, text => ReferencePattern().Replace(text, m =>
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
            var first = new FormulaReference(sheet, column, m.Groups["ca"].Length > 0, row, m.Groups["ra"].Length > 0);
            FormulaReference? second = null;
            if (m.Groups["colon"].Success)
            {
                var column2 = CellAddress.ParseColumn(m.Groups["col2"].Value);
                var row2 = int.Parse(m.Groups["row2"].Value, CultureInfo.InvariantCulture);
                if (column2 == 0 || row2 is < 1 or > SpreadsheetLimits.MaxRows) return m.Value;
                second = new FormulaReference(sheet, column2, m.Groups["ca2"].Length > 0, row2, m.Groups["ra2"].Length > 0);
            }
            if (replace(first, second) is not { } result || !Valid(result.First) || (result.Second is { } s2 && !Valid(s2))) return "#REF!";
            var newPrefix = result.First.Sheet == sheet ? prefix : result.First.Sheet is { } renamed ? QuoteSheet(renamed) + "!" : "";
            return newPrefix + Format(result.First) + (result.Second is { } s ? ":" + Format(s) : "");
        }));

    /// <summary>A sheet name as written before the !, in quotes when it has spaces or other odd characters.</summary>
    public static string QuoteSheet(string name) =>
        SimpleName().IsMatch(name) ? name : "'" + name.Replace("'", "''") + "'";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SimpleName();

    private static bool Valid(FormulaReference r) => r.Column is >= 1 and <= SpreadsheetLimits.MaxColumns && r.Row is >= 1 and <= SpreadsheetLimits.MaxRows;

    private static string Format(FormulaReference r) =>
        (r.ColumnAbsolute ? "$" : "") + CellAddress.ColumnName(r.Column) + (r.RowAbsolute ? "$" : "") + r.Row.ToString(CultureInfo.InvariantCulture);

    /// <summary>Rewrites every reference with <paramref name="map"/> (new column and row), or to #REF! when it returns null.</summary>
    public static string Map(string formula, Func<FormulaReference, (int Column, int Row)?> map) =>
        Rewrite(formula, (first, second) =>
        {
            if (map(first) is not { } a) return null;
            var moved = first with { Column = a.Column, Row = a.Row };
            if (second is not { } other) return (moved, null);
            if (map(other) is not { } b) return null;
            return (moved, other with { Column = b.Column, Row = b.Row });
        });

    /// <summary>Applies <paramref name="plain"/> to the parts of a formula outside quotes.</summary>
    private static string Walk(string formula, Func<string, string> plain)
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
            result.Append(plain(formula[i..stop]));
            i = stop;
        }
        return result.ToString();
    }

    /// <summary>The formula as it reads after being copied by (rows, columns): relative parts move, absolute parts stay.</summary>
    public static string Shift(string formula, int rows, int columns) =>
        Map(formula, r => (r.ColumnAbsolute ? r.Column : r.Column + columns, r.RowAbsolute ? r.Row : r.Row + rows));
}
