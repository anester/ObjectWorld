using System.Text;
using System.Text.RegularExpressions;
using ObjectWorld.Extensibility.Help;

namespace ObjectWorld.Hosting.Help;

/// <summary>
/// In-memory search over topics (spec 5 §2): lower-cased tokens from the title (weight 5), keywords and
/// type keys (3), headings (2) and body (1). A query term matches a token it equals or is a prefix of
/// (prefixes count half); every term must match. Ties go to tree order.
/// </summary>
internal sealed partial class HelpSearchIndex
{
    private const int SnippetLength = 160;

    private readonly IReadOnlyList<HelpTopic> _topics;
    private readonly string[] _plainBodies;
    private readonly string[] _tokens; // sorted, distinct
    private readonly Dictionary<int, (double Weight, int Count)>[] _postings;

    public HelpSearchIndex(IReadOnlyList<HelpTopic> topics)
    {
        _topics = topics;
        _plainBodies = new string[topics.Count];
        var postings = new Dictionary<string, Dictionary<int, (double Weight, int Count)>>(StringComparer.Ordinal);

        void Add(int topic, string text, double weight)
        {
            foreach (var token in Tokenize(text))
            {
                if (!postings.TryGetValue(token, out var byTopic))
                    postings[token] = byTopic = [];
                var (w, c) = byTopic.GetValueOrDefault(topic);
                byTopic[topic] = (Math.Max(w, weight), c + 1);
            }
        }

        for (var i = 0; i < topics.Count; i++)
        {
            var topic = topics[i];
            Add(i, topic.Title, 5);
            foreach (var keyword in (topic.Keywords ?? []).Concat(topic.TypeKeys ?? []))
                Add(i, keyword, 3);
            var body = new StringBuilder();
            var inFence = false;
            foreach (var line in topic.Markdown.ReplaceLineEndings("\n").Split('\n'))
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    continue;
                }
                if (!inFence && trimmed.StartsWith('#'))
                {
                    Add(i, trimmed.TrimStart('#'), 2);
                    continue;
                }
                Add(i, line, 1);
                body.Append(line).Append(' ');
            }
            _plainBodies[i] = Plain(body.ToString());
        }

        _tokens = [.. postings.Keys.Order(StringComparer.Ordinal)];
        _postings = [.. _tokens.Select(t => postings[t])];
    }

    public IReadOnlyList<HelpHit> Search(string query, int max)
    {
        var terms = Tokenize(query ?? "").Distinct().ToList();
        if (terms.Count == 0 || max <= 0)
            return [];

        Dictionary<int, double>? scores = null;
        foreach (var term in terms)
        {
            var termScores = new Dictionary<int, double>();
            for (var t = LowerBound(term); t < _tokens.Length && _tokens[t].StartsWith(term, StringComparison.Ordinal); t++)
            {
                var factor = _tokens[t].Length == term.Length ? 1.0 : 0.5;
                foreach (var (topic, (weight, count)) in _postings[t])
                {
                    var score = factor * (weight + 0.1 * Math.Min(count, 10));
                    if (score > termScores.GetValueOrDefault(topic))
                        termScores[topic] = score;
                }
            }
            if (scores is null)
            {
                scores = termScores;
            }
            else
            {
                foreach (var topic in scores.Keys.ToList())
                {
                    if (termScores.TryGetValue(topic, out var s))
                        scores[topic] += s;
                    else
                        scores.Remove(topic);
                }
            }
            if (scores.Count == 0)
                return [];
        }

        return [.. scores!
            .OrderByDescending(s => s.Value).ThenBy(s => s.Key) // topics are in tree order, so the index breaks ties by order
            .Take(max)
            .Select(s => new HelpHit(_topics[s.Key], Math.Round(s.Value, 3), Snippet(_plainBodies[s.Key], terms)))];
    }

    private int LowerBound(string term)
    {
        int lo = 0, hi = _tokens.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (string.CompareOrdinal(_tokens[mid], term) < 0)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    /// <summary>About 160 characters around the first body match, with matching words in <c>**bold**</c>.</summary>
    internal static string Snippet(string body, IReadOnlyList<string> terms)
    {
        if (body.Length == 0)
            return "";
        var pattern = new Regex(@"\b(?:" + string.Join("|", terms.Select(Regex.Escape)) + @")\w*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var first = pattern.Match(body);
        var start = first.Success ? Math.Max(0, first.Index - SnippetLength / 3) : 0;
        if (start > 0 && body.IndexOf(' ', start) is var space and >= 0 && space < first.Index)
            start = space + 1;
        var end = Math.Min(body.Length, start + SnippetLength);
        if (end < body.Length && body.LastIndexOf(' ', end) is var cut && cut > start + SnippetLength / 2)
            end = cut;
        var text = body[start..end].Trim();
        text = pattern.Replace(text, m => $"**{m.Value}**");
        return (start > 0 ? "…" : "") + text + (end < body.Length ? "…" : "");
    }

    internal static IEnumerable<string> Tokenize(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var letter = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (letter && start < 0)
                start = i;
            else if (!letter && start >= 0)
            {
                yield return text[start..i].ToLowerInvariant();
                start = -1;
            }
        }
    }

    /// <summary>Body text without Markdown marks, collapsed to single spaces.</summary>
    private static string Plain(string markdown) =>
        Spaces().Replace(Marks().Replace(Links().Replace(markdown, "$1"), " "), " ").Trim();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Links();

    [GeneratedRegex(@"[*_`|>]+|^\s*[-+]\s|-{3,}", RegexOptions.Multiline)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>The whole help as one document (spec 5 §2, <c>All()</c>).</summary>
internal static class HelpExport
{
    public static string All(IReadOnlyList<HelpTopic> topics)
    {
        var sb = new StringBuilder("# ObjectWorld help\n\n## Contents\n\n");
        IReadOnlyList<string> previous = [];
        foreach (var topic in topics)
        {
            var path = topic.Path ?? [];
            var common = Common(previous, path);
            for (var i = common; i < path.Count; i++)
                sb.Append(' ', 2 * i).Append("- ").Append(path[i]).Append('\n');
            sb.Append(' ', 2 * path.Count).Append("- ").Append(topic.Title).Append('\n');
            previous = path;
        }

        previous = [];
        foreach (var topic in topics)
        {
            var path = topic.Path ?? [];
            for (var i = Common(previous, path); i < path.Count; i++)
                sb.Append('\n').Append(new string('#', Math.Min(6, i + 2))).Append(' ').Append(path[i]).Append('\n');
            previous = path;

            sb.Append('\n');
            var markdown = topic.Markdown.ReplaceLineEndings("\n").Trim('\n');
            if (!markdown.TrimStart().StartsWith("# ", StringComparison.Ordinal))
                markdown = $"# {topic.Title}\n\n{markdown}";
            var inFence = false;
            foreach (var line in markdown.Split('\n'))
            {
                var trimmed = line.TrimStart();
                if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
                    inFence = !inFence;
                var level = inFence ? 0 : line.TakeWhile(c => c == '#').Count();
                if (level is > 0 and <= 6 && line.Length > level && line[level] == ' ')
                    sb.Append(new string('#', Math.Min(6, level + path.Count + 1))).Append(line[level..]);
                else
                    sb.Append(line);
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    private static int Common(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var i = 0;
        while (i < a.Count && i < b.Count && a[i] == b[i])
            i++;
        return i;
    }
}
