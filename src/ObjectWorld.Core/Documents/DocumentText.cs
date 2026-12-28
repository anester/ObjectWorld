using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ObjectWorld.Core.Documents;

/// <summary>Helpers for the text of documents (Spec 34): XML checks and formatting, the HTML preview, CSV import and a secret warning.</summary>
public static partial class DocumentText
{
    // ---- XML ----

    /// <summary>Why <paramref name="xml"/> isn't well-formed (with the line), or null when it is or is empty.</summary>
    public static string? XmlProblem(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return null;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            while (reader.Read()) { }
            return null;
        }
        catch (XmlException ex)
        {
            return $"Line {ex.LineNumber}: {ex.Message}";
        }
    }

    /// <summary>The XML re-indented with two spaces; throws <see cref="WorldException"/> with the reason when it isn't well-formed.</summary>
    public static string FormatXml(string xml)
    {
        if (XmlProblem(xml) is { } problem)
            throw new WorldException(problem);
        if (string.IsNullOrWhiteSpace(xml))
            return xml;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var document = XDocument.Load(reader);
        var text = new StringBuilder();
        var writer = new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\n", NewLineHandling = NewLineHandling.Replace, OmitXmlDeclaration = document.Declaration is null };
        using (var output = XmlWriter.Create(text, writer))
            document.Save(output);
        return text.ToString();
    }

    // ---- JSON ----

    /// <summary>Why <paramref name="json"/> isn't JSON (with the line), or null when it is or is empty.</summary>
    public static string? JsonProblem(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            using var _ = JsonDocument.Parse(json);
            return null;
        }
        catch (JsonException ex)
        {
            var reason = ex.Message.Split(" LineNumber:")[0];
            return ex.LineNumber is { } line ? $"Line {line + 1}: {reason}" : reason;
        }
    }

    /// <summary>The JSON re-indented with two spaces, numbers and the order of names as they were; throws <see cref="WorldException"/> when it isn't JSON.</summary>
    public static string FormatJson(string json)
    {
        if (JsonProblem(json) is { } problem)
            throw new WorldException(problem);
        if (string.IsNullOrWhiteSpace(json))
            return json;
        using var document = JsonDocument.Parse(json);
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            document.RootElement.WriteTo(writer);
        return Encoding.UTF8.GetString(bytes.ToArray()) + "\n";
    }

    // ---- A secret in a document ----

    [GeneratedRegex(@"(?i)(password|passwd|pwd|secret|api[_-]?key|access[_-]?key|token)\s*[:=]\s*\S{4,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|\bAKIA[0-9A-Z]{16}\b|\bgh[pousr]_[A-Za-z0-9]{30,}\b")]
    private static partial Regex SecretPattern();

    /// <summary>Whether the text looks like it holds a key or a password. Only a warning: documents travel with the world.</summary>
    public static bool LooksLikeASecret(string text) => text.Length > 0 && SecretPattern().IsMatch(text);

    public const string SecretWarning = "This looks like a key or a password. Documents travel with the world: keep secrets in the Secrets store instead.";

    // ---- CSV import ----

    /// <summary>
    /// A table from CSV text: the header row (or <c>column1…</c>) names the columns; a column is a number, true/false or
    /// a date when every value in it is, else text. At most the table limits; more is refused with a reason.
    /// </summary>
    public static DocumentTable ImportCsv(string text, char delimiter, bool hasHeader)
    {
        var records = Csv.Parse(text, delimiter);
        if (records.Count == 0)
            return DocumentTable.Empty();
        var width = Math.Min(records.Max(r => r.Count), DocumentLimits.MaxColumns);
        var names = new List<string>();
        for (var c = 0; c < width; c++)
        {
            var name = hasHeader && c < records[0].Count ? records[0][c].Trim().Replace(':', '-').Replace('|', '-') : "";
            if (name.Length == 0)
                name = $"column{c + 1}";
            var unique = name;
            for (var n = 2; names.Contains(unique, StringComparer.OrdinalIgnoreCase); n++)
                unique = $"{name}{n}";
            names.Add(unique);
        }
        var data = records.Skip(hasHeader ? 1 : 0).ToList();
        if (data.Count > DocumentLimits.MaxRows)
            throw new WorldException($"A table can have at most {DocumentLimits.MaxRows} rows; this file has {data.Count}.");
        var columns = names.Select((n, c) => new DocumentColumn(n, TypeOf(data.Select(r => c < r.Count ? r[c] : "")), DocumentColumn.NoChoices)).ToList();
        var table = DocumentTable.Create(columns);
        foreach (var record in data)
            table.Rows.Add([.. Enumerable.Range(0, width).Select(c => c < record.Count && record[c].Length > 0 ? Normalize(columns[c].Type, record[c]) : null)]);
        return table;
    }

    private static string Normalize(DocumentColumnType type, string text) => type switch
    {
        DocumentColumnType.Number => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture),
        DocumentColumnType.Bool => bool.Parse(text).ToString().ToLowerInvariant(),
        _ => text,
    };

    private static DocumentColumnType TypeOf(IEnumerable<string> values)
    {
        var present = values.Where(v => v.Length > 0).ToList();
        if (present.Count == 0)
            return DocumentColumnType.Text;
        if (present.All(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)))
            return DocumentColumnType.Number;
        if (present.All(v => bool.TryParse(v, out _)))
            return DocumentColumnType.Bool;
        if (present.All(v => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            return DocumentColumnType.Date;
        return DocumentColumnType.Text;
    }

    /// <summary>The table as CSV with a header row.</summary>
    public static string ExportCsv(DocumentTable table, char delimiter = ',') =>
        Csv.Write([table.Columns.Select(c => (string?)c.Name).ToList(), .. table.Rows.Select(r => (IReadOnlyList<string?>)r)], delimiter);

    // ---- The HTML preview ----

    [GeneratedRegex(@"<(script|style|template|iframe|object|embed)\b.*?(</\1\s*>|$)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex DroppedElements();

    [GeneratedRegex(@"<!--.*?(-->|$)", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"<(/?)([a-zA-Z][a-zA-Z0-9]*)((?:\s+[^>]*?)?)\s*(/?)>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"\b(href|alt)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    /// <summary>
    /// The HTML as Markdown for the preview (Spec 34 §2). Nothing in the HTML runs or loads: scripts, styles, frames and
    /// plugins are dropped, images show their alt text, forms do nothing, and only http and https links stay links. Headings,
    /// paragraphs, lists, emphasis, code, quotes, rules and simple tables are kept.
    /// </summary>
    public static string HtmlToMarkdown(string html)
    {
        html = Comments().Replace(DroppedElements().Replace(html, ""), "");
        var output = new StringBuilder();
        var listStack = new Stack<(bool Ordered, int Count)>();
        var pendingHref = new Stack<string?>();
        var inPre = false;
        var tableRows = new List<List<string>>();
        List<string>? row = null;
        var cell = new StringBuilder();
        var inCell = false;
        var headerRow = -1;
        var last = 0;

        void Text(string raw)
        {
            var text = WebUtility.HtmlDecode(raw);
            if (!inPre)
                text = Regex.Replace(text, @"\s+", " ");
            if (inCell)
                cell.Append(text.Replace("|", "\\|"));
            else
                output.Append(text);
        }

        void Block() { if (output.Length > 0 && !output.ToString().EndsWith("\n\n", StringComparison.Ordinal)) output.Append(output.ToString().EndsWith('\n') ? "\n" : "\n\n"); }

        void Emit(string s) { if (inCell) cell.Append(s); else output.Append(s); }

        foreach (Match match in Tag().Matches(html))
        {
            Text(html[last..match.Index]);
            last = match.Index + match.Length;
            var closing = match.Groups[1].Value == "/";
            var name = match.Groups[2].Value.ToLowerInvariant();
            var attrs = match.Groups[3].Value;
            switch (name)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    if (closing) Block(); else { Block(); output.Append(new string('#', name[1] - '0')).Append(' '); }
                    break;
                case "p" or "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "ul" or "ol" when name is "p" or "div" or "section" or "article" or "header" or "footer" or "main" or "nav":
                    Block();
                    break;
                case "ul" or "ol":
                    if (closing) { if (listStack.Count > 0) listStack.Pop(); Block(); }
                    else listStack.Push((name == "ol", 0));
                    break;
                case "li":
                    if (!closing)
                    {
                        var (ordered, count) = listStack.Count > 0 ? listStack.Pop() : (false, 0);
                        if (listStack.Count >= 0 && (ordered || count >= 0)) listStack.Push((ordered, count + 1));
                        if (output.Length > 0 && !output.ToString().EndsWith('\n')) output.Append('\n');
                        output.Append(new string(' ', Math.Max(0, listStack.Count - 1) * 2)).Append(ordered ? $"{count + 1}. " : "- ");
                    }
                    break;
                case "br":
                    Emit(inCell ? " " : "  \n");
                    break;
                case "hr":
                    Block();
                    output.Append("---\n\n");
                    break;
                case "b" or "strong":
                    Emit("**");
                    break;
                case "i" or "em":
                    Emit("*");
                    break;
                case "code" when !inPre:
                    Emit("`");
                    break;
                case "pre":
                    Block();
                    if (closing) { output.Append("\n```\n\n"); inPre = false; }
                    else { output.Append("```\n"); inPre = true; }
                    break;
                case "blockquote":
                    Block();
                    if (!closing) output.Append("> ");
                    break;
                case "a":
                    if (closing)
                    {
                        var href = pendingHref.Count > 0 ? pendingHref.Pop() : null;
                        if (href is not null) Emit($"]({href})");
                    }
                    else
                    {
                        var href = AttributeValue(attrs, "href");
                        href = href is not null && (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && !href.Contains(' ') && !href.Contains(')') ? href : null;
                        pendingHref.Push(href);
                        if (href is not null) Emit("[");
                    }
                    break;
                case "img":
                    Emit(AttributeValue(attrs, "alt") is { Length: > 0 } alt ? $"[image: {WebUtility.HtmlDecode(alt)}]" : "[image]");
                    break;
                case "table":
                    if (!closing) { Block(); tableRows.Clear(); headerRow = -1; }
                    else
                    {
                        FlushTable();
                        Block();
                    }
                    break;
                case "tr":
                    if (!closing) row = [];
                    else if (row is not null) { tableRows.Add(row); row = null; }
                    break;
                case "th" or "td":
                    if (!closing) { inCell = true; cell.Clear(); if (name == "th" && headerRow < 0) headerRow = tableRows.Count; }
                    else if (inCell) { row?.Add(cell.ToString().Trim()); inCell = false; }
                    break;
            }
        }
        Text(html[last..]);
        if (tableRows.Count > 0)
            FlushTable();
        return Regex.Replace(output.ToString().Replace("\r", ""), @"\n{3,}", "\n\n").Trim() + "\n";

        void FlushTable()
        {
            if (tableRows.Count == 0)
                return;
            var width = tableRows.Max(r => r.Count);
            string Line(List<string> r) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < r.Count ? r[i] : "")) + " |";
            output.Append(Line(tableRows[0])).Append('\n').Append("|" + string.Concat(Enumerable.Repeat(" --- |", width))).Append('\n');
            foreach (var r in tableRows.Skip(1))
                output.Append(Line(r)).Append('\n');
            tableRows.Clear();
        }
    }

    private static string? AttributeValue(string attributes, string name)
    {
        foreach (Match match in Attribute().Matches(attributes))
        {
            if (match.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                return match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
        }
        return null;
    }
}
