using System.Text.RegularExpressions;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A cell reference found in a formula: <c>B7</c>, <c>$B$7</c>, <c>Sheet2!B7</c> or <c>'My sheet'!B7</c>.</summary>
public readonly record struct FormulaReference(string? Sheet, int Column, bool ColumnAbsolute, int Row, bool RowAbsolute);

/// <summary>
/// Moves the references of a formula (Spec 37 part 1 §5): copy and fill shift the relative parts, cut makes references follow, insert and delete
/// move or break them, renaming a sheet changes the names in them. The formula is read into a tree, changed and written back, so what the edit box
/// shows afterwards is the standard form. A formula that can't be read is returned as it was.
/// </summary>
public static partial class FormulaReferences
{
    /// <summary>
    /// Rewrites every reference or range. <paramref name="replace"/> gets the first reference and, for a range, the second; it returns the new ones,
    /// or null for #REF!. For whole columns (<c>A:A</c>) and whole rows (<c>3:3</c>) the other axis spans the sheet and isn't changed.
    /// </summary>
    public static string Rewrite(string formula, Func<FormulaReference, FormulaReference?, (FormulaReference First, FormulaReference? Second)?> replace)
    {
        if (!FormulaParser.TryParse(formula, out var tree, out _)) return formula;
        var rewritten = Walk(tree, replace);
        return ReferenceEquals(rewritten, tree) ? formula : FormulaWriter.Write(rewritten);
    }

    private static FormulaReference ToReference(RefNode r, string? sheet) => new(sheet, r.Column, r.ColumnAbsolute, r.Row, r.RowAbsolute);
    private static bool Valid(FormulaReference r) => r.Column is >= 1 and <= SpreadsheetLimits.MaxColumns && r.Row is >= 1 and <= SpreadsheetLimits.MaxRows;
    private static RefNode ToNode(FormulaReference r) => new(r.Sheet, r.Column, r.ColumnAbsolute, r.Row, r.RowAbsolute);

    private static FormulaNode Walk(FormulaNode node, Func<FormulaReference, FormulaReference?, (FormulaReference First, FormulaReference? Second)?> replace)
    {
        switch (node)
        {
            case RefNode r:
                {
                    if (replace(ToReference(r, r.Sheet), null) is not { } result || !Valid(result.First)) return new ErrorNode("#REF!");
                    return result.First == ToReference(r, r.Sheet) ? node : ToNode(result.First);
                }
            case RangeNode r:
                {
                    var (from, to) = (ToReference(r.From, r.Sheet), ToReference(r.To, r.Sheet));
                    if (replace(from, to) is not { Second: { } second } result) return new ErrorNode("#REF!");
                    var (newFrom, newTo) = (result.First, second);
                    if (r.WholeColumns) (newFrom, newTo) = (newFrom with { Row = 1, RowAbsolute = false }, newTo with { Row = SpreadsheetLimits.MaxRows, RowAbsolute = false });
                    if (r.WholeRows) (newFrom, newTo) = (newFrom with { Column = 1, ColumnAbsolute = false }, newTo with { Column = SpreadsheetLimits.MaxColumns, ColumnAbsolute = false });
                    if (!Valid(newFrom) || !Valid(newTo)) return new ErrorNode("#REF!");
                    if (newFrom == from && newTo == to) return node;
                    return r with { Sheet = newFrom.Sheet, From = ToNode(newFrom), To = ToNode(newTo) };
                }
            case UnaryNode u:
                {
                    var operand = Walk(u.Operand, replace);
                    return ReferenceEquals(operand, u.Operand) ? node : u with { Operand = operand };
                }
            case BinaryNode b:
                {
                    var (left, right) = (Walk(b.Left, replace), Walk(b.Right, replace));
                    return ReferenceEquals(left, b.Left) && ReferenceEquals(right, b.Right) ? node : b with { Left = left, Right = right };
                }
            case CallNode c:
                {
                    var changed = false;
                    var arguments = new List<FormulaNode>(c.Arguments.Count);
                    foreach (var a in c.Arguments)
                    {
                        var w = Walk(a, replace);
                        changed |= !ReferenceEquals(w, a);
                        arguments.Add(w);
                    }
                    return changed ? c with { Arguments = arguments } : node;
                }
            default: return node;
        }
    }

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

    /// <summary>The formula as it reads after being copied by (rows, columns): relative parts move, absolute parts stay.</summary>
    public static string Shift(string formula, int rows, int columns) =>
        Map(formula, r => (r.ColumnAbsolute ? r.Column : r.Column + columns, r.RowAbsolute ? r.Row : r.Row + rows));

    /// <summary>A sheet name as written before the !, in quotes when it has spaces or other odd characters, or looks like a cell.</summary>
    public static string QuoteSheet(string name) =>
        SimpleName().IsMatch(name) && !CellAddress.TryParse(name, out _) && !name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) && !name.Equals("FALSE", StringComparison.OrdinalIgnoreCase)
            ? name : "'" + name.Replace("'", "''") + "'";

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex SimpleName();
}
