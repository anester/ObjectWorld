using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>The file types that need no extension (Spec 41 §7). A text type's ID is also its highlighting language.</summary>
public static class BuiltInFileTypes
{
    public const string CsvId = "csv";
    public const string ShellId = "shell";
    public const string ImageId = "image";

    /// <summary>The types the text editor opens.</summary>
    public static readonly IReadOnlyList<FileTypeDefinition> Text =
    [
        Of(SourceLanguages.Text, "Text", "", "txt", "log", "ini"),
        Of(SourceLanguages.Markdown, "Markdown", "", "md"),
        Of(SourceLanguages.Html, "Web page", "<!DOCTYPE html>\n<html>\n<body>\n\n</body>\n</html>\n", "html"),
        Of(SourceLanguages.Xml, "XML", "", "xml"),
        Of(SourceLanguages.Json, "JSON", "{\n}\n", "json"),
        Of(SourceLanguages.Yaml, "YAML", "", "yaml", "yml"),
        Of(CsvId, "CSV", "", "csv"),
        Of(SourceLanguages.CSharp, "C# code", "", "cs"),
        Of(SourceLanguages.Sql, "SQL", "", "sql"),
        Of(SourceLanguages.PowerShell, "PowerShell script", "", "ps1"),
        Of(ShellId, "Shell script", "", "sh"),
        Of(SourceLanguages.Css, "Style sheet", "", "css"),
        Of(SourceLanguages.JavaScript, "JavaScript", "", "js"),
    ];

    public static IEnumerable<FileTypeDefinition> All =>
    [
        .. Text,
        new(TableFile.TypeId, "Table", [TableFile.Extension])
        {
            Template = () => TableFile.Write(DocumentTable.Create([new DocumentColumn("column1", DocumentColumnType.Text, DocumentColumn.NoChoices)])),
        },
        new(ImageId, "Picture", ["png", "jpg", "jpeg", "gif", "bmp", "webp"]),
    ];

    private static FileTypeDefinition Of(string id, string name, string template, params string[] extensions) =>
        new(id, name, extensions) { Template = () => TextFormat.Utf8.GetBytes(template) };
}
