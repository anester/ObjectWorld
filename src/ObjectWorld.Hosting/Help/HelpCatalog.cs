using System.Text;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Help;

namespace ObjectWorld.Hosting.Help;

/// <summary>A search result: the topic, its score and about 160 characters of body with the terms in <c>**bold**</c>.</summary>
public sealed record HelpHit(HelpTopic Topic, double Score, string Snippet);

/// <summary>All help: host topics, extension topics and the generated type reference (spec 5 §2).</summary>
public interface IHelp
{
    /// <summary>Every topic, in tree order.</summary>
    IReadOnlyList<HelpTopic> Topics { get; }

    HelpTopic? Get(string id);

    /// <summary>The topic F1 opens for an object of this type: a hand-written one with the reference appended, or the generated one.</summary>
    HelpTopic? ForType(string typeKey);

    /// <summary>
    /// F1 on a symbol in code: the topic of the type whose script handle class has this full name
    /// (nested classes joined with <c>.</c>), e.g. <c>ObjectWorld.Core.Handles.LabelObject</c>. Null for none.
    /// </summary>
    HelpTopic? ForHandleType(string handleTypeName) => null;

    /// <summary>Topics containing every query term (prefixes count), best first.</summary>
    IReadOnlyList<HelpHit> Search(string query, int max = 20);

    /// <summary>The whole help as one Markdown document with a table of contents.</summary>
    string All();
}

/// <summary>
/// Collects help lazily: nothing is read until a member is first used. A provider that throws, returns
/// duplicate IDs or breaks the ID rules is logged and its topics skipped; it never breaks help.
/// </summary>
public sealed class HelpCatalog : IHelp
{
    /// <summary>The top of the tree, in this order; other first segments follow alphabetically.</summary>
    public static readonly IReadOnlyList<string> RootOrder = ["Getting started", "The shell", "Scripting", "Built-in types", "Extensions"];

    /// <summary>ID prefixes only the host may use.</summary>
    public static readonly IReadOnlyList<string> ReservedPrefixes = ["start/", "shell/", "scripting/", "types/"];

    private readonly Lazy<State> _state;

    /// <param name="hostProviders">The host's own topics (shell, scripting, built-in types); their IDs must use a reserved prefix.</param>
    /// <param name="extensionNames">Display names by extension ID, for the tree; the ID is used when absent.</param>
    public HelpCatalog(
        ExtensionCatalog extensions,
        IEnumerable<IHelpProvider>? hostProviders = null,
        IReadOnlyDictionary<string, string>? extensionNames = null,
        DiagnosticsLog? diagnostics = null)
    {
        var hosts = hostProviders?.ToList() ?? [];
        _state = new Lazy<State>(() => Build(extensions, hosts, extensionNames ?? new Dictionary<string, string>(), diagnostics));
    }

    public IReadOnlyList<HelpTopic> Topics => _state.Value.Topics;

    public HelpTopic? Get(string id) => _state.Value.ById.GetValueOrDefault(id);

    public HelpTopic? ForType(string typeKey) => _state.Value.ByType.GetValueOrDefault(typeKey);

    public HelpTopic? ForHandleType(string handleTypeName) =>
        _state.Value.ByHandle.GetValueOrDefault(handleTypeName) is { } typeKey ? ForType(typeKey) : null;

    public IReadOnlyList<HelpHit> Search(string query, int max = 20) => _state.Value.Index.Search(query, max);

    public string All() => HelpExport.All(Topics);

    private sealed record State(
        IReadOnlyList<HelpTopic> Topics,
        Dictionary<string, HelpTopic> ById,
        Dictionary<string, HelpTopic> ByType,
        Dictionary<string, string> ByHandle,
        HelpSearchIndex Index);

