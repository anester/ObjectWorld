using Microsoft.CodeAnalysis.CSharp;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Scripting;

/// <param name="Text">What the list shows and what typing narrows by.</param>
/// <param name="Kind">The object's type, or "property", "column" or "function".</param>
/// <param name="Insert">What accepting writes.</param>
/// <param name="CaretBack">How far before the end of <paramref name="Insert"/> the caret goes.</param>
public sealed record BindingSuggestion(string Text, string Kind, string Insert, int CaretBack = 0);

/// <param name="Start">Where the part that accepting replaces starts; it ends at the caret.</param>
public sealed record BindingSuggestions(int Start, IReadOnlyList<BindingSuggestion> Items);

/// <summary>
/// What may be written at the caret of a binding (Spec 22 §1): object names, their properties, a data
/// source's columns and functions, and the columns behind a <c>row</c>. It reads only the world it is
/// given, so it offers only what a binding there can name, and it never runs a source.
/// </summary>
public static class BindingCompletion
{
    private const string Row = "row";

    /// <summary>The suggestions at <paramref name="caret"/>, or null when there are none. Call on the dispatcher.</summary>
    public static BindingSuggestions? At(WorldRuntime world, string text, int caret, IWorldState? state = null)
    {
        if (caret < 0 || caret > text.Length || BindingTemplate.OpenHole(text, caret) is not { } code || InLiteral(code))
            return null;

        if (code.TrimStart().StartsWith("state:", StringComparison.Ordinal))
            return StateAt(world, code, caret, state);
        if (code.TrimStart().StartsWith("file:", StringComparison.Ordinal))
            return FilesAt(world, code, caret);

        var start = caret;
        while (start > 0 && IsNamePart(text[start - 1]))
            start--;
        var word = text[start..caret];
        if (word.Length > 0 && char.IsDigit(word[0]))
            return null;

        var path = PathBefore(code[..^word.Length]);
        if (path is null)
            return null;
        var items = (path.Count == 0 ? Objects(world) : Members(world, path))
            .Where(s => s.Text.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return items.Count == 0 ? null : new BindingSuggestions(start, items);
    }

    /// <summary>Inside <c>{file:/path}</c> (Spec 41 §9): the files a binding there may use, by path. Pictures and tables aren't text, so they are left out.</summary>
    private static BindingSuggestions? FilesAt(WorldRuntime world, string code, int caret)
    {
        var typed = code[(code.IndexOf("file:", StringComparison.Ordinal) + 5)..].TrimStart();
        if (world.WorldFiles.Level == Core.Files.FileAccessLevel.None)
            return null;
        var files = world.WorldFiles.Files;
        var paths = files.Entries.Values
            .Where(e => !e.IsFolder && e.TypeId is not ("image" or Core.Documents.TableFile.TypeId) && !files.IsDeleted(e.Id))
            .Select(e => files.PathOf(e.Id))
            .Where(p => p.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && !p.Contains('}'))
            .Order(StringComparer.OrdinalIgnoreCase).Take(50)
            .Select(p => new BindingSuggestion(p, "file", p)).ToList();
        return paths.Count == 0 ? null : new BindingSuggestions(caret - typed.Length, paths);
    }

    /// <summary>
    /// Inside <c>{state:Object.key}</c> (Spec 40.18): object names (and <c>shared</c>) before the dot, the keys stored for that object after it.
    /// Reads the state's keys only; it never reads a value.
    /// </summary>
    private static BindingSuggestions? StateAt(WorldRuntime world, string code, int caret, IWorldState? state)
    {
        var rest = code[(code.IndexOf("state:", StringComparison.Ordinal) + 6)..].TrimStart();
        var dot = rest.IndexOf('.');
        if (dot < 0)
        {
            var names = Objects(world).Select(o => o with { Kind = "Object" }).Prepend(new BindingSuggestion(ScriptState.SharedScope, "Shared", ScriptState.SharedScope))
                .Where(s => s.Text.StartsWith(rest, StringComparison.OrdinalIgnoreCase)).ToList();
            return names.Count == 0 ? null : new BindingSuggestions(caret - rest.Length, names);
        }
        if (state is null)
            return null;
        var name = rest[..dot];
        var keyPrefix = rest[(dot + 1)..];
        string scope;
        if (name == ScriptState.SharedScope)
            scope = ScriptState.SharedScope;
        else
        {
            var matches = world.CaptureSnapshot().Objects.Values.Where(o => o.Name == name).Take(2).ToList();
            if (matches.Count != 1)
                return null;
            scope = ScriptState.ObjectScope(matches[0].Id);
        }
        var keys = state.Keys(scope, keyPrefix).Take(50).Select(k => new BindingSuggestion(k, "Key", k)).ToList();
        return keys.Count == 0 ? null : new BindingSuggestions(caret - keyPrefix.Length, keys);
    }

    /// <summary>Whether the code ends inside a string, character or comment.</summary>
    private static bool InLiteral(string code)
    {
        // A name typed after the code is swallowed by whatever is still open.
        var last = SyntaxFactory.ParseTokens(code + " x").LastOrDefault(t => t.RawKind != (int)SyntaxKind.EndOfFileToken);
        return last.RawKind != (int)SyntaxKind.IdentifierToken || last.ValueText != "x";
    }

    /// <summary>
    /// The names before the dot the caret follows: empty when an expression starts here, null when
    /// what comes before is a member of something a binding can't be followed through.
    /// </summary>
    private static List<string>? PathBefore(string code)
    {
        var path = new List<string>();
        var i = code.Length - 1;
        while (true)
        {
            while (i >= 0 && char.IsWhiteSpace(code[i]))
                i--;
            // ".." is a range, not a member access.
            if (i < 0 || code[i] != '.' || (i > 0 && code[i - 1] == '.'))
                return path;
            i--;
            while (i >= 0 && (char.IsWhiteSpace(code[i]) || code[i] is '?' or '!'))
                i--;
            var end = i + 1;
            while (i >= 0 && IsNamePart(code[i]))
                i--;
            var name = code[(i + 1)..end];
            if (name.Length == 0 || char.IsDigit(name[0]))
                return null;
            path.Insert(0, name);
        }
    }

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static IEnumerable<BindingSuggestion> Objects(WorldRuntime world) =>
        world.CaptureSnapshot().Objects.Values
            .Where(o => BindingTemplate.CanName(o.Name))
            .GroupBy(o => o.Name!, StringComparer.Ordinal)
            // A name two objects share can't be bound.
            .Where(g => g.Count() == 1)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BindingSuggestion(g.Key, world.Types.Get(g.First().TypeKey).DisplayName, g.Key));

