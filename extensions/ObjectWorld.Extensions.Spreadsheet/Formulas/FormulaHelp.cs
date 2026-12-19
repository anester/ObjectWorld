using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet.Formulas;

/// <summary>What the edit box tells you while a formula is typed: the functions that start with the letters so far, or the signature of the one you are inside.</summary>
public static class FormulaHelp
{
    /// <summary>A line of help for the text and caret position, or null when there is none (not a formula, or nothing to say).</summary>
    public static string? Hint(string text, int caret)
    {
        if (text.Length == 0 || text[0] != '=') return null;
        caret = Math.Clamp(caret, 0, text.Length);
        var stack = new List<(string? Name, int Argument)>();
        var i = 1;
        while (i < caret)
        {
            var c = text[i];
            if (c == '"')
            {
                i++;
                while (i < caret && (text[i] != '"' || (i + 1 < text.Length && text[i + 1] == '"' && i + 1 < caret))) i += text[i] == '"' ? 2 : 1;
                i++;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < caret && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.')) i++;
                if (i < text.Length && text[i] == '(' && i < caret)
                {
                    stack.Add((text[start..i].ToUpperInvariant(), 0));
                    i++;
                }
                continue;
            }
            if (c == '(') stack.Add((null, 0));
            else if (c == ')' && stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            else if (c == ',' && stack.Count > 0) stack[^1] = (stack[^1].Name, stack[^1].Argument + 1);
            i++;
        }
        for (var s = stack.Count - 1; s >= 0; s--)
        {
            if (stack[s].Name is { } name && FunctionTable.TryGet(name, out var function)) return Signature(function, stack[s].Argument);
            if (stack[s].Name is not null) return $"{stack[s].Name} is not a function this spreadsheet knows";
        }
        var end = caret;
        var begin = end;
        while (begin > 1 && (char.IsLetterOrDigit(text[begin - 1]) || text[begin - 1] is '_' or '.')) begin--;
        if (begin == end || !char.IsLetter(text[begin])) return null;
        var matches = FunctionTable.Suggest(text[begin..end]).Take(6).ToList();
        return matches.Count == 0 ? null : string.Join("   ", matches.Select(m => m.Signature));
    }

    /// <summary>The signature with the argument you are on marked ▸, and what the function does.</summary>
    public static string Signature(FunctionDefinition function, int argument)
    {
        var open = function.Signature.IndexOf('(');
        var close = function.Signature.LastIndexOf(')');
        if (open < 0 || close < open) return function.Signature;
        var arguments = SplitArguments(function.Signature[(open + 1)..close]);
        if (arguments.Count == 0) return $"{function.Signature} - {function.Description}";
        var at = Math.Min(argument, arguments.Count - 1);
        var sb = new StringBuilder(function.Name).Append('(');
        for (var k = 0; k < arguments.Count; k++)
        {
            if (k > 0) sb.Append(", ");
            if (k == at) sb.Append('▸');
            sb.Append(arguments[k]);
        }
        return sb.Append(") - ").Append(function.Description).ToString();
    }

    private static List<string> SplitArguments(string text)
    {
        var result = new List<string>();
        var depth = 0;
        var current = new StringBuilder();
        foreach (var c in text)
        {
            if (c == '[') depth++;
            if (c == ']') depth--;
            if (c == ',' && depth == 0) { result.Add(current.ToString().Trim()); current.Clear(); continue; }
            current.Append(c);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) result.Add(last);
        return result;
    }
}
