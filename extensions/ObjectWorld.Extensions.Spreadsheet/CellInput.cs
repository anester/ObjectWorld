using System.Globalization;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What typing into a cell means (Spec 37 §4): a number, date, true/false, formula or text.</summary>
public readonly record struct ParsedInput(CellValue Value, string? Formula = null, string? NumFmt = null);

public static class CellInput
{
    private static readonly DateTime Epoch = new(1899, 12, 30);
    private static readonly string[] DateFormats = ["M/d/yyyy", "M/d/yy", "yyyy-M-d"];

    /// <summary>
    /// Reads typed text. <c>12</c>, <c>-3.5</c>, <c>1,234</c>, <c>12%</c>, <c>$5.00</c> are numbers (with the matching format),
    /// <c>3/4/2026</c> a date, <c>TRUE</c>/<c>FALSE</c> booleans, <c>=…</c> a formula, a leading <c>'</c> forces text; anything else is text.
    /// An empty string is an empty cell.
    /// </summary>
    public static ParsedInput Parse(string text)
    {
        if (text.Length == 0) return new ParsedInput(CellValue.Empty);
        if (text[0] == '\'') return new ParsedInput(CellValue.Of(text[1..]));
        if (text[0] == '=' && text.Length > 1) return new ParsedInput(CellValue.Empty, text[1..]);
        var t = text.Trim();
        if (string.Equals(t, "TRUE", StringComparison.OrdinalIgnoreCase)) return new ParsedInput(CellValue.Of(true));
        if (string.Equals(t, "FALSE", StringComparison.OrdinalIgnoreCase)) return new ParsedInput(CellValue.Of(false));
        if (TryNumber(t, out var n, out var fmt)) return new ParsedInput(CellValue.Of(n), null, fmt);
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return new ParsedInput(CellValue.Of((d.Date - Epoch).TotalDays), null, "m/d/yyyy");
        return new ParsedInput(CellValue.Of(text));
    }

    private static bool TryNumber(string t, out double n, out string? fmt)
    {
        fmt = null;
        n = 0;
        if (t.Length == 0) return false;
        var s = t;
        var style = NumberStyles.Float;
        if (s.StartsWith('$') || s.StartsWith("-$") || s.StartsWith("($"))
        {
            var negative = s.StartsWith('-') || s.StartsWith('(');
            s = s.TrimStart('-', '(', '$').TrimEnd(')');
            if (!TryPlain(s, out n)) return false;
            if (negative) n = -n;
            fmt = "$#,##0.00";
            return true;
        }
        if (s.EndsWith('%'))
        {
            if (!TryPlain(s[..^1], out n)) return false;
            n /= 100;
            fmt = "0%";
            return true;
        }
        if (s.Contains(',') && !ValidThousands(s)) return false;
        if (!double.TryParse(s.Replace(",", ""), style, CultureInfo.InvariantCulture, out n) || !double.IsFinite(n)) return false;
        if (s.Contains(',')) fmt = "#,##0";
        return true;
    }

    private static bool TryPlain(string s, out double n)
    {
        n = 0;
        if (s.Contains(',') && !ValidThousands(s)) return false;
        return double.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n);
    }

    private static bool ValidThousands(string s)
    {
        var body = s.TrimStart('-', '+');
        var whole = body.Split('.')[0];
        var groups = whole.Split(',');
        if (groups[0].Length is 0 or > 3) return false;
        return groups.Skip(1).All(g => g.Length == 3);
    }

    /// <summary>The text shown when a cell is edited: the formula with its =, a number as typed, and a ' in front of text that would otherwise be read as something else.</summary>
    public static string EditText(Cell? cell, string? numFmt = null)
    {
        if (cell is null) return "";
        if (cell.Formula is null && cell.Value.Kind == CellValueKind.Number && numFmt is not null)
        {
            var n = cell.Value.Number;
            if (NumberFormat.IsDate(numFmt) && n >= 0 && n < 2958466 && Math.Abs(n - Math.Floor(n)) < 1e-9)
                return NumberFormat.Format(cell.Value, "m/d/yyyy").Text;
            if (numFmt.Contains('%') && !numFmt.Contains('"'))
                return (n * 100).ToString("R", CultureInfo.InvariantCulture) + "%";
        }
        if (cell.Formula is { } f) return "=" + f;
        var v = cell.Value;
        switch (v.Kind)
        {
            case CellValueKind.Number: return v.Number.ToString("R", CultureInfo.InvariantCulture);
            case CellValueKind.Boolean: return v.Flag ? "TRUE" : "FALSE";
            case CellValueKind.Empty: return "";
            default:
                var back = Parse(v.Text);
                return back.Value.Kind != CellValueKind.Text || back.Formula is not null || v.Text.StartsWith('\'') ? "'" + v.Text : v.Text;
        }
    }

    public static double ToSerial(DateTime date) => (date - Epoch).TotalDays;

    public static DateTime FromSerial(double serial) => Epoch.AddDays(serial);
}
