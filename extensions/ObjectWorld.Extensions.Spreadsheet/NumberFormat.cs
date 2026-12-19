using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A value as shown, and the colour its format asks for (<c>[Red]</c>), or null.</summary>
public readonly record struct FormattedValue(string Text, string? Color);

/// <summary>
/// Number formats (Spec 37 §7): General, <c>0.00</c>, <c>#,##0</c>, <c>0%</c>, <c>$#,##0.00</c>, <c>0.00E+00</c>, dates and times
/// (<c>yyyy mm dd hh mm ss</c>, AM/PM), <c>@</c>, quoted text, and sections <c>positive;negative;zero</c> with <c>[Red]</c>.
/// The format changes how a value is shown, never the value.
/// </summary>
public static class NumberFormat
{
    private static readonly DateTime Epoch = new(1899, 12, 30);
    private static readonly string[] Colors = ["Red", "Green", "Blue", "Black", "White", "Yellow", "Magenta", "Cyan"];

    /// <summary>The formats of the toolbar's list, by their names.</summary>
    public static IReadOnlyList<(string Name, string? Format)> Presets { get; } =
    [
        ("General", null), ("Number", "0.00"), ("Number with thousands", "#,##0.00"), ("Currency", "$#,##0.00"), ("Percent", "0.00%"),
        ("Date", "m/d/yyyy"), ("Time", "h:mm AM/PM"), ("Date and time", "m/d/yyyy h:mm"), ("Scientific", "0.00E+00"), ("Text", "@"),
    ];

    public static bool IsDate(string? format) => format is not null && Sections(format).Count > 0 && IsDateSection(Sections(format)[0]);

    public static FormattedValue Format(CellValue value, string? format)
    {
        switch (value.Kind)
        {
            case CellValueKind.Boolean: return new(value.Flag ? "TRUE" : "FALSE", null);
            case CellValueKind.Text or CellValueKind.Error: return new(value.Text ?? "", null);
            case CellValueKind.Empty: return new("", null);
        }
        var n = value.Number;
        if (string.IsNullOrEmpty(format) || string.Equals(format, "General", StringComparison.OrdinalIgnoreCase))
            return new(n.ToString("G10", CultureInfo.InvariantCulture), null);
        if (format == "@") return new(n.ToString("R", CultureInfo.InvariantCulture), null);
        var sections = Sections(format);
        var index = n < 0 && sections.Count >= 2 ? 1 : n == 0 && sections.Count >= 3 ? 2 : 0;
        var section = sections[index];
        var color = ColorOf(section, out var body);
        var useMinus = n < 0 && index == 0;
        var abs = Math.Abs(n);
        string text;
        try
        {
            text = IsDateSection(body) ? FormatDate(n, body) : FormatNumber(abs, body, useMinus && abs != 0);
        }
        catch (ArgumentOutOfRangeException)
        {
            text = "#NUM!";
        }
        return new(text, color);
    }