    private static IEnumerable<BindingSuggestion> Members(WorldRuntime world, IReadOnlyList<string> path)
    {
        var snapshot = world.CaptureSnapshot();
        var matches = snapshot.Objects.Values.Where(o => o.Name == path[0]).Take(2).ToList();
        if (matches.Count != 1 || !world.Types.TryGet(matches[0].TypeKey, out var type))
            return [];
        var obj = matches[0];

        if (path.Count == 2 && path[1].Equals(Row, StringComparison.OrdinalIgnoreCase))
        {
            return type.Properties.ContainsKey(Row) && obj.References.TryGetValue(BuiltInTypes.DataSourceSlot.Name, out var source)
                ? Columns(world, source)
                : [];
        }
        if (path.Count != 1)
            return [];

        var properties = type.Properties.Keys.Append("name").Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(k => new BindingSuggestion(k, "property", k));
        if (!type.Capabilities.Contains(BuiltInTypes.DataSourceCapability))
            return properties;
        return Columns(world, obj.Id)
            .Append(new BindingSuggestion("rowCount", "function", "rowCount"))
            .Append(new BindingSuggestion("count()", "function", "count()"))
            .Concat(new[] { "sum", "average", "min", "max", "first" }
                .Select(f => new BindingSuggestion(f, "function", $"{f}(\"\")", 2)))
            .Concat(properties);
    }

    /// <summary>The columns of the source's latest result that a binding can name; none before it has run.</summary>
    private static IEnumerable<BindingSuggestion> Columns(WorldRuntime world, ObjectId id)
    {
        try
        {
            return world.GetRuntime<IDataSource>(id).Current?.Columns
                .Where(c => BindingTemplate.CanName(c.Name))
                .Select(c => new BindingSuggestion(c.Name, "column", c.Name)) ?? [];
        }
        catch (WorldException)
        {
            return [];
        }
    }
}
