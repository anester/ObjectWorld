using System.Globalization;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>
/// The <c>Docs</c> global (Spec 34 §4): the world's documents by name. <c>Docs.Get("Notes")</c> is the text (or the table of a
/// table document), <c>Docs.Set("Notes", "text")</c> writes it, <c>Docs.Table("Orders")</c> reads and edits a table.
/// Writes need a trusted world and follow the document limits; every write is an ordinary world edit, so it raises the
/// usual change notice and bound labels follow. Documents are part of the world: an app's scripts see the app's own, never the host's.
/// </summary>
public sealed class ScriptDocs(WorldRuntime? world, Func<bool>? trusted = null)
{
    /// <summary>Docs in a place that has none.</summary>
    public static readonly ScriptDocs None = new(null);

    private WorldRuntime Open(bool write)
    {
        if (world is null)
            throw new InvalidOperationException("Documents aren't available here.");
        if (write && trusted is not null && !trusted())
            throw new InvalidOperationException("Documents can only be changed by scripts in a trusted world.");
        return world;
    }

    private ObjectSnapshot Find(string name, bool write = false)
    {
        var matches = Open(write).CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == TypeKeys.Document && o.Name == name).Take(2).ToList();
        return matches.Count switch
        {
            0 => throw new WorldException($"There is no document named '{name}'."),
            1 => matches[0],
            _ => throw new WorldException($"More than one document is named '{name}'."),
        };
    }

    /// <summary>The text of a text, markdown, HTML or XML document, or the table of a table document.</summary>
    public object Get(string name)
    {
        var doc = Find(name);
        return doc.GetProperty("kind").AsString() == DocumentKinds.Table ? new DocTable(this, name) : doc.GetProperty("content").AsString();
    }

    /// <summary>True when there is a document with this name.</summary>
    public bool Exists(string name) => Open(false).CaptureSnapshot().Objects.Values.Any(o => o.TypeKey == TypeKeys.Document && o.Name == name);

    /// <summary>Replaces the text of a text-kind document. Refused over 2 MB, or 20 MB for the world's documents; nothing is changed then.</summary>
    public void Set(string name, string text)
    {
        var doc = Find(name, write: true);
        if (doc.GetProperty("kind").AsString() == DocumentKinds.Table)
            throw new WorldException($"'{name}' is a table: use Docs.Table(\"{name}\") to change its rows.");
        Write(doc.Id, new Dictionary<string, WorldValue> { ["content"] = WorldValue.Of(Limit(text ?? "")) });
    }

    /// <summary>A table document's rows: <c>Docs.Table("Orders").Add(new { name = "x", qty = 2 })</c>.</summary>
    public DocTable Table(string name)
    {
        var doc = Find(name);
        return doc.GetProperty("kind").AsString() == DocumentKinds.Table ? new DocTable(this, name) : throw new WorldException($"'{name}' isn't a table document.");
    }

    private static string Limit(string text) =>
        text.Length > DocumentLimits.MaxDocumentChars ? throw new WorldException(DocumentLimits.DocumentTooLarge(text.Length)) : text;

    private void Write(ObjectId id, Dictionary<string, WorldValue> values)
    {
        var result = Open(true).Invoke(new SetPropertiesCommand(id, values));
        if (!result.Succeeded)
            throw new WorldException(result.Error ?? "The document could not be changed.");
    }

    internal DocumentTable Load(string name, out ObjectId id)
    {
        var doc = Find(name);
        id = doc.Id;
        return DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out _);
    }

    internal void Save(string name, DocumentTable table)
    {
        var doc = Find(name, write: true);
        if (table.Validate() is { } problem)
            throw new WorldException(problem);
        var content = table.ContentText();
        Write(doc.Id, new Dictionary<string, WorldValue> { ["content"] = WorldValue.Of(Limit(content)) });
    }

    /// <summary>A table document's rows, typed by their columns (numbers, true/false, dates, text).</summary>
    public sealed class DocTable
    {
        private readonly ScriptDocs _docs;
        private readonly string _name;

        internal DocTable(ScriptDocs docs, string name)
        {
            _docs = docs;
            _name = name;
        }

        public IReadOnlyList<string> Columns => [.. _docs.Load(_name, out _).Columns.Select(c => c.Name)];

        /// <summary>Every row as column name → value.</summary>
        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows => Select(null);

        public int Count => _docs.Load(_name, out _).Rows.Count;

        /// <summary>The rows whose fields equal every field of <paramref name="where"/>.</summary>
        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Find(object where) => Select(ScriptStateRecords.Fields(where));

        private List<IReadOnlyDictionary<string, object?>> Select(Dictionary<string, object?>? where)
        {
            var table = _docs.Load(_name, out _);
            var rows = where is null ? Enumerable.Range(0, table.Rows.Count) : table.Find(where);
            return [.. rows.Select(r => Row(table, r))];
        }

        internal static IReadOnlyDictionary<string, object?> Row(DocumentTable table, int row) =>
            table.Columns.Select((c, i) => (c.Name, Value: Typed(c, table.Rows[row][i]))).ToDictionary(p => p.Name, p => p.Value);

        private static object? Typed(DocumentColumn column, string? text)
        {
            if (string.IsNullOrEmpty(text))
                return null;
            return column.Type switch
            {
                DocumentColumnType.Number when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) => n,
                DocumentColumnType.Bool => text == "true",
                DocumentColumnType.Date when DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
                _ => text,
            };
        }

        /// <summary>Adds a row (<c>new { name = "x" }</c> or a dictionary); a value that doesn't fit its column is refused.</summary>
        public void Add(object row)
        {
            var table = _docs.Load(_name, out _);
            if (table.Add(ScriptStateRecords.Fields(row)) is { } problem)
                throw new WorldException(problem);
            _docs.Save(_name, table);
        }

        /// <summary>Sets fields of the rows matching <paramref name="where"/>; returns how many changed.</summary>
        public int Update(object where, object values)
        {
            var table = _docs.Load(_name, out _);
            var set = ScriptStateRecords.Fields(values);
            var matches = table.Find(ScriptStateRecords.Fields(where)).ToList();
            foreach (var (name, value) in set)
            {
                var index = table.IndexOf(name);
                if (index < 0)
                    throw new WorldException($"There is no column '{name}'.");
                if (table.Columns[index].Check(DocumentTable.Text(value)) is { } problem)
                    throw new WorldException($"{name}: {problem}");
                foreach (var row in matches)
                    table.Rows[row][index] = DocumentTable.Text(value);
            }
            if (matches.Count > 0)
                _docs.Save(_name, table);
            return matches.Count;
        }

        /// <summary>Removes the rows matching <paramref name="where"/>; returns how many.</summary>
        public int Remove(object where)
        {
            var table = _docs.Load(_name, out _);
            var matches = table.Find(ScriptStateRecords.Fields(where)).ToList();
            foreach (var row in matches.OrderByDescending(r => r))
                table.Rows.RemoveAt(row);
            if (matches.Count > 0)
                _docs.Save(_name, table);
            return matches.Count;
        }
    }
}

/// <summary>Turns a record (an anonymous object or a dictionary) into fields, as State tables do.</summary>
internal static class ScriptStateRecords
{
    public static Dictionary<string, object?> Fields(object? record) => StateTable.Fields(record);
}
