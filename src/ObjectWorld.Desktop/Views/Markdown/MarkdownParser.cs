using System.Text;
using System.Text.RegularExpressions;

namespace ObjectWorld.Desktop.Views.Markdown;

// The small block model the help pane renders (spec 5 §4). Anything the parser doesn't understand
// stays text: it never throws on input.

public abstract record MdBlock;

public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;

/// <param name="Info">The fence's info string, e.g. <c>csharp</c> or <c>csharp workspace</c>; empty when none.</param>
public sealed record MdCodeBlock(string Info, string Code) : MdBlock;

public sealed record MdList(bool Ordered, int Start, IReadOnlyList<IReadOnlyList<MdBlock>> Items) : MdBlock;

public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

public sealed record MdRule : MdBlock;

public enum MdAlign { None, Left, Center, Right }

public sealed record MdTable(IReadOnlyList<IReadOnlyList<MdInline>> Header, IReadOnlyList<MdAlign> Alignments, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;

public abstract record MdInline;

public sealed record MdText(string Text) : MdInline;

public sealed record MdBold(IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdItalic(IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdCode(string Code) : MdInline;

public sealed record MdLink(string Target, IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdImage(string Target, string Alt) : MdInline;

public sealed record MdLineBreak : MdInline;

/// <summary>Parses the Markdown subset of spec 5 §4 into <see cref="MdBlock"/>s.</summary>
public static partial class MarkdownParser
{
    public static IReadOnlyList<MdBlock> Parse(string? markdown) =>
        ParseBlocks([.. (markdown ?? "").ReplaceLineEndings("\n").Replace("\t", "    ").Split('\n')]);

    private static List<MdBlock> ParseBlocks(List<string> lines)
    {
        var blocks = new List<MdBlock>();
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            if (Fence().Match(line) is { Success: true } fence)
            {
                var marker = fence.Groups[2].Value;
                var indent = fence.Groups[1].Length;
                var code = new List<string>();
                i++;
                while (i < lines.Count && !IsClosingFence(lines[i], marker))
                {
                    code.Add(StripIndent(lines[i], indent));
                    i++;
                }
                i++; // the closing fence, or past the end
                blocks.Add(new MdCodeBlock(fence.Groups[3].Value.Trim(), string.Join("\n", code)));
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                blocks.Add(new MdHeading(Math.Min(heading.Groups[1].Length, 4), ParseInlines(ClosingHashes().Replace(heading.Groups[2].Value, "").Trim())));
                i++;
                continue;
            }

            if (Rule().IsMatch(line))
            {
                blocks.Add(new MdRule());
                i++;
                continue;
            }

            if (Quote().IsMatch(line))
            {
                var inner = new List<string>();
                while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && (Quote().IsMatch(lines[i]) || !StartsBlock(lines[i])))
                {
                    var m = Quote().Match(lines[i]);
                    inner.Add(m.Success ? lines[i][m.Length..] : lines[i]);
                    i++;
                }
                blocks.Add(new MdQuote(ParseBlocks(inner)));
                continue;
            }

            if (ListItem().Match(line) is { Success: true } first)
            {
                blocks.Add(ParseList(lines, ref i, first));
                continue;
            }

            if (i + 1 < lines.Count && line.Contains('|') && TableDelimiter().IsMatch(lines[i + 1]))
            {
                var header = Cells(line);
                var alignments = Cells(lines[i + 1]).Select(c => (c.StartsWith(':'), c.EndsWith(':')) switch
                {
                    (true, true) => MdAlign.Center,
                    (true, false) => MdAlign.Left,
                    (false, true) => MdAlign.Right,
                    _ => MdAlign.None,
                }).ToList();
                i += 2;
                var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>();
                while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                {
                    var cells = Cells(lines[i]);
                    rows.Add([.. Enumerable.Range(0, header.Count).Select(c => (IReadOnlyList<MdInline>)ParseInlines(c < cells.Count ? cells[c] : ""))]);
                    i++;
                }
                while (alignments.Count < header.Count)
                    alignments.Add(MdAlign.None);
                blocks.Add(new MdTable([.. header.Select(h => (IReadOnlyList<MdInline>)ParseInlines(h))], alignments.Take(header.Count).ToList(), rows));
                continue;
            }

            // A paragraph: up to a blank line or the start of another block.
            var text = new List<string> { line };
            i++;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && !StartsBlock(lines[i]))
                text.Add(lines[i++]);
            blocks.Add(new MdParagraph(ParagraphInlines(text)));
        }
        return blocks;
    }

    private static MdList ParseList(List<string> lines, ref int i, Match first)
    {
        var ordered = char.IsDigit(first.Groups[2].Value[0]);
        var start = ordered && int.TryParse(first.Groups[2].Value.TrimEnd('.', ')'), out var n) ? n : 1;
        var markerIndent = first.Groups[1].Length;
        var items = new List<IReadOnlyList<MdBlock>>();
        while (i < lines.Count && ListItem().Match(lines[i]) is { Success: true } item
               && item.Groups[1].Length == markerIndent && char.IsDigit(item.Groups[2].Value[0]) == ordered)
        {
            var contentIndent = item.Groups[1].Length + item.Groups[2].Length + item.Groups[3].Length;
            var content = new List<string> { item.Groups[4].Value };
            i++;
            var lastBlank = false;
            while (i < lines.Count)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    lastBlank = true;
                    content.Add("");
                    i++;
                    continue;
                }
                var indent = line.Length - line.TrimStart(' ').Length;
                if (indent >= Math.Min(contentIndent, markerIndent + 2))
                    content.Add(StripIndent(line, Math.Min(indent, contentIndent)));
                else if (!lastBlank && !StartsBlock(line))
                    content.Add(line.TrimStart()); // a lazy continuation of the item's paragraph
                else
                    break;
                lastBlank = false;
                i++;
            }
            while (content.Count > 0 && content[^1].Length == 0)
                content.RemoveAt(content.Count - 1);
            items.Add(ParseBlocks(content));
            // A blank line between items keeps the list going; anything else ends it (see the loop condition).
        }
        return new MdList(ordered, start, items);
    }

    private static bool StartsBlock(string line) =>
        Fence().IsMatch(line) || Heading().IsMatch(line) || Rule().IsMatch(line) || Quote().IsMatch(line) || ListItem().IsMatch(line);

    private static bool IsClosingFence(string line, string marker)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= marker.Length && trimmed.All(c => c == marker[0]);
    }

    private static string StripIndent(string line, int indent)
    {
        var spaces = 0;
        while (spaces < indent && spaces < line.Length && line[spaces] == ' ')
            spaces++;
        return line[spaces..];
    }

    private static List<string> Cells(string row)
    {
        var trimmed = row.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal)) trimmed = trimmed[..^1];
        var cells = new List<string>();
        var cell = new StringBuilder();
        var inCode = false;
        for (var c = 0; c < trimmed.Length; c++)
        {
            if (trimmed[c] == '\\' && c + 1 < trimmed.Length && trimmed[c + 1] == '|')
            {
                cell.Append('|');
                c++;
            }
            else if (trimmed[c] == '`')
            {
                inCode = !inCode;
                cell.Append('`');
            }
            else if (trimmed[c] == '|' && !inCode)
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(trimmed[c]);
            }
        }
        cells.Add(cell.ToString().Trim());
        return cells;
    }

    private static List<MdInline> ParagraphInlines(List<string> lines)
    {
        var inlines = new List<MdInline>();
        for (var l = 0; l < lines.Count; l++)
        {
            var line = lines[l];
            var hardBreak = l < lines.Count - 1 && (line.EndsWith("  ", StringComparison.Ordinal) || line.EndsWith('\\'));
            var text = line.Trim();
            if (hardBreak && text.EndsWith('\\'))
                text = text[..^1];
            inlines.AddRange(ParseInlines(text));
            if (l < lines.Count - 1)
                inlines.Add(hardBreak ? new MdLineBreak() : new MdText(" "));
        }
        return Merge(inlines);
    }

    /// <summary>Parses emphasis, code, links and images in one line of text.</summary>
    public static List<MdInline> ParseInlines(string text)
    {
        var result = new List<MdInline>();
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length > 0)
            {
                result.Add(new MdText(plain.ToString()));
                plain.Clear();
            }
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && char.IsPunctuation(text[i + 1]) || c == '\\' && i + 1 < text.Length && char.IsSymbol(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }
            if (c == '`')
            {
                var run = Run(text, i, '`');
                var close = FindRun(text, i + run, '`', run);
                if (close >= 0)
                {
                    var code = text[(i + run)..close];
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                        code = code[1..^1];
                    Flush();
                    result.Add(new MdCode(code));
                    i = close + run;
                    continue;
                }
                plain.Append(text, i, run);
                i += run;
                continue;
            }
            if ((c == '!' && i + 1 < text.Length && text[i + 1] == '[') || c == '[')
            {
                var image = c == '!';
                var open = image ? i + 1 : i;
                if (LinkAt(text, open) is { } link)
                {
                    Flush();
                    result.Add(image ? new MdImage(link.Target, link.Label) : new MdLink(link.Target, ParseInlines(link.Label)));
                    i = link.End;
                    continue;
                }
            }
            if (c == '<' && AutoLink().Match(text, i) is { Success: true } auto && auto.Index == i)
            {
                Flush();
                result.Add(new MdLink(auto.Groups[1].Value, [new MdText(auto.Groups[1].Value)]));
                i += auto.Length;
                continue;
            }
            if (c is '*' or '_')
            {
                var run = Run(text, i, c);
                var intraword = c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1]);
                var opens = !intraword && i + run < text.Length && !char.IsWhiteSpace(text[i + run]);
                if (opens && run >= 3 && FindEmphasisClose(text, i + 3, c, 3) is var bothClose and >= 0)
                {
                    Flush();
                    result.Add(new MdBold([new MdItalic(ParseInlines(text[(i + 3)..bothClose]))]));
                    i = bothClose + 3;
                    continue;
                }
                if (opens && run >= 2 && FindEmphasisClose(text, i + 2, c, 2) is var boldClose and >= 0)
                {
                    Flush();
                    result.Add(new MdBold(ParseInlines(text[(i + 2)..boldClose])));
                    i = boldClose + 2;
                    continue;
                }
                if (opens && FindEmphasisClose(text, i + 1, c, 1) is var italicClose and >= 0)
                {
                    Flush();
                    result.Add(new MdItalic(ParseInlines(text[(i + 1)..italicClose])));
                    i = italicClose + 1;
                    continue;
                }
                plain.Append(c, run);
                i += run;
                continue;
            }
            plain.Append(c);
            i++;
        }
        Flush();
        return Merge(result);
    }

    private static int Run(string text, int start, char c)
    {
        var n = 0;
        while (start + n < text.Length && text[start + n] == c)
            n++;
        return n;
    }

    private static int FindRun(string text, int from, char c, int length)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] != c)
                continue;
            var run = Run(text, i, c);
            if (run == length)
                return i;
            i += run - 1;
        }
        return -1;
    }

    /// <summary>A closing run of exactly <paramref name="length"/> markers, not preceded by a space, skipping code spans.</summary>
    private static int FindEmphasisClose(string text, int from, char c, int length)
    {
        for (var i = from; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }
            if (text[i] == '`')
            {
                var run = Run(text, i, '`');
                var close = FindRun(text, i + run, '`', run);
                if (close >= 0)
                    i = close + run - 1;
                continue;
            }
            if (text[i] != c)
                continue;
            var markers = Run(text, i, c);
            var closes = i > from && !char.IsWhiteSpace(text[i - 1])
                && (c != '_' || i + markers >= text.Length || !char.IsLetterOrDigit(text[i + markers]));
            if (closes && markers == length)
                return i;
            i += markers - 1;
        }
        return -1;
    }

    private sealed record LinkParts(string Label, string Target, int End);

    private static LinkParts? LinkAt(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '[') depth++;
            else if (text[i] == ']' && --depth == 0)
            {
                if (i + 1 >= text.Length || text[i + 1] != '(')
                    return null;
                var close = text.IndexOf(')', i + 2);
                if (close < 0)
                    return null;
                var target = text[(i + 2)..close].Trim();
                var title = target.IndexOf(" \"", StringComparison.Ordinal);
                if (title > 0)
                    target = target[..title];
                return new LinkParts(text[(open + 1)..i], target.Trim('<', '>'), close + 1);
            }
        }
        return null;
    }

    /// <summary>Joins neighbouring text runs.</summary>
    private static List<MdInline> Merge(List<MdInline> inlines)
    {
        var merged = new List<MdInline>();
        foreach (var inline in inlines)
        {
            if (inline is MdText t && merged.Count > 0 && merged[^1] is MdText previous)
                merged[^1] = new MdText(previous.Text + t.Text);
            else
                merged.Add(inline);
        }
        return merged;
    }

    /// <summary>The inlines' text without formatting, e.g. for a heading's accessible name.</summary>
    public static string PlainText(IEnumerable<MdInline> inlines) => string.Concat(inlines.Select(i => i switch
    {
        MdText t => t.Text,
        MdCode c => c.Code,
        MdBold b => PlainText(b.Inlines),
        MdItalic it => PlainText(it.Inlines),
        MdLink l => PlainText(l.Inlines),
        MdImage img => img.Alt,
        MdLineBreak => "\n",
        _ => "",
    }));

    [GeneratedRegex(@"^( {0,3})(`{3,}|~{3,})(.*)$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:[ ]+(.*))?$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"[ ]+#+[ ]*$|^#+[ ]*$")]
    private static partial Regex ClosingHashes();

    [GeneratedRegex(@"^ {0,3}([-*_])([ ]*\1){2,}[ ]*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^ {0,3}> ?")]
    private static partial Regex Quote();

    [GeneratedRegex(@"^( *)([-*+]|\d{1,9}[.)])( +)(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex TableDelimiter();

    [GeneratedRegex(@"<(https?://[^\s>]+)>")]
    private static partial Regex AutoLink();
}
