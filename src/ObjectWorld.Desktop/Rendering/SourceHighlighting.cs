using System.Xml;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>The syntax highlighting of each Source editor language (Spec 22 §4).</summary>
public static class SourceHighlighting
{
    private static readonly Lazy<IHighlightingDefinition> Yaml = new(() =>
    {
        using var reader = XmlReader.Create(new StringReader(YamlDefinition));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    });

    /// <summary>The highlighting for <paramref name="language"/>; null for plain text.</summary>
    public static IHighlightingDefinition? For(string language) => language switch
    {
        SourceLanguages.CSharp => Named("C#"),
        SourceLanguages.Sql => Named("TSQL"),
        SourceLanguages.Json => Named("Json"),
        SourceLanguages.Yaml => Yaml.Value,
        SourceLanguages.Xml => Named("XML"),
        SourceLanguages.Html => Named("HTML"),
        SourceLanguages.Css => Named("CSS"),
        SourceLanguages.JavaScript => Named("JavaScript"),
        SourceLanguages.PowerShell => Named("PowerShell"),
        SourceLanguages.Python => Named("Python"),
        SourceLanguages.Markdown => Named("MarkDown"),
        _ => null,
    };

    private static IHighlightingDefinition? Named(string name) => HighlightingManager.Instance.GetDefinition(name);

    // Keys, comments, quoted strings, plain true/false/null and numbers, anchors and document marks.
    // Rules ignore whitespace in their patterns, so '#' is escaped.
    private const string YamlDefinition = """
        <SyntaxDefinition name="YAML" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#008000" />
          <Color name="Key" foreground="#0451A5" />
          <Color name="String" foreground="#A31515" />
          <Color name="Literal" foreground="#0000FF" />
          <Color name="Number" foreground="#098658" />
          <Color name="Mark" foreground="#795E26" />
          <RuleSet>
            <Span color="Comment" begin="(?&lt;=^|\s)\#" />
            <Rule color="Mark">^(---|\.\.\.)(?=\s|$)</Rule>
            <Rule color="Key">^\s*(-\s+)*[^\s\#:'"\-\[\{][^:\#]*(?=:(\s|$))</Rule>
            <Span color="String" begin="(?&lt;=(^|[:\-\[\{,])\s*)&quot;" end="&quot;">
              <RuleSet>
                <Span begin="\\" end="." />
              </RuleSet>
            </Span>
            <Span color="String" begin="(?&lt;=(^|[:\-\[\{,])\s*)'" end="'" />
            <Rule color="Literal">(?&lt;=[:\-\[,]\s+)(true|false|null|yes|no|~)(?=\s*($|\#|,|\]))</Rule>
            <Rule color="Number">(?&lt;=[:\-\[,]\s+)-?\d+(\.\d+)?(?=\s*($|\#|,|\]))</Rule>
            <Rule color="Mark">(?&lt;=[:\-\[,]\s+)[&amp;*][\w\-]+</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;
}
