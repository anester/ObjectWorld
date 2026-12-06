namespace ObjectWorld.Scripting;

/// <summary>A help search hit as scripts see it: the topic's ID and title, and a short plain-text snippet.</summary>
public sealed record HelpSearchHit(string Id, string Title, string Snippet);

/// <summary>
/// The read-only <c>Help</c> script global (spec 5 §7): search the help and read a topic's Markdown,
/// e.g. to build a world's own help panel. Nothing else of the help system is exposed.
/// </summary>
public sealed class ScriptHelp(Func<string, int, IReadOnlyList<HelpSearchHit>> search, Func<string, string?> get)
{
    /// <summary>Most hits <see cref="Search"/> returns, whatever is asked for.</summary>
    public const int MaxHits = 100;

    /// <summary>No help available: searches find nothing and <see cref="Get"/> returns null.</summary>
    public static ScriptHelp None { get; } = new((_, _) => [], _ => null);

    /// <summary>Topics containing every word of <paramref name="query"/> (prefixes count), best first.</summary>
    public IReadOnlyList<HelpSearchHit> Search(string query, int max = 10) =>
        string.IsNullOrWhiteSpace(query) || max <= 0 ? [] : search(query, Math.Min(max, MaxHits));

    /// <summary>A topic's Markdown by ID, e.g. <c>"scripting/globals"</c>, or null when there is no such topic.</summary>
    public string? Get(string id) => string.IsNullOrWhiteSpace(id) ? null : get(id);
}
