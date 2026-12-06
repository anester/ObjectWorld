using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Files;

/// <summary>
/// A file's contents as a table (spec 7 §7): CSV (RFC 4180, written here rather than adding a
/// package), JSON (the HTTP extension's rules, copied so the two extensions stay independent) and
/// plain text as one <c>line</c> column. Every table stops at <see cref="MaxRows"/> and says so.
/// </summary>
public static partial class FileTables
{
    public const int MaxRows = 100_000;

    /// <summary>"auto" picks csv for .csv/.tsv, json for .json, and text otherwise.</summary>
    public static string ResolveFormat(string format, string path) => format != "auto" ? format
        : Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".csv" or ".tsv" => "csv",
            ".json" => "json",
            _ => "text",
        };

    public static DataResult ToTable(string text, string format, string delimiter, bool hasHeader, DateTimeOffset at, int maxRows = MaxRows) => format switch
    {
        "csv" => Csv(text, ResolveDelimiter(delimiter, text), hasHeader, at, maxRows),
        "json" => Json(text, at, maxRows),
        _ => Text(text, at, maxRows),
    };

    // ---- CSV ----

    /// <summary>The <c>delimiter</c> property: "auto", "tab" (or \t), or a single character.</summary>
    public static string? ValidateDelimiter(WorldValue value) =>
        value is StringValue { Value: "auto" or "tab" or "\\t" } or StringValue { Value.Length: 1 } ? null : "Use auto, tab or a single character such as , or ;.";

    public static char ResolveDelimiter(string setting, string text) => setting switch
    {
        "auto" => Sniff(text),
        "tab" or "\\t" => '\t',
        { Length: 1 } => setting[0],
        _ => ',',
    };

    /// <summary>The most frequent of comma, semicolon and tab on the first line (outside quotes); comma on a tie.</summary>
    public static char Sniff(string text)
    {
        int comma = 0, semicolon = 0, tab = 0;
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"')
                quoted = !quoted;
            else if (!quoted && c is '\r' or '\n')
                break;
            else if (!quoted)
            {
                if (c == ',') comma++;
                else if (c == ';') semicolon++;
                else if (c == '\t') tab++;
            }
        }
        return semicolon > comma && semicolon >= tab ? ';' : tab > comma && tab > semicolon ? '\t' : ',';
    }

    /// <summary>
    /// Splits CSV into records: quoted fields may hold the delimiter, line breaks and doubled quotes.
    /// Records end at CRLF, LF or CR; a final line break and blank lines add no records.
    /// Stops after <paramref name="maxRecords"/> and reports whether more followed.
    /// </summary>
    public static List<List<string>> ParseCsv(string text, char delimiter, int maxRecords, out bool truncated)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var fieldWasQuoted = false;
        truncated = false;

        bool EndRecord()
        {
            record.Add(field.ToString());
            field.Clear();
            var blank = record.Count == 1 && record[0].Length == 0 && !fieldWasQuoted;
            fieldWasQuoted = false;
            if (!blank)
            {
                if (records.Count >= maxRecords)
                    return false;
                records.Add(record);
            }
            record = [];
            return true;
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                    quoted = false;
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
                fieldWasQuoted = true;
            }
            else if (c == delimiter)
            {
                record.Add(field.ToString());
                field.Clear();
                fieldWasQuoted = false;
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                if (!EndRecord())
                {
                    truncated = true;
                    return records;
                }
            }
            else
                field.Append(c);
        }
        if (field.Length > 0 || record.Count > 0 || fieldWasQuoted)
        {
            if (!EndRecord())
                truncated = true;
        }
        return records;
    }

    public static DataResult Csv(string text, char delimiter, bool hasHeader, DateTimeOffset at, int maxRows = MaxRows)
    {
        var records = ParseCsv(text, delimiter, maxRows + (hasHeader ? 1 : 0), out var truncated);
        var header = hasHeader && records.Count > 0 ? records[0] : [];
        var rows = hasHeader && records.Count > 0 ? records.Skip(1).ToList() : records;
        var width = Math.Min(DataResult.MaxColumns, Math.Max(header.Count, rows.Count == 0 ? 0 : rows.Max(r => r.Count)));

        var names = new List<string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var c = 0; c < width; c++)
        {
            var name = c < header.Count && header[c].Trim().Length > 0 ? header[c].Trim() : $"column{c + 1}";
            var unique = name;
            for (var n = 2; !used.Add(unique); n++)
                unique = $"{name}_{n}";
            names.Add(unique);
        }

        var kinds = Enumerable.Range(0, width).Select(c => Infer(rows.Select(r => c < r.Count ? r[c] : ""))).ToList();
        var builder = new DataResultBuilder(names.Select((n, c) => new DataColumn(n, kinds[c])), Math.Max(1, rows.Count));
        foreach (var row in rows)
            builder.AddRow([.. Enumerable.Range(0, width).Select(c => Convert(c < row.Count ? row[c] : "", kinds[c]))]);
        return builder.Build(at, truncated);
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:?\d{2})?)?$")]
    private static partial Regex IsoDate();

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryDate(string s, out DateTimeOffset value)
    {
        value = default;
        return IsoDate().IsMatch(s) &&
            DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    }

    /// <summary>Double if every non-empty value is a number, DateTime if every one is an ISO date, else String.</summary>
    public static ValueKind Infer(IEnumerable<string> values)
    {
        var present = values.Where(v => v.Length > 0).ToList();
        if (present.Count == 0)
            return ValueKind.String;
        if (present.All(v => TryNumber(v.Trim(), out _)))
            return ValueKind.Double;
        if (present.All(v => TryDate(v.Trim(), out _)))
            return ValueKind.DateTime;
        return ValueKind.String;
    }

    private static WorldValue Convert(string text, ValueKind kind)
    {
        if (text.Length == 0)
            return WorldValue.Null;
        return kind switch
        {
            ValueKind.Double when TryNumber(text.Trim(), out var d) => WorldValue.Of(d),
            ValueKind.DateTime when TryDate(text.Trim(), out var at) => WorldValue.Of(at),
            _ => WorldValue.Of(text),
        };
    }

    // ---- JSON ----

    /// <summary>An array of objects becomes rows (nested values as JSON text); an object or a scalar is one row.</summary>
    public static DataResult Json(string text, DateTimeOffset at, int maxRows = MaxRows)
    {
        using var document = JsonDocument.Parse(text.Length == 0 ? "null" : text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var element = document.RootElement;
        if (element.ValueKind == JsonValueKind.Array)
        {
            var count = element.GetArrayLength();
            if (count > 0 && element.EnumerateArray().All(e => e.ValueKind == JsonValueKind.Object))
            {
                var result = DataResult.FromRows(element.EnumerateArray().Take(maxRows).Select(Row), at, maxRows);
                return count > maxRows ? Rebuild(result, at, truncated: true) : result;
            }
            var values = new DataResultBuilder([new("value", ValueKind.Null)], maxRows);
            foreach (var item in element.EnumerateArray())
            {
                if (!values.AddRow(Cell(item)))
                    return values.Build(at, truncated: true);
            }
            return values.Build(at);
        }
        if (element.ValueKind == JsonValueKind.Object)
            return DataResult.FromRows([Row(element)], at, maxRows);
        var single = new DataResultBuilder([new("value", ValueKind.Null)], 1);
        single.AddRow(Cell(element));
        return single.Build(at);
    }

    private static DataResult Rebuild(DataResult result, DateTimeOffset at, bool truncated)
    {
        var builder = new DataResultBuilder(result.Columns, Math.Max(1, result.RowCount));
        for (var r = 0; r < result.RowCount; r++)
            builder.AddRow([.. result.GetRow(r)]);
        return builder.Build(at, truncated);
    }

    private static IReadOnlyDictionary<string, WorldValue> Row(JsonElement obj)
    {
        var row = new Dictionary<string, WorldValue>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
            row[property.Name.Length == 0 ? "_" : property.Name] = Cell(property.Value);
        return row;
    }

    private static WorldValue Cell(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object or JsonValueKind.Array => WorldValue.Of(element.GetRawText()),
        JsonValueKind.String => WorldValue.Of(element.GetString()),
        JsonValueKind.Number => element.TryGetInt64(out var i) ? WorldValue.Of(i) : WorldValue.Of(element.GetDouble()),
        JsonValueKind.True => WorldValue.Of(true),
        JsonValueKind.False => WorldValue.Of(false),
        _ => WorldValue.Null,
    };

    // ---- text ----

    public static DataResult Text(string text, DateTimeOffset at, int maxRows = MaxRows)
    {
        var builder = new DataResultBuilder([new("line", ValueKind.String)], maxRows);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (!builder.AddRow(WorldValue.Of(line)))
                return builder.Build(at, truncated: true);
        }
        return builder.Build(at);
    }
}
