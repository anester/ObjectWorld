using System.Text;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Documents;

/// <summary>How a Document is kept in a file (Spec 41 §10): a text kind as a text file, a table as an <c>.owtable</c>.</summary>
public static class DocumentFiles
{
    private const string Kind = "kind";
    private const string Content = "content";
    private const string Columns = "columns";

    /// <summary>Room for a document at its limit, written as a table with every cell in quotes.</summary>
    private const long MaxBytes = 32L * 1024 * 1024;

    /// <summary>The file types a Document can link to, for choosing one: every text type and the table.</summary>
    public static readonly IReadOnlyList<string> FileTypes =
    [
        Schema.SourceLanguages.Text, Schema.SourceLanguages.Markdown, Schema.SourceLanguages.Html, Schema.SourceLanguages.Xml, Schema.SourceLanguages.Json,
        Schema.SourceLanguages.Yaml, Schema.SourceLanguages.CSharp, Schema.SourceLanguages.Sql, Schema.SourceLanguages.PowerShell, Schema.SourceLanguages.Css,
        Schema.SourceLanguages.JavaScript, "csv", "shell", TableFile.TypeId,
    ];

    public static readonly LinkedFileDefinition Link = new()
    {
        Folder = "Documents",
        Keys = [Kind, Content, Columns, Schema.PropertyKeys.ReadOnly],
        ReadOnlyKey = Schema.PropertyKeys.ReadOnly,
        MaxBytes = MaxBytes,
        NameFor = (p, entry) => entry is not null && KindOf(entry) == p[Kind].AsString() ? null : p[Kind].AsString() switch
        {
            DocumentKinds.Markdown => ("md", DocumentKinds.Markdown),
            DocumentKinds.Html => ("html", DocumentKinds.Html),
            DocumentKinds.Xml => ("xml", DocumentKinds.Xml),
            DocumentKinds.Table => (TableFile.Extension, TableFile.TypeId),
            _ => ("txt", DocumentKinds.Text),
        },
        Write = Write,
        Read = Read,
        SameContents = Same,
        // A text file has nowhere to put columns; someone may be about to turn it into a table.
        KeptInObject = (key, p) => key == Columns && p[Kind].AsString() != DocumentKinds.Table && p[Columns].AsString().Length > 0,
    };

    /// <summary>The kind a file is shown as: what its type says, and plain text for the other text types.</summary>
    public static string KindOf(FileEntry entry) => entry.TypeId switch
    {
        DocumentKinds.Markdown or DocumentKinds.Html or DocumentKinds.Xml => entry.TypeId,
        TableFile.TypeId => DocumentKinds.Table,
        null => WorldPath.ExtensionOf(entry.Name) switch
        {
            "md" => DocumentKinds.Markdown,
            "html" => DocumentKinds.Html,
            "xml" => DocumentKinds.Xml,
            TableFile.Extension => DocumentKinds.Table,
            _ => DocumentKinds.Text,
        },
        _ => DocumentKinds.Text,
    };

    private static byte[] Write(IReadOnlyDictionary<string, WorldValue> properties, byte[]? current)
    {
        var content = properties[Content].AsString();
        if (properties[Kind].AsString() == DocumentKinds.Table)
            return TableFile.Write(properties[Columns].AsString(), content);
        if (content.Contains('\0'))
            throw new WorldFileException("A document can't contain the character 0. Nothing was changed.");
        // An edit keeps the file's encoding; a text that starts with the mark itself needs one before it to come back whole.
        var format = current is not null && TextFormat.TryRead(current, out _, out var known) ? known : TextFormat.Utf8;
        if (content.StartsWith('\uFEFF') && !format.HasBom)
            format = TextFormat.Utf8Bom;
        try
        {
            return format.GetBytes(content);
        }
        catch (EncoderFallbackException)
        {
            throw new WorldFileException("The text has a character that can't be stored. Nothing was changed.");
        }
    }

    private static IReadOnlyDictionary<string, WorldValue> Read(FileEntry entry, byte[] bytes)
    {
        var kind = KindOf(entry);
        if (kind == DocumentKinds.Table)
        {
            var (columns, rows) = TableFile.ReadSource(bytes, out var error) ?? throw new WorldFileException($"'{entry.Name}': {error}");
            return new Dictionary<string, WorldValue> { [Kind] = WorldValue.Of(kind), [Columns] = WorldValue.Of(columns), [Content] = WorldValue.Of(rows) };
        }
        if (!TextFormat.TryRead(bytes, out var text, out _))
            throw new WorldFileException($"'{entry.Name}' isn't text in UTF-8 or UTF-16, so a document can't show it. The file is unchanged.");
        return new Dictionary<string, WorldValue> { [Kind] = WorldValue.Of(kind), [Content] = WorldValue.Of(text) };
    }

    /// <summary>A table's CSV may be written another way, as long as every cell is the same.</summary>
    private static bool Same(IReadOnlyDictionary<string, WorldValue> a, IReadOnlyDictionary<string, WorldValue> b)
    {
        if (a[Kind].AsString() != DocumentKinds.Table || !a[Kind].Equals(b[Kind]) || !a[Schema.PropertyKeys.ReadOnly].Equals(b[Schema.PropertyKeys.ReadOnly]))
            return false;
        var (first, second) = (DocumentTable.Parse(a[Columns].AsString(), a[Content].AsString(), out var error), DocumentTable.Parse(b[Columns].AsString(), b[Content].AsString(), out var other));
        return error == other && first.ColumnsText() == second.ColumnsText() && first.Rows.Count == second.Rows.Count &&
            first.Rows.Zip(second.Rows).All(r => r.First.SequenceEqual(r.Second));
    }
}
