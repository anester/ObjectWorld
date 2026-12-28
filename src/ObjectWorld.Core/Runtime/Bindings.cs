using System.Text;

namespace ObjectWorld.Core.Runtime;

/// <summary>
/// Persisted binding of one property (or one entry of a map property) to a template such as
/// <c>Pods of {Namespace.selected}</c> (Spec 17 §1). Only the text is stored.
/// </summary>
public sealed record BindingRecord(string Text, bool Enabled = true);

/// <summary>A name a binding uses, with the members read from it, e.g. <c>PodGrid</c> and <c>row, name</c>.</summary>
/// <param name="Start">Where the name starts in the template text.</param>
public sealed record BindingReference(string Name, int Start, IReadOnlyList<string> Path);

/// <param name="Text">For a literal, the text; for a hole, the C# between the braces.</param>
/// <param name="Start">Where <paramref name="Text"/> starts in the template.</param>
public sealed record BindingPart(bool IsHole, string Text, int Start);

/// <summary>
/// A parsed binding template: literal text and <c>{…}</c> holes of C#. <c>{{</c> and <c>}}</c> are
/// literal braces.
/// </summary>
public sealed class BindingTemplate
{
    public const int MaxLength = 10_000;

    private BindingTemplate(string text, IReadOnlyList<BindingPart> parts, IReadOnlyList<BindingReference> references)
    {
        Text = text;
        Parts = parts;
        References = references;
    }

    public string Text { get; }
    public IReadOnlyList<BindingPart> Parts { get; }

    /// <summary>Every name the holes use that isn't itself a member, in order.</summary>
    public IReadOnlyList<BindingReference> References { get; }

    /// <summary>A lone <c>{…}</c> keeps its value's type; anything else makes text.</summary>
    public bool IsSingleHole => Parts is [{ IsHole: true }];

    /// <summary>Whether any hole is more than a plain <c>Object.property</c> path, so it must be compiled as C#.</summary>
    public bool HasExpressions => Parts.Any(p => p.IsHole && PathOf(p.Text) is null && StatePathOf(p.Text) is null && DocPathOf(p.Text) is null && SourcePathOf(p.Text) is null && FilePathOf(p.Text) is null);

    /// <summary>The path of a hole that is exactly <c>file:/Notes/todo.md</c> (Spec 41 §9), the text of a file of the world; null otherwise.</summary>
    public static string? FilePathOf(string code)
    {
        code = code.Trim();
        return code.StartsWith("file:", StringComparison.Ordinal) && code[5..].Trim() is ['/', _, ..] path ? path : null;
    }

    /// <summary>Whether any hole reads a stored value, <c>{state:Object.key}</c> (Spec 32 §1).</summary>
    public bool ReadsState => Parts.Any(p => p.IsHole && StatePathOf(p.Text) is not null);

    /// <summary>
    /// The document and property of a hole that is exactly <c>doc:Name.property</c> (Spec 34 §4), as the path <c>Name.property</c>;
    /// null otherwise. A text document's <c>content</c> binds like any property.
    /// </summary>
    public static IReadOnlyList<string>? DocPathOf(string code)
    {
        code = code.Trim();
        return code.StartsWith("doc:", StringComparison.Ordinal) && PathOf(code[4..].Trim()) is { Count: 2 } path ? path : null;
    }

    /// <summary>
    /// The object (or <c>shared</c>) and key of a hole that is exactly <c>state:Object.key</c>; null otherwise.
    /// The key is everything after the first dot, so it may hold dots and dashes.
    /// </summary>
    public static (string Object, string Key)? StatePathOf(string code)
    {
        code = code.Trim();
        if (!code.StartsWith("state:", StringComparison.Ordinal))
            return null;
        var rest = code[6..].Trim();
        var dot = rest.IndexOf('.');
        if (dot <= 0 || dot == rest.Length - 1)
            return null;
        var name = rest[..dot];
        var key = rest[(dot + 1)..].Trim();
        return IsIdentifier(name) && key.Length > 0 && !key.Any(c => char.IsWhiteSpace(c) || c is '{' or '}' or '"') ? (name, key) : null;
    }