    private static State Build(ExtensionCatalog extensions, List<IHelpProvider> hosts, IReadOnlyDictionary<string, string> names, DiagnosticsLog? diagnostics)
    {
        var topics = new List<HelpTopic>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string ExtensionName(string id) => names.GetValueOrDefault(id) ?? id;

        void Collect(IHelpProvider provider, string? extensionId)
        {
            var source = extensionId ?? "the host";
            List<HelpTopic> batch;
            try
            {
                batch = [.. provider.GetTopics()];
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var topic in batch)
                {
                    if (topic is null || string.IsNullOrWhiteSpace(topic.Id) || topic.Markdown is null || topic.Title is null)
                        throw new InvalidDataException("a topic has no ID, title or Markdown");
                    var allowed = extensionId is null
                        ? ReservedPrefixes.Any(p => topic.Id.StartsWith(p, StringComparison.Ordinal))
                        : topic.Id.StartsWith(extensionId + "/", StringComparison.Ordinal);
                    if (!allowed)
                        throw new InvalidDataException(extensionId is null
                            ? $"topic '{topic.Id}' must start with one of {string.Join(", ", ReservedPrefixes)}"
                            : $"topic '{topic.Id}' must start with '{extensionId}/'");
                    if (!seen.Add(topic.Id) || ids.Contains(topic.Id))
                        throw new InvalidDataException($"duplicate topic ID '{topic.Id}'");
                }
            }
            catch (Exception ex)
            {
                diagnostics?.Log(DiagnosticSeverity.Warning, "Help", $"Help from {source} was skipped: {(ex is InvalidDataException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}")}");
                return;
            }
            foreach (var topic in batch)
            {
                ids.Add(topic.Id);
                topics.Add(topic.Path is { Count: > 0 } || extensionId is null ? topic : topic with { Path = ["Extensions", ExtensionName(extensionId)] });
            }
        }

        foreach (var provider in hosts)
            Collect(provider, null);
        foreach (var (extensionId, provider) in extensions.HelpProviders)
            Collect(provider, extensionId);

        // The generated reference: appended to the first hand-written topic that names the type, else its own topic.
        var byType = new Dictionary<string, HelpTopic>(StringComparer.Ordinal);
        var registry = extensions.CreateTypeRegistry();
        foreach (var type in registry.All.Where(t => !t.IsPlaceholder).OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            var reference = TypeReference.Markdown(type, extensions.ActionsFor(type.Key), extensions.Handles.TryGetHandleType(type.Key, out var handle) ? handle : null);
            var index = topics.FindIndex(t => t.TypeKeys?.Contains(type.Key) == true);
            if (index >= 0)
            {
                var topic = topics[index];
                topics[index] = topic with { Markdown = $"{topic.Markdown.TrimEnd()}\n\n## Reference{(topic.TypeKeys!.Count > 1 ? $": {type.DisplayName}" : "")}\n\n{reference}" };
                continue;
            }
            var id = $"types/{type.Key}";
            if (!ids.Add(id))
                continue; // a host topic already took the ID without naming the type; keep the hand-written one
            var owner = registry.OwnerOf(type.Key);
            topics.Add(new HelpTopic(
                id, type.DisplayName, $"# {type.DisplayName}\n\n{reference}",
                owner is null ? ["Built-in types"] : ["Extensions", ExtensionName(owner.ExtensionId)],
                Keywords: [type.Key, .. type.Category is null ? Array.Empty<string>() : [type.Category]],
                TypeKeys: [type.Key],
                Order: 1000));
        }

        var ordered = topics.OrderBy(t => t, TreeOrder.Instance).ToList();
        var byId = ordered.ToDictionary(t => t.Id, StringComparer.Ordinal);
        foreach (var topic in ordered)
            foreach (var key in topic.TypeKeys ?? [])
                byType.TryAdd(key, topic);
        var byHandle = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (typeKey, handleType) in extensions.Handles.HandleTypes)
            if (handleType.FullName is { } name)
                byHandle.TryAdd(name.Replace('+', '.'), typeKey);
        return new State(ordered, byId, byType, byHandle, new HelpSearchIndex(ordered));
    }

    /// <summary>Tree order: root groups as in <see cref="RootOrder"/>, then path, order and title.</summary>
    internal sealed class TreeOrder : IComparer<HelpTopic>
    {
        public static readonly TreeOrder Instance = new();

        private static int Rank(string segment) => RootOrder.IndexOf(segment) is var i and >= 0 ? i : RootOrder.Count;

        public int Compare(HelpTopic? x, HelpTopic? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var px = x.Path ?? [];
            var py = y.Path ?? [];
            for (var i = 0; i < Math.Min(px.Count, py.Count); i++)
            {
                var c = i == 0 ? Rank(px[0]).CompareTo(Rank(py[0])) : 0;
                if (c == 0) c = StringComparer.OrdinalIgnoreCase.Compare(px[i], py[i]);
                if (c != 0) return c;
            }
            var byDepth = px.Count.CompareTo(py.Count); // a group's own topics come before its subgroups
            if (byDepth != 0) return byDepth;
            var byOrder = x.Order.CompareTo(y.Order);
            if (byOrder != 0) return byOrder;
            var byTitle = StringComparer.OrdinalIgnoreCase.Compare(x.Title, y.Title);
            return byTitle != 0 ? byTitle : StringComparer.Ordinal.Compare(x.Id, y.Id);
        }
    }
}

