using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>What the import dialog asks (Spec 40.5): separator, quote, whether the first row is a header, which columns stay text, and the encoding.</summary>
public sealed record CsvImportSettings
{
    public char Separator { get; init; } = ',';
    /// <summary>The quote character, or <c>'\0'</c> for none.</summary>
    public char Quote { get; init; } = '"';
    public bool HasHeader { get; init; } = true;
    /// <summary>Columns (1 is the first) whose fields are never turned into numbers, dates or true/false.</summary>
    public IReadOnlySet<int> TextColumns { get; init; } = new HashSet<int>();
    /// <summary>utf-8, utf-16, iso-8859-1 or windows-1252.</summary>
    public string Encoding { get; init; } = "utf-8";
}

public static class CsvImport
{
    public const int PreviewRows = 50;

    public static IReadOnlyList<(string Name, string Label)> Encodings { get; } =
    [
        ("utf-8", "UTF-8"), ("utf-16", "UTF-16"), ("windows-1252", "Western European (Windows-1252)"), ("iso-8859-1", "Western European (ISO 8859-1)"),
    ];

    /// <summary>The text of a file in the chosen encoding; a byte order mark picks UTF-8 or UTF-16 whatever was chosen.</summary>
    public static string Decode(byte[] bytes, string encoding)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        return encoding.ToLowerInvariant() switch
        {
            "utf-16" => Encoding.Unicode.GetString(bytes),
            "iso-8859-1" => Encoding.Latin1.GetString(bytes),
            "windows-1252" => Windows1252().GetString(bytes),
            _ => new UTF8Encoding(false, false).GetString(bytes),
        };
    }

    private static Encoding Windows1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    /// <summary>The separator that splits the first lines most evenly: a comma, semicolon, tab or bar (comma when nothing stands out).</summary>
    public static char DetectSeparator(string text)
    {
        var lines = text.Split('\n').Take(10).Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        var best = ',';
        var bestScore = 0;
        foreach (var candidate in new[] { ',', ';', '\t', '|' })
        {
            var counts = lines.Select(l => l.Count(c => c == candidate)).ToList();
            if (counts.Count == 0 || counts[0] == 0) continue;
            var score = counts.Count(n => n == counts[0]) * 1000 + counts[0];
            if (score > bestScore) (best, bestScore) = (candidate, score);
        }
        return best;
    }

    public static List<List<string>> Rows(string text, CsvImportSettings settings) =>
        CsvFormat.Split(text, new CsvOptions { Separator = settings.Separator, Quote = settings.Quote });

    /// <summary>The first rows as the dialog shows them (fields as text).</summary>
    public static List<List<string>> Preview(string text, CsvImportSettings settings, int rows = PreviewRows) =>
        [.. Rows(text.Length > 200_000 ? text[..200_000] : text, settings).Take(rows)];

    /// <summary>"1, 3" or "A, C" as column numbers; what can't be read is ignored.</summary>
    public static HashSet<int> ParseColumns(string? text)
    {
        var columns = new HashSet<int>();
        foreach (var part in (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0) columns.Add(n);
            else if (CellAddress.ParseColumn(part) is var c and > 0) columns.Add(c);
        }
        return columns;
    }

    /// <summary>What one field becomes: a number, true/false or a date unless the column is text; a field that starts with = stays text (a CSV file never makes a formula).</summary>
    public static ParsedInput Input(string field, bool asText)
    {
        if (field.Length == 0) return new ParsedInput(CellValue.Empty);
        if (asText) return new ParsedInput(CellValue.Of(field));
        return CsvFormat.Value(field) switch
        {
            double n => new ParsedInput(CellValue.Of(n)),
            bool b => new ParsedInput(CellValue.Of(b)),
            DateTime d => new ParsedInput(CellValue.Of(CellInput.ToSerial(d)), null, "yyyy-mm-dd"),
            _ => new ParsedInput(CellValue.Of(field)),
        };
    }
}