    /// <summary>Whether this can name a binding source: lower case letters and digits, starting with a letter, and not one the engine keeps.</summary>
    public static bool IsSourcePrefix(string? prefix) =>
        !string.IsNullOrEmpty(prefix) && prefix is not ("state" or "doc" or "file") && char.IsAsciiLetterLower(prefix[0]) && prefix.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c));

    /// <summary>
    /// The parts of a hole that is exactly <c>prefix:Object!rest</c>, a read from an extension's binding source (Spec 40.3),
    /// e.g. <c>sheet:Budget!Sheet1!B2</c>; null otherwise. <c>Offset</c> is where the object's name starts in the code.
    /// </summary>
    public static (string Prefix, string Object, string Tail, int Offset)? SourcePathOf(string code)
    {
        var lead = code.Length - code.TrimStart().Length;
        code = code.Trim();
        var colon = code.IndexOf(':');
        if (colon <= 0 || !IsSourcePrefix(code[..colon]))
            return null;
        var bang = code.IndexOf('!', colon + 1);
        if (bang < 0 || bang == code.Length - 1)
            return null;
        var name = code[(colon + 1)..bang].Trim();
        var rest = code[(bang + 1)..].Trim();
        if (!IsIdentifier(name) || rest.Length == 0 || rest.Any(c => c is '{' or '}' or '"'))
            return null;
        return (code[..colon], name, rest, lead + code.IndexOf(name, colon + 1, StringComparison.Ordinal));
    }

    /// <summary>The names of a plain path such as <c>PodGrid.row.name</c>; null when the code is more than that.</summary>
    public static IReadOnlyList<string>? PathOf(string code)
    {
        var names = code.Split('.').Select(n => n.Trim()).ToArray();
        return names.Length >= 2 && names.All(IsIdentifier) ? names : null;
    }

    private static bool IsIdentifier(string name) =>
        name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_') && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    public static BindingTemplate? Parse(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "A binding needs some text with at least one {…}.";
            return null;
        }
        if (text.Length > MaxLength)
        {
            error = $"A binding can be at most {MaxLength} characters.";
            return null;
        }

        var parts = new List<BindingPart>();
        var references = new List<BindingReference>();
        var literal = new StringBuilder();
        var literalStart = 0;
        void EndLiteral()
        {
            if (literal.Length > 0)
                parts.Add(new BindingPart(false, literal.ToString(), literalStart));
            literal.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '{' or '}' && i + 1 < text.Length && text[i + 1] == c)
            {
                literal.Append(c);
                i++;
                continue;
            }
            if (c == '}')
            {
                error = "A '}' has no matching '{'. Write '}}' for a brace in the text.";
                return null;
            }
            if (c != '{')
            {
                if (literal.Length == 0)
                    literalStart = i;
                literal.Append(c);
                continue;
            }

            var names = new List<(int Start, int Length)>();
            // A path is text, not code: a quote in it doesn't open anything.
            var isFile = text.AsSpan(i + 1).TrimStart().StartsWith("file:/");
            var end = isFile ? text.IndexOf('}', i) is var close and >= 0 ? close : text.Length : CodeScanner.Scan(text, i + 1, names);
            if (end >= text.Length)
            {
                error = "A '{' is not closed. Write '{{' for a brace in the text.";
                return null;
            }
            var code = text[(i + 1)..end];
            if (string.IsNullOrWhiteSpace(code))
            {
                error = "There is nothing between '{' and '}'.";
                return null;
            }
            EndLiteral();
            parts.Add(new BindingPart(true, code, i + 1));
            if (SourcePathOf(code) is { } source)
            {
                // The object is read by name, so it is a dependency (and renames follow); the rest is text, not code.
                references.Add(new BindingReference(source.Object, i + 1 + source.Offset, []));
                i = end;
                continue;
            }
            foreach (var (start, length) in names)
            {
                // A stored value's object is looked up by name, not read: it isn't a dependency (and no cycle).
                if (StatePathOf(code) is not null)
                    break;
                if (!CodeScanner.IsMember(text, start))
                    references.Add(new BindingReference(text.Substring(start, length), start, CodeScanner.MembersAfter(text, start + length)));
            }
            i = end;
        }
        EndLiteral();

        if (!parts.Any(p => p.IsHole))
        {
            error = "A binding needs at least one {…}.";
            return null;
        }
        return new BindingTemplate(text, parts, references);
    }

    /// <summary>
    /// The code from the <c>{</c> still open at <paramref name="caret"/> up to the caret, or null when
    /// the caret is in the literal text. For completion while a template is being typed.
    /// </summary>
    public static string? OpenHole(string text, int caret)
    {
        var prefix = text[..caret];
        for (var i = 0; i < prefix.Length; i++)
        {
            // Doubled braces in the literal part are text.
            if (prefix[i] is '{' or '}' && i + 1 < prefix.Length && prefix[i + 1] == prefix[i])
            {
                i++;
                continue;
            }
            if (prefix[i] != '{')
                continue;
            var end = CodeScanner.Scan(prefix, i + 1, []);
            if (end >= prefix.Length)
                return prefix[(i + 1)..];
            i = end;
        }
        return null;
    }

    /// <summary>The template with every use of the object name <paramref name="oldName"/> replaced.</summary>
    public string Rename(string oldName, string newName)
    {
        var result = new StringBuilder(Text);
        var edits = References.Where(r => r.Name == oldName).Select(r => r.Start).ToList();
        foreach (var part in Parts.Where(p => p.IsHole && StatePathOf(p.Text) is { } sp && sp.Object == oldName))
            edits.Add(part.Start + part.Text.IndexOf(oldName, part.Text.IndexOf(':'), StringComparison.Ordinal));
        foreach (var start in edits.OrderByDescending(e => e))
            result.Remove(start, oldName.Length).Insert(start, newName);
        return result.ToString();
    }

    /// <summary>Whether an object with this name can be named in a binding.</summary>
    public static bool CanName(string? name) => name is not null && IsIdentifier(name);
}

