using ObjectWorld.Extensibility.Help;
using ObjectWorld.Hosting.Help;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>A group or topic in the help tree. Groups have no topic.</summary>
public sealed class HelpTreeNode(string title, HelpTopic? topic)
{
    public string Title { get; } = title;
    public HelpTopic? Topic { get; } = topic;
    public List<HelpTreeNode> Children { get; } = [];
    public override string ToString() => Title;
}

/// <summary>
/// The help pane (spec 5 §5): the topic tree, search, the open topic and Back/Forward. The catalog is
/// only touched when the tree, a search or a topic is first needed, so startup stays cheap.
/// </summary>
public sealed class HelpViewModel(IHelp help, Func<string, bool>? openUrl = null) : ObservableObject
{
    /// <summary>Most entries kept in the Back list.</summary>
    public const int MaxHistory = 100;

    private readonly List<string> _back = [];
    private readonly List<string> _forward = [];
    private IReadOnlyList<HelpTreeNode>? _tree;
    private HelpTopic? _current;
    private string _query = "";
    private IReadOnlyList<HelpHit> _hits = [];

    public IHelp Help { get; } = help;

    /// <summary>The topic tree: Getting started, The shell, Scripting, Built-in types, Extensions → each extension.</summary>
    public IReadOnlyList<HelpTreeNode> Tree => _tree ??= BuildTree(Help.Topics);

    public HelpTopic? Current
    {
        get => _current;
        private set
        {
            if (SetField(ref _current, value))
                OnPropertyChanged(nameof(Markdown));
        }
    }

    /// <summary>The open topic's Markdown, or a short welcome when none is open.</summary>
    public string Markdown => _current?.Markdown ?? "# Help\n\nPick a topic on the left, or search above.";

    public string Query
    {
        get => _query;
        set
        {
            if (!SetField(ref _query, value ?? ""))
                return;
            Hits = string.IsNullOrWhiteSpace(_query) ? [] : Help.Search(_query, 30);
            OnPropertyChanged(nameof(IsSearching));
        }
    }

    public bool IsSearching => !string.IsNullOrWhiteSpace(_query);

    public IReadOnlyList<HelpHit> Hits
    {
        get => _hits;
        private set => SetField(ref _hits, value);
    }

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Opens a topic by ID, remembering the current one for Back. False when there is no such topic.</summary>
    public bool Open(string id)
    {
        if (Help.Get(id) is not { } topic)
            return false;
        Show(topic);
        return true;
    }

    /// <summary>F1 on an object: its type's topic. False (and nothing changes) when the type has none.</summary>
    public bool OpenForType(string typeKey) => Help.ForType(typeKey) is { } topic && Show(topic);

    /// <summary>F1 with nothing more specific: keeps the open topic, or opens the first one.</summary>
    public void OpenDefault()
    {
        if (_current is null && Help.Topics.Count > 0)
            Show(Help.Topics[0]);
    }

    /// <summary>
    /// F1 on a symbol in code (spec 4 §6): the topic of the first of <paramref name="typeNames"/> (full
    /// type names, best first) that is a handle class with help. False (and nothing changes) for none.
    /// </summary>
    public bool OpenForCode(IEnumerable<string> typeNames) =>
        typeNames.Select(Help.ForHandleType).FirstOrDefault(t => t is not null) is { } topic && Show(topic);

    /// <summary>F1 in a code editor away from a known symbol: the first scripting topic.</summary>
    public bool OpenScripting() =>
        Help.Topics.FirstOrDefault(t => t.Id.StartsWith("scripting/", StringComparison.Ordinal)) is { } topic && Show(topic);

    /// <summary>A link in a topic: <c>help:</c> opens a topic, http(s) goes to the browser rules; anything else does nothing.</summary>
    public bool FollowLink(string target)
    {
        if (target.StartsWith("help:", StringComparison.OrdinalIgnoreCase))
            return Open(target[5..]);
        return ShellViewModel.IsWebUrl(target, out _) && openUrl?.Invoke(target) == true;
    }

    public void GoBack() => Step(_back, _forward);
    public void GoForward() => Step(_forward, _back);

    private void Step(List<string> from, List<string> to)
    {
        while (from.Count > 0)
        {
            var id = from[^1];
            from.RemoveAt(from.Count - 1);
            if (Help.Get(id) is not { } topic)
                continue;
            if (_current is not null)
                to.Add(_current.Id);
            Current = topic;
            break;
        }
        NotifyHistory();
    }

    private bool Show(HelpTopic topic)
    {
        if (_current?.Id == topic.Id)
            return true;
        if (_current is not null)
        {
            _back.Add(_current.Id);
            if (_back.Count > MaxHistory)
                _back.RemoveAt(0);
        }
        _forward.Clear();
        Current = topic;
        NotifyHistory();
        return true;
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    /// <summary>Groups topics by their path; the catalog already returns them in tree order.</summary>
    public static IReadOnlyList<HelpTreeNode> BuildTree(IEnumerable<HelpTopic> topics)
    {
        var roots = new List<HelpTreeNode>();
        foreach (var topic in topics)
        {
            var level = roots;
            foreach (var segment in topic.Path ?? [])
            {
                var group = level.FirstOrDefault(n => n.Topic is null && n.Title == segment);
                if (group is null)
                {
                    group = new HelpTreeNode(segment, null);
                    level.Add(group);
                }
                level = group.Children;
            }
            level.Add(new HelpTreeNode(topic.Title, topic));
        }
        return roots;
    }
}