    private static List<string> Sections(string format)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c == '"') quoted = !quoted;
            if (c == '\\' && i + 1 < format.Length) { current.Append(c).Append(format[++i]); continue; }
            if (c == ';' && !quoted) { result.Add(current.ToString()); current.Clear(); continue; }
            current.Append(c);
        }
        result.Add(current.ToString());
        return result;
    }

    private static string? ColorOf(string section, out string body)
    {
        body = section;
        string? color = null;
        for (var open = body.IndexOf('['); open >= 0; open = body.IndexOf('['))
        {
            var close = body.IndexOf(']', open);
            if (close < 0) break;
            var tag = body[(open + 1)..close];
            if (Colors.FirstOrDefault(c => string.Equals(c, tag, StringComparison.OrdinalIgnoreCase)) is { } known) color = known;
            body = body.Remove(open, close - open + 1);
        }
        return color;
    }

    private static bool IsDateSection(string section)
    {
        _ = ColorOf(section, out var body);
        var quoted = false;
        for (var i = 0; i < body.Length; i++)
        {
            var c = body[i];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (c == '\\') { i++; continue; }
            if (char.ToLowerInvariant(c) is 'y' or 'd' or 's' or 'h') return true;
            if (char.ToLowerInvariant(c) == 'm' && !body.Contains("E+", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // ---- Dates and times ----

    private sealed record DateToken(char Kind, int Length, string Text);

    private static string FormatDate(double serial, string pattern)
    {
        if (serial < 0 || serial >= 2958466) throw new ArgumentOutOfRangeException(nameof(serial));
        var when = Epoch.AddSeconds(Math.Round(serial * 86400));
        var tokens = new List<DateToken>();
        for (var i = 0; i < pattern.Length;)
        {
            var c = pattern[i];
            if (c == '"')
            {
                var end = pattern.IndexOf('"', i + 1);
                if (end < 0) end = pattern.Length;
                tokens.Add(new DateToken('"', 0, pattern[(i + 1)..end]));
                i = end + 1;
            }
            else if (c == '\\' && i + 1 < pattern.Length) { tokens.Add(new DateToken('"', 0, pattern[i + 1].ToString())); i += 2; }
            else if (c == '_' && i + 1 < pattern.Length) { tokens.Add(new DateToken('"', 0, " ")); i += 2; }
            else if (pattern.AsSpan(i).StartsWith("AM/PM", StringComparison.OrdinalIgnoreCase)) { tokens.Add(new DateToken('p', 5, "")); i += 5; }
            else if (pattern.AsSpan(i).StartsWith("A/P", StringComparison.OrdinalIgnoreCase)) { tokens.Add(new DateToken('a', 3, "")); i += 3; }
            else if (char.ToLowerInvariant(c) is 'y' or 'm' or 'd' or 'h' or 's')
            {
                var lower = char.ToLowerInvariant(c);
                var j = i;
                while (j < pattern.Length && char.ToLowerInvariant(pattern[j]) == lower) j++;
                tokens.Add(new DateToken(lower, j - i, ""));
                i = j;
            }
            else { tokens.Add(new DateToken('"', 0, c.ToString())); i++; }
        }
        var twelveHour = tokens.Any(t => t.Kind is 'p' or 'a');
        var sb = new StringBuilder();
        for (var t = 0; t < tokens.Count; t++)
        {
            var token = tokens[t];
            switch (token.Kind)
            {
                case '"': sb.Append(token.Text); break;
                case 'y': sb.Append(token.Length <= 2 ? (when.Year % 100).ToString("00", CultureInfo.InvariantCulture) : when.Year.ToString("0000", CultureInfo.InvariantCulture)); break;
                case 'd':
                    sb.Append(token.Length switch
                    {
                        1 => when.Day.ToString(CultureInfo.InvariantCulture),
                        2 => when.Day.ToString("00", CultureInfo.InvariantCulture),
                        3 => when.ToString("ddd", CultureInfo.InvariantCulture),
                        _ => when.ToString("dddd", CultureInfo.InvariantCulture),
                    });
                    break;
                case 'h':
                    var hour = twelveHour ? (when.Hour % 12 == 0 ? 12 : when.Hour % 12) : when.Hour;
                    sb.Append(token.Length == 1 ? hour.ToString(CultureInfo.InvariantCulture) : hour.ToString("00", CultureInfo.InvariantCulture));
                    break;
                case 's': sb.Append(token.Length == 1 ? when.Second.ToString(CultureInfo.InvariantCulture) : when.Second.ToString("00", CultureInfo.InvariantCulture)); break;
                case 'p': sb.Append(when.Hour < 12 ? "AM" : "PM"); break;
                case 'a': sb.Append(when.Hour < 12 ? "A" : "P"); break;
                case 'm':
                    if (IsMinute(tokens, t)) sb.Append(token.Length == 1 ? when.Minute.ToString(CultureInfo.InvariantCulture) : when.Minute.ToString("00", CultureInfo.InvariantCulture));
                    else
                        sb.Append(token.Length switch
                        {
                            1 => when.Month.ToString(CultureInfo.InvariantCulture),
                            2 => when.Month.ToString("00", CultureInfo.InvariantCulture),
                            3 => when.ToString("MMM", CultureInfo.InvariantCulture),
                            4 => when.ToString("MMMM", CultureInfo.InvariantCulture),
                            _ => when.ToString("MMMM", CultureInfo.InvariantCulture)[..1],
                        });
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>An <c>m</c> is minutes (not months) right after an hour or right before seconds.</summary>
    private static bool IsMinute(List<DateToken> tokens, int at)
    {
        for (var i = at - 1; i >= 0; i--)
        {
            if (tokens[i].Kind == '"') { if (tokens[i].Text.Trim() is "" or ":" or "." ) continue; break; }
            if (tokens[i].Kind == 'h') return true;
            break;
        }
        for (var i = at + 1; i < tokens.Count; i++)
        {
            if (tokens[i].Kind == '"') { if (tokens[i].Text.Trim() is "" or ":" or ".") continue; break; }
            if (tokens[i].Kind == 's') return true;
            break;
        }
        return false;
    }

    // ---- Numbers ----

    private static string FormatNumber(double abs, string pattern, bool minus)
    {
        // Tokens: literal text, digit placeholders (0 # ?), the point, thousands commas, percent signs and an exponent.
        var literal = new StringBuilder();
        var tokens = new List<(char Kind, string Text)>(); // L literal, D digit, . point, , comma, % percent, E exponent
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            switch (c)
            {
                case '"':
                    {
                        var end = pattern.IndexOf('"', i + 1);
                        if (end < 0) end = pattern.Length;
                        tokens.Add(('L', pattern[(i + 1)..end]));
                        i = end;
                        break;
                    }
                case '\\' when i + 1 < pattern.Length: tokens.Add(('L', pattern[++i].ToString())); break;
                case '_' when i + 1 < pattern.Length: i++; tokens.Add(('L', " ")); break;
                case '*' when i + 1 < pattern.Length: i++; break;
                case '0' or '#' or '?': tokens.Add(('D', c.ToString())); break;
                case '.': tokens.Add(('.', ".")); break;
                case ',': tokens.Add((',', ",")); break;
                case '%': tokens.Add(('%', "%")); break;
                case 'E' or 'e' when i + 1 < pattern.Length && pattern[i + 1] is '+' or '-':
                    {
                        var sign = pattern[i + 1];
                        var j = i + 2;
                        while (j < pattern.Length && pattern[j] == '0') j++;
                        tokens.Add(('E', sign + new string('0', j - i - 2)));
                        i = j - 1;
                        break;
                    }
                default: tokens.Add(('L', c.ToString())); break;
            }
        }
        var scale = tokens.Count(t => t.Kind == '%');
        for (var s = 0; s < scale; s++) abs *= 100;
        var firstDigit = tokens.FindIndex(t => t.Kind == 'D');
        var lastDigit = tokens.FindLastIndex(t => t.Kind == 'D');
        // commas after the last digit placeholder scale by a thousand each; commas between digits mean separators
        var thousands = false;
        for (var i = 0; i < tokens.Count; i++)
            if (tokens[i].Kind == ',')
            {
                if (i > firstDigit && i < lastDigit) thousands = true;
                else if (i > lastDigit && lastDigit >= 0) abs /= 1000;
            }
        var pointIndex = tokens.FindIndex(t => t.Kind == '.');
        var fractionDigits = pointIndex < 0 ? [] : tokens.Skip(pointIndex + 1).Where(t => t.Kind == 'D').Select(t => t.Text[0]).ToList();
        var integerTokens = tokens.Take(pointIndex < 0 ? tokens.Count : pointIndex).Where(t => t.Kind == 'D').Select(t => t.Text[0]).ToList();
        var exponent = tokens.FindIndex(t => t.Kind == 'E');
        var exponentText = "";
        if (exponent >= 0)
        {
            var spec = tokens[exponent].Text;
            var power = abs == 0 ? 0 : (int)Math.Floor(Math.Log10(abs)) - (integerTokens.Count - 1);
            abs = abs / Math.Pow(10, power);
            var digits = Math.Abs(power).ToString(CultureInfo.InvariantCulture).PadLeft(spec.Length - 1, '0');
            exponentText = "E" + (power < 0 ? "-" : spec[0] == '+' ? "+" : "") + digits;
            integerTokens = integerTokens.Take(Math.Max(1, integerTokens.Count)).ToList();
        }
        var rounded = Math.Round(abs, Math.Min(fractionDigits.Count, 15), MidpointRounding.AwayFromZero);
        var fixedText = rounded.ToString("F" + Math.Min(fractionDigits.Count, 15), CultureInfo.InvariantCulture);
        var parts = fixedText.Split('.');
        var integerText = parts[0];
        var fractionText = parts.Length > 1 ? parts[1] : "";
        var minimumIntegerDigits = integerTokens.Count(d => d == '0');
        integerText = integerText.TrimStart('0');
        if (integerText.Length < minimumIntegerDigits) integerText = integerText.PadLeft(minimumIntegerDigits, '0');
        if (thousands && integerText.Length > 3)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < integerText.Length; i++)
            {
                if (i > 0 && (integerText.Length - i) % 3 == 0) sb.Append(',');
                sb.Append(integerText[i]);
            }
            integerText = sb.ToString();
        }
        var minimumFraction = fractionDigits.FindLastIndex(d => d == '0') + 1;
        fractionText = fractionText.Length > minimumFraction ? fractionText.TrimEnd('0').PadRight(minimumFraction, '0') : fractionText;
        var result = new StringBuilder();
        if (minus) result.Append('-');
        var wroteInteger = false;
        var wroteFraction = false;
        var afterPoint = false;
        foreach (var (kind, text) in tokens)
        {
            switch (kind)
            {
                case 'L' or '%': result.Append(text); break;
                case '.':
                    afterPoint = true;
                    if (fractionText.Length > 0) result.Append('.');
                    break;
                case 'D':
                    if (!afterPoint && !wroteInteger) { result.Append(integerText); wroteInteger = true; }
                    else if (afterPoint && !wroteFraction) { result.Append(fractionText); wroteFraction = true; }
                    break;
                case 'E': result.Append(exponentText); break;
            }
        }
        if (firstDigit < 0) return result.ToString();
        return result.ToString();
    }
}