/// <summary>Just enough of a C# lexer to find a hole's end and the identifiers in it.</summary>
internal static class CodeScanner
{
    /// <summary>
    /// Scans code from <paramref name="i"/> until a '}' that closes it, returning its index, or the
    /// text's length when there is none. Adds the identifiers passed over.
    /// </summary>
    public static int Scan(string s, int i, List<(int Start, int Length)> identifiers)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '{')
                depth++;
            else if (c == '}')
            {
                if (depth-- == 0)
                    return i;
            }
            else if (c == '"' || (c is '$' or '@' && StartsString(s, i)))
            {
                i = SkipString(s, i, identifiers);
                continue;
            }
            else if (c == '\'')
            {
                i = SkipChar(s, i);
                continue;
            }
            else if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var close = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? s.Length : close + 2;
                continue;
            }
            else if (char.IsLetterOrDigit(c) || c == '_')
            {
                var start = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_'))
                    i++;
                if (!char.IsDigit(c))
                    identifiers.Add((start, i - start));
                continue;
            }
            i++;
        }
        return s.Length;
    }

    private static bool StartsString(string s, int i)
    {
        while (i < s.Length && s[i] is '$' or '@')
            i++;
        return i < s.Length && s[i] == '"';
    }

    private static int SkipString(string s, int i, List<(int Start, int Length)> identifiers)
    {
        var interpolated = false;
        var verbatim = false;
        for (; s[i] != '"'; i++)
        {
            interpolated |= s[i] == '$';
            verbatim |= s[i] == '@';
        }
        for (i++; i < s.Length; i++)
        {
            if (!verbatim && s[i] == '\\')
                i++;
            else if (s[i] == '"')
            {
                if (verbatim && i + 1 < s.Length && s[i + 1] == '"')
                    i++;
                else
                    return i + 1;
            }
            else if (interpolated && s[i] == '{')
            {
                if (i + 1 < s.Length && s[i + 1] == '{')
                    i++;
                else
                    i = Scan(s, i + 1, identifiers);
            }
        }
        return s.Length;
    }

    private static int SkipChar(string s, int i)
    {
        for (i++; i < s.Length; i++)
        {
            if (s[i] == '\\')
                i++;
            else if (s[i] == '\'')
                return i + 1;
        }
        return s.Length;
    }

    /// <summary>Whether the identifier at <paramref name="start"/> follows a '.', so it names a member.</summary>
    public static bool IsMember(string s, int start)
    {
        var i = start - 1;
        while (i >= 0 && char.IsWhiteSpace(s[i]))
            i--;
        // ".." is a range, not a member access.
        return i >= 0 && s[i] == '.' && (i == 0 || s[i - 1] != '.');
    }

    /// <summary>The member names that follow, through <c>.</c>, <c>?.</c> and <c>!.</c>.</summary>
    public static IReadOnlyList<string> MembersAfter(string s, int i)
    {
        var members = new List<string>();
        while (true)
        {
            while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] is '?' or '!'))
                i++;
            if (i >= s.Length || s[i] != '.')
                return members;
            for (i++; i < s.Length && char.IsWhiteSpace(s[i]); i++) { }
            var start = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_'))
                i++;
            if (i == start)
                return members;
            members.Add(s[start..i]);
        }
    }
}
