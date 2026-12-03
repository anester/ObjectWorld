using System.Collections.ObjectModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Desktop.ViewModels;

public sealed record ExplorerNode(ObjectId Id, string TypeKey, string? Name, int Depth)
{
    public string Display => Name is null ? TypeKey : $"{Name}  ({TypeKey})";
}

/// <summary>
/// Lists the containment tree from the world root, which includes nonvisual objects.
/// A search term switches to a flat list matched against name, type key or ID.
/// </summary>
public sealed class ExplorerViewModel : ObservableObject
{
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

    public ObservableCollection<ExplorerNode> Nodes { get; } = [];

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
            AddTree(snapshot, snapshot.RootId, 0, nodes);
        }
        else
        {
            nodes.AddRange(snapshot.Objects.Values
                .Where(o => Matches(o, term))
                .OrderBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.TypeKey, StringComparer.Ordinal)
                .Select(o => new ExplorerNode(o.Id, o.TypeKey, o.Name, 0)));
        }

        // Skip churn when nothing visible changed, so list selection in the view is not reset.
        if (nodes.SequenceEqual(Nodes))
            return;
        Nodes.Clear();
        foreach (var node in nodes)
            Nodes.Add(node);
    }

    private static bool Matches(ObjectSnapshot obj, string term) =>
        (obj.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
        obj.TypeKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        obj.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase);

    private static void AddTree(WorldSnapshot snapshot, ObjectId id, int depth, List<ExplorerNode> into)
    {
        var obj = snapshot.Objects[id];
        into.Add(new ExplorerNode(obj.Id, obj.TypeKey, obj.Name, depth));
        foreach (var child in obj.Children)
            AddTree(snapshot, child, depth + 1, into);
    }
}
