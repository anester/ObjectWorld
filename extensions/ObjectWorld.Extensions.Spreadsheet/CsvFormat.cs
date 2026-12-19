using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What the import reads (Spec 37.2.3). Numbers and dates follow these options, not the computer's region.</summary>
public sealed record CsvOptions
{
    public char Separator { get; init; } = ',';
    public char Quote { get; init; } = '"';

    /// <summary>Columns (1-based) whose values stay text even when they look like numbers (zip codes, ids).</summary>
    public IReadOnlySet<int> TextColumns { get; init; } = new HashSet<int>();

    /// <summary>Read numbers as <c>1234.5</c> (invariant). Dates are read only as <c>yyyy-mm-dd</c>.</summary>
    public bool ParseValues { get; init; } = true;

    public static CsvOptions Tab { get; } = new() { Separator = '\t' };
}

/// <summary>CSV and tab-separated text in and out, with quotes, separators and line breaks inside cells, and an optional BOM.</summary>
public static class CsvFormat
{
    /// <summary>Splits text into rows of fields. A leading byte order mark is dropped. <c>""</c> inside quotes is one quote.</summary>
    public static List<List<string>> Split(string text, CsvOptions? options = null)
    {
        options ??= new CsvOptions();
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var wasQuoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == options.Quote)
                {
                    if (i + 1 < text.Length && text[i + 1] == options.Quote) { field.Append(c); i++; }
                    else quoted = false;
                }
                else field.Append(c);
                continue;
            }
            if (c == options.Quote && field.Length == 0 && !wasQuoted) { quoted = true; wasQuoted = true; continue; }
            if (c == options.Separator) { row.Add(field.ToString()); field.Clear(); wasQuoted = false; continue; }
            if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                wasQuoted = false;
                rows.Add(row);
                row = [];
                continue;
            }
            field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0 || wasQuoted) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }

    /// <summary>The values of a field as a script or cell would hold them: number, bool, date (as DateTime) or text.</summary>
    public static object? Value(string field, bool parse = true)
    {
        if (!parse || field.Length == 0) return field.Length == 0 ? null : field;
        if (double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !field.StartsWith('+') && !(field.Length > 1 && field[0] == '0' && char.IsDigit(field[1])))
            return number;
        if (field.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
        if (field.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
        if (field.Length == 10 && DateTime.TryParseExact(field, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
        return field;
    }

    /// <summary>Quotes a field when it holds the separator, a quote or a line break, or starts or ends with a space.</summary>
    public static string Escape(string field, CsvOptions? options = null)
    {
        options ??= new CsvOptions();
        var needs = field.Length > 0 && (field.Contains(options.Separator) || field.Contains(options.Quote) || field.Contains('\n') || field.Contains('\r') || field[0] == ' ' || field[^1] == ' ');
        return needs ? options.Quote + field.Replace(options.Quote.ToString(), new string(options.Quote, 2)) + options.Quote : field;
    }

    public static string Join(IEnumerable<IEnumerable<string>> rows, CsvOptions? options = null, bool bom = false)
    {
        options ??= new CsvOptions();
        var sb = new StringBuilder();
        if (bom) sb.Append('﻿');
        foreach (var row in rows) sb.Append(string.Join(options.Separator, row.Select(f => Escape(f, options)))).Append("\r\n");
        return sb.ToString();
    }
}
