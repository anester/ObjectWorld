using System.Collections.ObjectModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Desktop.ViewModels;

/// <param name="TypeName">The type's display name, e.g. "SQL Server query".</param>
/// <param name="Header">Set for group headings ("Screen", "Connections", …), which are not objects.</param>
/// <param name="Icon">Icon name from the shell's set.</param>
public sealed record ExplorerNode(ObjectId Id, string TypeKey, string? Name, int Depth, string TypeName = "", string? Header = null, string Icon = "Cube")
{
    public bool IsHeader => Header is not null;

    public string Display => Header ?? (Name is null ? TypeName : $"{Name}  ({TypeName})");

    public static ExplorerNode Heading(string text) => new(default, "", null, 0, "", text);
}

/// <summary>
/// Lists the world's objects (spec 1 §5): visual objects under "Screen" in their containment tree
/// and z-order, then nonvisual ones under Connections, Queries and Other. The world root and the
/// desktop are not listed. A search term switches to a flat list matched against name, type and ID.
/// </summary>
public sealed class ExplorerViewModel : ObservableObject
{
    public const string Screen = "Screen";
    public const string Connections = RibbonGroups.Connections;
    public const string Queries = RibbonGroups.Queries;
    public const string Other = "Other";

    private readonly ShellViewModel _shell;
    private string _searchText = "";

    public ExplorerViewModel(ShellViewModel shell)
    {
        _shell = shell;
        shell.WorldChanged += (_, change) =>
        {
            if (change.Kind is not (WorldChangeKind.PropertiesChanged or WorldChangeKind.ReferencesChanged or WorldChangeKind.BehaviorsChanged))
                Rebuild();
        };
        shell.WorldReplaced += (_, _) => Rebuild();
        Rebuild();
    }

    /// <summary>Headings and objects, in display order.</summary>
    public ObservableCollection<ExplorerNode> Nodes { get; } = [];

    /// <summary>Just the objects, without headings.</summary>
    public IEnumerable<ExplorerNode> ObjectNodes => Nodes.Where(n => !n.IsHeader);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? ""))
                Rebuild();
        }
    }

    public void Rebuild()
    {
        var snapshot = _shell.World.CaptureSnapshot();
        var nodes = new List<ExplorerNode>();
        var term = _searchText.Trim();

        if (term.Length == 0)
        {
            var screen = new List<ExplorerNode>();
            foreach (var child in snapshot.Objects[snapshot.DesktopId].Children)
                AddTree(snapshot, child, 0, screen);
            AddGroup(Screen, screen, nodes);

            var data = snapshot.Objects[snapshot.RootId].Children
                .Where(id => id != snapshot.DesktopId)
                .GroupBy(id => Bucket(snapshot.Objects[id].TypeKey))
                .ToDictionary(g => g.Key, g => g.ToList());
            foreach (var bucket in new[] { Connections, Queries, Other })
            {
                var group = new List<ExplorerNode>();
                foreach (var id in data.GetValueOrDefault(bucket) ?? [])
                    AddTree(snapshot, id, 0, group);
                AddGroup(bucket, group, nodes);
            }
        }
        else
        {
            nodes.AddRange(snapshot.Objects.Values
                .Where(o => o.Id != snapshot.RootId && o.Id != snapshot.DesktopId && Matches(o, term))
                .OrderBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.TypeKey, StringComparer.Ordinal)
                .Select(o => Node(o, 0)));
        }

        // Skip churn when nothing visible changed, so list selection in the view is not reset.
        if (nodes.SequenceEqual(Nodes))
            return;
        Nodes.Clear();
        foreach (var node in nodes)
            Nodes.Add(node);
    }

    private static void AddGroup(string heading, List<ExplorerNode> group, List<ExplorerNode> into)
    {
        if (group.Count == 0)
            return;
        into.Add(ExplorerNode.Heading(heading));
        into.AddRange(group);
    }

    /// <summary>Connections and queries by the ribbon's rule; every other nonvisual object is Other.</summary>
    private string Bucket(string typeKey) =>
        _shell.World.Types.TryGet(typeKey, out var type) && RibbonGroups.For(type) is var group && group is Connections or Queries ? group : Other;

    private string TypeName(string typeKey) => _shell.World.Types.TryGet(typeKey, out var type) ? type.DisplayName : typeKey;

    private ExplorerNode Node(ObjectSnapshot obj, int depth) =>
        new(obj.Id, obj.TypeKey, obj.Name, depth, TypeName(obj.TypeKey), Icon: _shell.World.Types.TryGet(obj.TypeKey, out var type) ? RibbonGroups.IconFor(type) : "Cube");

    private bool Matches(ObjectSnapshot obj, string term) =>
        (obj.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
        obj.TypeKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        TypeName(obj.TypeKey).Contains(term, StringComparison.OrdinalIgnoreCase) ||
        obj.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase);

    private void AddTree(WorldSnapshot snapshot, ObjectId id, int depth, List<ExplorerNode> into)
    {
        var obj = snapshot.Objects[id];
        into.Add(Node(obj, depth));
        foreach (var child in obj.Children)
            AddTree(snapshot, child, depth + 1, into);
    }
}
