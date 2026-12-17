using System.Globalization;
using System.Text;

namespace ObjectWorld.Core.Documents;

/// <summary>The kinds of document (Spec 34 §1).</summary>
public static class DocumentKinds
{
    public const string Text = "text";
    public const string Markdown = "markdown";
    public const string Html = "html";
    public const string Xml = "xml";
    public const string Table = "table";

    public static readonly string[] All = [Text, Markdown, Html, Xml, Table];

    public static bool IsText(string kind) => kind != Table;
}

/// <summary>The limits of documents (Spec 34 §1). Past one, an edit is refused with a message and nothing is cut.</summary>
public static class DocumentLimits
{
    /// <summary>The most one document's content may take, in characters.</summary>
    public const int MaxDocumentChars = 2 * 1024 * 1024;

    /// <summary>The most all of a world's documents may take together, in characters.</summary>
    public const int MaxWorldChars = 20 * 1024 * 1024;

    public const int MaxRows = 50_000;
    public const int MaxColumns = 100;

    public static string DocumentTooLarge(int chars) =>
        $"A document can be at most 2 MB; this one would be {chars / (1024.0 * 1024):0.#} MB. Nothing was changed.";

    public static string WorldTooLarge() =>
        "A world's documents can take at most 20 MB together. Nothing was changed; shorten or remove a document first.";
}

public enum DocumentColumnType
{
    Text,
    Number,
    Bool,
    Date,
    Choice,
}

/// <summary>A table document's column: a name, a type and, for a choice, its list.</summary>
public sealed record DocumentColumn(string Name, DocumentColumnType Type, IReadOnlyList<string> Choices)
{
    public static readonly IReadOnlyList<string> NoChoices = [];

    /// <summary>The column as one line of the <c>columns</c> property: <c>name:type</c>, or <c>name:choice:a|b|c</c>.</summary>
    public string ToSpec() => Type == DocumentColumnType.Choice
        ? $"{Name}:choice:{string.Join('|', Choices)}"
        : $"{Name}:{Type.ToString().ToLowerInvariant()}";

    /// <summary>Why <paramref name="text"/> doesn't fit this column, or null. Empty always fits (a missing value).</summary>
    public string? Check(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        switch (Type)
        {
            case DocumentColumnType.Number:
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
                    ? null : $"'{text}' isn't a number (use a dot for decimals).";
            case DocumentColumnType.Bool:
                return text is "true" or "false" ? null : $"'{text}' isn't true or false.";
            case DocumentColumnType.Date:
                return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                    ? null : $"'{text}' isn't a date (write it as 2026-01-31).";
            case DocumentColumnType.Choice:
                return Choices.Contains(text, StringComparer.Ordinal) ? null : $"'{text}' isn't one of: {string.Join(", ", Choices)}.";
            default:
                return null;
        }
    }
}

/// <summary>
/// A table document in memory (Spec 34 §3): typed columns and rows of text cells. Stored in a document as the
/// <c>columns</c> spec (one line per column) and the rows as CSV in <c>content</c>, so it round-trips exactly.
/// </summary>
public sealed class DocumentTable
{
    private DocumentTable(List<DocumentColumn> columns, List<string?[]> rows)
    {
        Columns = columns;
        Rows = rows;
    }

    public List<DocumentColumn> Columns { get; }

    /// <summary>Each row has one cell per column; a missing value is null.</summary>
    public List<string?[]> Rows { get; }

    public static DocumentTable Empty() => new([], []);

    public static DocumentTable Create(IEnumerable<DocumentColumn> columns) => new([.. columns], []);

