using System.Globalization;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.DataGrid;

/// <summary>
/// One colour rule, written <c>status = Failed -> red</c>. The comparisons are <c>=</c>, <c>!=</c>,
/// <c>&gt;</c>, <c>&gt;=</c>, <c>&lt;</c>, <c>&lt;=</c> and <c>~</c> (contains). Text ignores case.
/// </summary>
public sealed record ColorRule(string Column, string Operator, string Value, string Color)
{
    private static readonly string[] Operators = ["!=", ">=", "<=", "=", ">", "<", "~"];

    /// <summary>The rules that parse, one per line; other lines are skipped.</summary>
    public static IReadOnlyList<ColorRule> Parse(string text) =>
        [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseLine).OfType<ColorRule>()];

    public static ColorRule? ParseLine(string line)
    {
        var arrow = line.LastIndexOf("->", StringComparison.Ordinal);
        var length = 2;
        if (arrow < 0)
            (arrow, length) = (line.LastIndexOf('→'), 1);
        if (arrow < 0)
            return null;
        var condition = line[..arrow];
        var color = line[(arrow + length)..].Trim();
        // The leftmost operator, preferring the two-character ones at the same place.
        var found = Operators.Select(o => (Operator: o, At: condition.IndexOf(o, StringComparison.Ordinal)))
            .Where(o => o.At > 0).OrderBy(o => o.At).ThenByDescending(o => o.Operator.Length).FirstOrDefault();
        if (found.Operator is null || color.Length == 0)
            return null;
        var column = condition[..found.At].Trim();
        return column.Length == 0 ? null : new ColorRule(column, found.Operator, condition[(found.At + found.Operator.Length)..].Trim(), color);
    }

    public bool Applies(WorldValue cell)
    {
        var text = GridModel.Format(cell);
        if (Operator == "~")
            return text.Contains(Value, StringComparison.CurrentCultureIgnoreCase);
        int? order = cell is IntValue or DoubleValue && double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? cell.AsDouble().CompareTo(number)
            : null;
        if (Operator is "=" or "!=")
        {
            var equal = order is { } n ? n == 0 : string.Equals(text, Value, StringComparison.CurrentCultureIgnoreCase);
            return equal == (Operator == "=");
        }
        // Sizes are only compared between numbers.
        return order is { } o && Operator switch
        {
            ">" => o > 0,
            ">=" => o >= 0,
            "<" => o < 0,
            _ => o <= 0,
        };
    }
}
