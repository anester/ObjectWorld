using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ObjectWorld.Core.Documents;

/// <summary>A typed table as a file, <c>.owtable</c> (Spec 41 §7): JSON with the columns and one row a line.</summary>
public static class TableFile
{
    public const string TypeId = "table";
    public const string Extension = "owtable";
    private const string Format = "objectworld.table";
    private const int Version = 1;
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static byte[] Write(DocumentTable table)
    {
        var text = new StringBuilder();
        text.Append($"{{\n\"format\": \"{Format}\",\n\"version\": {Version},\n\"columns\": ");
        text.Append(JsonSerializer.Serialize(table.Columns.Select(c => c.ToSpec()), Options)).Append(",\n\"rows\": [");
        for (var r = 0; r < table.Rows.Count; r++)
            text.Append(r == 0 ? "\n" : ",\n").Append(JsonSerializer.Serialize(table.Rows[r], Options));
        return Encoding.UTF8.GetBytes(text.Append("\n]\n}\n").ToString());
    }

    /// <summary>
    /// The file of a table as a Document holds it (Spec 34). When the rows don't fit the columns, e.g. halfway through a script that sets one
    /// and then the other, the texts are kept as they are under <c>"unfinished"</c>: nothing is dropped, and the table editor leaves the file alone.
    /// </summary>
    public static byte[] Write(string columns, string content)
    {
        var table = DocumentTable.Parse(columns, content, out var error);
        if (error is null && table.Validate() is null && Csv.Parse(content).All(r => r.Count <= table.Columns.Count))
            return Write(table);
        return Encoding.UTF8.GetBytes($"{{\n\"format\": \"{Format}\",\n\"version\": {Version},\n\"unfinished\": " +
            JsonSerializer.Serialize(new Dictionary<string, string> { ["columns"] = columns, ["content"] = content }, Options) + "\n}\n");
    }

    /// <summary>The columns and rows as a Document holds them, also of an unfinished table; null, with the reason, when the file isn't a table.</summary>
    public static (string Columns, string Content)? ReadSource(byte[] bytes, out string? error)
    {
        if (Read(bytes, out error) is { } table)
            return (table.ColumnsText(), table.ContentText());
        try
        {
            using var json = JsonDocument.Parse(WithoutBom(bytes));
            var root = json.RootElement;
            if (root.GetProperty("format").GetString() == Format && root.GetProperty("version").GetInt32() <= Version && root.TryGetProperty("unfinished", out var texts))
            {
                error = null;
                return (texts.GetProperty("columns").GetString() ?? "", texts.GetProperty("content").GetString() ?? "");
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // Read said what is wrong.
        }
        return null;
    }

    private static ReadOnlyMemory<byte> WithoutBom(byte[] bytes) => bytes.AsMemory(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0);

    /// <summary>Null, with the reason, when the file isn't a whole table this version understands: it must then not be edited.</summary>
    public static DocumentTable? Read(byte[] bytes, out string? error)
    {
        try
        {
            using var json = JsonDocument.Parse(WithoutBom(bytes));
            var root = json.RootElement;
            if (root.GetProperty("format").GetString() != Format)
                throw new FormatException("it isn't an ObjectWorld table");
            if (root.GetProperty("version").GetInt32() > Version)
                throw new FormatException("it was made by a newer version of ObjectWorld");
            if (root.TryGetProperty("unfinished", out _))
                throw new FormatException("its rows don't fit its columns; correct them in the Document that uses it");
            var table = DocumentTable.Parse(string.Join("\n", root.GetProperty("columns").EnumerateArray().Select(c => c.GetString())), null, out error);
            if (error is not null)
                throw new FormatException(error);
            foreach (var row in root.GetProperty("rows").EnumerateArray())
            {
                var cells = row.EnumerateArray().Select(c => c.GetString()).ToArray();
                if (cells.Length != table.Columns.Count)
                    throw new FormatException($"row {table.Rows.Count + 1} has {cells.Length} cells for {table.Columns.Count} columns");
                table.Rows.Add(cells);
            }
            error = table.Validate();
            return error is null ? table : throw new FormatException(error);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            error = $"The table can't be read: {ex.Message}";
            return null;
        }
    }
}
