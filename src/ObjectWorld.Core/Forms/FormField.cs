using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Documents;

namespace ObjectWorld.Core.Forms;

public static class FormFieldTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Bool = "bool";
    public const string Date = "date";
    public const string Choice = "choice";
    public const string Note = "note";

    public static readonly string[] All = [Text, Number, Bool, Date, Choice, Note];
}

/// <summary>One field of a Form (Spec 35 §1). Values are text: numbers use a dot, dates are yyyy-MM-dd, booleans true/false.</summary>
public sealed record FormField
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "";
    public string Type { get; init; } = FormFieldTypes.Text;
    public bool Required { get; init; }
    public string Default { get; init; } = "";
    public string Help { get; init; } = "";
    /// <summary>Text: a regular expression the whole value must match.</summary>
    public string Pattern { get; init; } = "";
    public int MaxLength { get; init; }
    public bool Multiline { get; init; }
    /// <summary>Shown as dots, never stored in the world, a table or the Activity log; reaches a behavior only.</summary>
    public bool Secret { get; init; }
    /// <summary>Number or date limits (dates as yyyy-MM-dd); empty for none.</summary>
    public string Min { get; init; } = "";
    public string Max { get; init; } = "";
    public double Step { get; init; }
    /// <summary>Choice: the allowed values, separated by |.</summary>
    public string Choices { get; init; } = "";

    public string Title => Label.Length > 0 ? Label : Name;

    public IReadOnlyList<string> ChoiceList => [.. Choices.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>The words for what's wrong with <paramref name="value"/>, or null. Empty is fine unless the field is required.</summary>
    public string? Check(string? value)
    {
        if (Type == FormFieldTypes.Note)
            return null;
        value ??= "";
        if (value.Length == 0)
            return Required && Type != FormFieldTypes.Bool ? $"{Title} is required." : null;
        switch (Type)
        {
            case FormFieldTypes.Number:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n))
                    return $"{Title}: enter a number (use a dot for decimals).";
                var min = Limit(Min);
                var max = Limit(Max);
                if (min is { } lo && max is { } hi && (n < lo || n > hi))
                    return $"{Title}: enter a number between {Show(lo)} and {Show(hi)}.";
                if (min is { } l && n < l)
                    return $"{Title}: enter a number of at least {Show(l)}.";
                if (max is { } h && n > h)
                    return $"{Title}: enter a number of at most {Show(h)}.";
                if (Step > 0 && min is { } origin && Math.Abs((n - origin) / Step - Math.Round((n - origin) / Step)) > 1e-9)
                    return $"{Title}: enter a number in steps of {Show(Step)} from {Show(origin)}.";
                return null;
            case FormFieldTypes.Bool:
                return value is "true" or "false" ? null : $"{Title}: choose yes or no.";
            case FormFieldTypes.Date:
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    return $"{Title}: enter a date like 2026-01-31.";
                if (Date(Min) is { } from && d < from)
                    return $"{Title}: enter a date on or after {Min}.";
                if (Date(Max) is { } to && d > to)
                    return $"{Title}: enter a date on or before {Max}.";
                return null;
            case FormFieldTypes.Choice:
                return ChoiceList.Contains(value, StringComparer.Ordinal) ? null : $"{Title}: choose one of {string.Join(", ", ChoiceList)}.";
            default:
                if (MaxLength > 0 && value.Length > MaxLength)
                    return $"{Title}: use at most {MaxLength} characters (it has {value.Length}).";
                if (Pattern.Length > 0)
                {
                    try
                    {
                        if (!Regex.IsMatch(value, $"^(?:{Pattern})$", RegexOptions.None, TimeSpan.FromMilliseconds(200)))
                            return $"{Title}: doesn't match the expected form ({Pattern}).";
                    }
                    catch (RegexParseException)
                    {
                        return $"{Title}: its pattern isn't a valid regular expression.";
                    }
                    catch (RegexMatchTimeoutException)
                    {
                        return $"{Title}: its pattern took too long to check.";
                    }
                }
                return null;
        }
    }

    private static double? Limit(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static DateOnly? Date(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static string Show(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}

/// <summary>The fields of a form, kept as JSON text on the object.</summary>
public static class FormFields
{
    public const int MaxFields = 100;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault,
    };

    public static string Write(IEnumerable<FormField> fields) => JsonSerializer.Serialize(fields, Options);

    /// <summary>The fields in <paramref name="json"/>; a problem (bad JSON, duplicate or bad names, a wrong type) is returned as the error.</summary>
    public static List<FormField> Parse(string? json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
            return [];
        List<FormField>? fields;
        try
        {
            fields = JsonSerializer.Deserialize<List<FormField>>(json, Options);
        }
        catch (JsonException ex)
        {
            error = $"The fields aren't valid JSON: {ex.Message}";
            return [];
        }
        fields ??= [];
        error = Problem(fields);
        return error is null ? fields : [];
    }

    public static string? Problem(IReadOnlyList<FormField> fields)
    {
        if (fields.Count > MaxFields)
            return $"A form can have at most {MaxFields} fields.";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            if (f.Name.Length == 0 || !f.Name.All(c => char.IsLetterOrDigit(c) || c == '_') || char.IsDigit(f.Name[0]))
                return $"'{f.Name}' isn't a field name (letters, digits and underscores, not starting with a digit).";
            if (!seen.Add(f.Name))
                return $"There are two fields named {f.Name}.";
            if (!FormFieldTypes.All.Contains(f.Type))
                return $"Field {f.Name} has the type '{f.Type}'; use {string.Join(", ", FormFieldTypes.All)}.";
            if (f.Type == FormFieldTypes.Choice && f.ChoiceList.Count == 0)
                return $"Field {f.Name} is a choice but lists no values.";
        }
        return null;
    }

    /// <summary>The fields that have no column of the same name in <paramref name="table"/> (notes and secrets don't go in a table).</summary>
    public static IEnumerable<string> NotInTable(IEnumerable<FormField> fields, DocumentTable table) =>
        fields.Where(f => f.Type != FormFieldTypes.Note && !f.Secret && table.IndexOf(f.Name) < 0).Select(f => f.Name);

    /// <summary>
    /// Writes the values into the table: <c>append</c> adds a row, <c>update</c> changes the row whose
    /// <paramref name="key"/> column equals <paramref name="keyValue"/> (or adds one when <paramref name="upsert"/>).
    /// Returns the reason it can't, or null. The table is only changed on success.
    /// </summary>
    public static string? Submit(DocumentTable table, IReadOnlyList<FormField> fields, IReadOnlyDictionary<string, string?> values,
        string mode, string key, string? keyValue, bool upsert)
    {
        var missing = NotInTable(fields, table).ToList();
        if (missing.Count > 0)
            return $"The table has no column for: {string.Join(", ", missing)}.";
        var cells = new string?[table.Columns.Count];
        foreach (var f in fields.Where(f => f.Type != FormFieldTypes.Note && !f.Secret))
        {
            var column = table.IndexOf(f.Name);
            var text = values.TryGetValue(f.Name, out var v) && !string.IsNullOrEmpty(v) ? v : null;
            if (table.Columns[column].Check(text) is { } problem)
                return $"{f.Title}: {problem}";
            cells[column] = text;
        }
        if (mode == "update")
        {
            var keyColumn = table.IndexOf(key);
            if (keyColumn < 0)
                return $"The table has no key column named '{key}'.";
            var row = keyValue is null ? -1 : table.Rows.FindIndex(r => string.Equals(r[keyColumn], keyValue, StringComparison.Ordinal));
            if (row >= 0)
            {
                // Columns the form doesn't have keep their values.
                for (var c = 0; c < cells.Length; c++)
                {
                    if (fields.Any(f => f.Name == table.Columns[c].Name && f.Type != FormFieldTypes.Note && !f.Secret))
                        table.Rows[row][c] = cells[c];
                }
                return null;
            }
            if (!upsert)
                return $"No row has {key} = {keyValue}.";
        }
        if (table.Rows.Count >= DocumentLimits.MaxRows)
            return $"A table can have at most {DocumentLimits.MaxRows} rows.";
        table.Rows.Add(cells);
        return null;
    }
}