internal static class IListExtensions
{
    public static int IndexOf<T>(this IReadOnlyList<T> list, T item)
    {
        for (var i = 0; i < list.Count; i++)
            if (EqualityComparer<T>.Default.Equals(list[i], item))
                return i;
        return -1;
    }
}

/// <summary>The reference part of a type's topic, generated from its definition so it can't drift from the code.</summary>
public static class TypeReference
{
    /// <param name="handleType">The script handle class, whose public members are listed with their XML summaries.</param>
    public static string Markdown(ObjectTypeDefinition type, IReadOnlyList<Extensibility.ObjectActionDefinition>? actions = null, Type? handleType = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(type.Description))
            sb.Append(type.Description.Trim()).Append("\n\n");
        sb.Append($"Type key: `{type.Key}`");
        if (type.Category is not null)
            sb.Append($" · Category: {type.Category}");
        sb.Append(type.IsVisual ? " · Visual" : " · Nonvisual").Append("\n\n");

        if (type.Properties.Count > 0)
        {
            sb.Append("| Property | Kind | Default | Allowed values | Description |\n|---|---|---|---|---|\n");
            foreach (var p in type.Properties.Values)
            {
                var allowed = string.Join("; ", new[] { p.Rule, p.AllowNull ? "may be null" : null, p.Secret ? "a secret's name" : null }.Where(s => s is not null));
                sb.Append($"| `{p.Name}` | {p.Kind} | {Cell(Default(p))} | {Cell(allowed)} | {Cell(p.Description ?? "")} |\n");
            }
            sb.Append('\n');
        }
        if (type.BehaviorSlots.Length > 0)
        {
            sb.Append("**Behavior slots:** ").Append(string.Join(", ", type.BehaviorSlots.Select(s => $"`{s}`"))).Append("\n\n");
        }
        if (type.ReferenceSlots.Length > 0)
        {
            sb.Append("| Reference | Target | Description |\n|---|---|---|\n");
            foreach (var slot in type.ReferenceSlots)
            {
                var target = string.Join(", ", slot.TargetTypes.Select(t => $"`{t}`").Concat(slot.TargetCapability is null ? [] : [$"anything that is a {slot.TargetCapability}"]));
                sb.Append($"| `{slot.Name}` | {Cell(target.Length == 0 ? "any object" : target)} | {Cell(slot.Description ?? "")} |\n");
            }
            sb.Append('\n');
        }
        if (actions is { Count: > 0 })
            sb.Append("**Inspector actions:** ").Append(string.Join(", ", actions.Select(a => a.Label))).Append("\n\n");
        if (handleType is not null)
            sb.Append(Documentation.HandleMembers.Markdown(handleType)).Append('\n');
        return sb.ToString().TrimEnd() + "\n";
    }

    private static string Default(PropertyDefinition p)
    {
        if (p.DefaultValue.IsNull)
            return "null";
        var text = p.DefaultValue.ToString() ?? "";
        return text.Length == 0 ? "(empty)" : $"`{(text.Length > 40 ? text[..40] + "…" : text).Replace("`", "'")}`";
    }

    private static string Cell(string text) => text.ReplaceLineEndings(" ").Replace("|", "\\|");
}