    /// <summary>The table stored in a document's <c>columns</c> and <c>content</c>; a problem is returned in <paramref name="error"/> and the table is then as far as it could be read.</summary>
    public static DocumentTable Parse(string? columns, string? content, out string? error)
    {
        error = null;
        var specs = new List<DocumentColumn>();
        foreach (var line in (columns ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (ParseColumn(line.Trim('\r', ' ')) is { } column)
                specs.Add(column);
            else
                error ??= $"A column line isn't understood: '{line.Trim()}'.";
        }
        var table = new DocumentTable(specs, []);
        foreach (var record in Csv.Parse(content ?? ""))
        {
            var row = new string?[specs.Count];
            for (var i = 0; i < specs.Count; i++)
                row[i] = i < record.Count && record[i].Length > 0 ? record[i] : null;
            table.Rows.Add(row);
        }
        return table;
    }

    private static DocumentColumn? ParseColumn(string line)
    {
        var parts = line.Split(':', 3);
        if (parts.Length < 2 || parts[0].Length == 0 || !Enum.TryParse<DocumentColumnType>(parts[1], ignoreCase: true, out var type))
            return null;
        if (type == DocumentColumnType.Choice)
            return new DocumentColumn(parts[0], type, parts.Length == 3 ? [.. parts[2].Split('|', StringSplitOptions.RemoveEmptyEntries)] : []);
        return new DocumentColumn(parts[0], type, DocumentColumn.NoChoices);
    }

    /// <summary>The <c>columns</c> property text.</summary>
    public string ColumnsText() => string.Join("\n", Columns.Select(c => c.ToSpec()));

    /// <summary>The <c>content</c> property text: the rows as CSV, without a header.</summary>
    public string ContentText() => Csv.Write(Rows.Select(r => (IReadOnlyList<string?>)r));

    public int IndexOf(string column) => Columns.FindIndex(c => string.Equals(c.Name, column, StringComparison.Ordinal));

    /// <summary>Why the table breaks a limit or a rule (names, types, sizes), or null.</summary>
    public string? Validate()
    {
        if (Columns.Count > DocumentLimits.MaxColumns)
            return $"A table can have at most {DocumentLimits.MaxColumns} columns.";
        if (Rows.Count > DocumentLimits.MaxRows)
            return $"A table can have at most {DocumentLimits.MaxRows} rows.";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in Columns)
        {
            if (column.Name.Length == 0 || column.Name.Any(c => c is ':' or '\n' or '\r' or '|'))
                return $"'{column.Name}' can't be a column name (no colons, bars or line breaks).";
            if (!names.Add(column.Name))
                return $"There are two columns named '{column.Name}'.";
        }
        for (var r = 0; r < Rows.Count; r++)
        {
            for (var c = 0; c < Columns.Count; c++)
            {
                if (Columns[c].Check(Rows[r][c]) is { } problem)
                    return $"Row {r + 1}, {Columns[c].Name}: {problem}";
            }
        }
        return null;
    }

    /// <summary>Adds a row from named values (missing ones stay empty). Returns why it was refused, or null.</summary>
    public string? Add(IReadOnlyDictionary<string, object?> values)
    {
        if (Rows.Count >= DocumentLimits.MaxRows)
            return $"A table can have at most {DocumentLimits.MaxRows} rows.";
        var row = new string?[Columns.Count];
        foreach (var (name, value) in values)
        {
            var index = IndexOf(name);
            if (index < 0)
                return $"There is no column '{name}'.";
            row[index] = Text(value);
            if (Columns[index].Check(row[index]) is { } problem)
                return $"{name}: {problem}";
        }
        Rows.Add(row);
        return null;
    }

    /// <summary>The text a value is stored as: numbers and dates in invariant form, true/false in lower case.</summary>
    public static string? Text(object? value) => value switch
    {
        null => null,
        bool b => b ? "true" : "false",
        string s => s,
        DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };

    /// <summary>The rows whose cells equal every field of <paramref name="where"/> (all rows when it is empty).</summary>
    public IEnumerable<int> Find(IReadOnlyDictionary<string, object?> where)
    {
        var tests = new List<(int Column, string? Value)>();
        foreach (var (name, value) in where)
        {
            var index = IndexOf(name);
            if (index < 0)
                throw new WorldException($"There is no column '{name}'.");
            tests.Add((index, Text(value)));
        }
        for (var r = 0; r < Rows.Count; r++)
        {
            if (tests.All(t => string.Equals(Rows[r][t.Column], t.Value, StringComparison.Ordinal)))
                yield return r;
        }
    }
}

/// <summary>Comma-separated text with "quoted, values", "" for a quote and line breaks inside quotes, as spreadsheets write it.</summary>
public static class Csv
{
    public static List<List<string>> Parse(string text, char delimiter = ',')
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var any = false; // whether the current record has anything yet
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
                any = true;
            }
            else if (c == delimiter)
            {
                record.Add(field.ToString());
                field.Clear();
                any = true;
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                if (any || field.Length > 0)
                {
                    record.Add(field.ToString());
                    records.Add(record);
                }
                record = [];
                field.Clear();
                any = false;
            }
            else
            {
                field.Append(c);
                any = true;
            }
        }
        if (any || field.Length > 0)
        {
            record.Add(field.ToString());
            records.Add(record);
        }
        return records;
    }

    /// <summary>Records as text with <c>\n</c> line ends (the world file's rule, whatever the checkout does); a line break in a value is kept inside quotes.</summary>
    public static string Write(IEnumerable<IReadOnlyList<string?>> records, char delimiter = ',')
    {
        var text = new StringBuilder();
        foreach (var record in records)
        {
            for (var i = 0; i < record.Count; i++)
            {
                if (i > 0)
                    text.Append(delimiter);
                var cell = record[i] ?? "";
                if (record.Count == 1 && cell.Length == 0)
                {
                    text.Append("\"\""); // a lone empty cell must not look like a blank line
                    continue;
                }
                if (cell.IndexOfAny([delimiter, '"', '\n', '\r']) >= 0 || (cell.Length > 0 && cell.Trim() != cell))
                    text.Append('"').Append(cell.Replace("\"", "\"\"")).Append('"');
                else
                    text.Append(cell);
            }
            text.Append('\n');
        }
        return text.ToString();
    }
}
