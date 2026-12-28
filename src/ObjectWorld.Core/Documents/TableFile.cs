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

    /// <summary>Null, with the reason, when the file isn't a whole table this version understands: it must then not be edited.</summary>
    public static DocumentTable? Read(byte[] bytes, out string? error)
    {
        try
        {
            using var json = JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0));
            var root = json.RootElement;
            if (root.GetProperty("format").GetString() != Format)
                throw new FormatException("it isn't an ObjectWorld table");
            if (root.GetProperty("version").GetInt32() > Version)
                throw new FormatException("it was made by a newer version of ObjectWorld");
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
