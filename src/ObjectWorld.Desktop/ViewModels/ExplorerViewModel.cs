using System.Collections.ObjectModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Desktop.ViewModels;

/// <param name="TypeName">The type's display name, e.g. "SQL Server query".</param>
/// <param name="Header">Set for group headings ("Screen", "Connections", …), which are not objects.</param>
/// <param name="Icon">Icon name from the shell's set.</param>
public sealed record ExplorerNode(ObjectId Id, string TypeKey, string? Name, int Depth, string TypeName = "", string? Header = null, string Icon = "Cube")
{
    public bool IsHeader => Header is not null;

    /// <summary>The name of a shared code file (Spec 13), whose row isn't an object; otherwise null.</summary>
    public string? CodeFile { get; init; }

    /// <summary>Whether the row stands for an object, rather than a heading or a code file.</summary>
    public bool IsObject => !IsHeader && CodeFile is null;

    /// <summary>Group headings and containers with children (spec 6 §2) show a chevron.</summary>
    public bool IsExpandable { get; init; }

    public bool IsExpanded { get; init; } = true;

    /// <summary>All descendants (a heading's: everything in its group), shown while collapsed.</summary>
    public int DescendantCount { get; init; }

    /// <summary>" (12)" on a collapsed row, otherwise empty.</summary>
    public string CountSuffix => IsExpandable && !IsExpanded ? $" ({DescendantCount})" : "";

    public string Display => (Header ?? (Name is null ? TypeName : $"{Name}  ({TypeName})")) + CountSuffix;

    /// <summary>The key the collapsed state is kept by: the heading's name, or the object's ID.</summary>
    public string ExpandKey => Header is { } header ? "#" + header : CodeFile is { } file ? "code:" + file : Id.ToString();

    public static ExplorerNode Heading(string text) => new(default, "", null, 0, "", text);

    public static ExplorerNode ForCodeFile(string name) => new(default, "", name, 0, "Code file", Icon: "Code") { CodeFile = name };
}

/// <summary>Where a dragged row lands relative to the row under the pointer (spec 6 §5).</summary>
public enum ExplorerDropPosition
{
    Before,
    Into,
    After,
}

/// <summary>
/// Lists the world's objects (spec 1 §5): visual objects under "Screen" in their containment tree
/// and z-order, then nonvisual ones under Connections, Queries and Other. The world root and the
/// desktop are not listed. Headings and containers collapse (spec 6); a search term switches to a
/// flat list matched against name, type and ID, which ignores the collapsed state.
/// </summary>
public sealed class ExplorerViewModel : ObservableObject
{
    public const string Screen = "Screen";
    public const string Connections = RibbonGroups.Connections;
    public const string Queries = RibbonGroups.Queries;
    public const string Other = "Other";
    public const string SharedCode = "Shared code";

    private readonly ShellViewModel _shell;
    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
    // From the last Rebuild: each row's parent row key (objects at the top of a group: the heading),
    // and every expandable key, hidden or not.
    private readonly Dictionary<string, string> _parents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandable = new(StringComparer.Ordinal);
    private string _searchText = "";

    public ExplorerViewModel(ShellViewModel shell)
    {
        _shell = shell;
        shell.WorldChanged += (_, change) =>
        {
            if (change.Kind is not (WorldChangeKind.PropertiesChanged or WorldChangeKind.ReferencesChanged or WorldChangeKind.BehaviorsChanged))
                Rebuild();
        };
        shell.WorldReplaced += (_, _) =>
        {
            _collapsed.Clear(); // the new world's state is restored by whoever keeps it
            Rebuild();
        };
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedId) && shell.SelectedId is { } id)
                Reveal(id);
        };
        Rebuild();
    }

    /// <summary>Headings and objects, in display order.</summary>
    public ObservableCollection<ExplorerNode> Nodes { get; } = [];

    /// <summary>Just the objects, without headings.</summary>
    public IEnumerable<ExplorerNode> ObjectNodes => Nodes.Where(n => n.IsObject);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? ""))
                Rebuild();
        }
    }

    /// <summary>
    /// Keys (<see cref="ExplorerNode.ExpandKey"/>) of the collapsed rows. Collapsing is view state
    /// only: no command, no undo entry, no unsaved change.
    /// </summary>
    public IReadOnlyCollection<string> CollapsedKeys => _collapsed;

    public bool IsSearching => _searchText.Trim().Length > 0;

    /// <summary>Raised when the user collapses or expands rows (not when the world changes).</summary>
    public event EventHandler? CollapsedChanged;

    /// <summary>
    /// The collapsed keys worth keeping: headings, and objects that still exist. IDs of deleted
    /// objects are dropped here, when the state is saved.
    /// </summary>
    public IReadOnlyList<string> CollapsedKeysToSave() =>
        [.. _collapsed.Where(k => k.StartsWith('#') || _parents.ContainsKey(k)).Order(StringComparer.Ordinal)];

    /// <summary>Replaces the collapsed state, e.g. with the one remembered for this world.</summary>
    public void RestoreCollapsed(IEnumerable<string> keys)
    {
        _collapsed.Clear();
        _collapsed.UnionWith(keys);
        Rebuild();
    }

    private void Changed()
    {
        Rebuild();
        CollapsedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetExpanded(ExplorerNode node, bool expanded)
    {
        if (!node.IsExpandable)
            return;
        if (expanded ? _collapsed.Remove(node.ExpandKey) : _collapsed.Add(node.ExpandKey))
            Changed();
    }

    public void Toggle(ExplorerNode node) => SetExpanded(node, !node.IsExpanded);

    /// <summary>Collapses every heading and container (spec 6 §3).</summary>
    public void CollapseAll()
    {
        var before = _collapsed.Count;
        _collapsed.UnionWith(_expandable);
        if (_collapsed.Count != before)
            Changed();
    }

    public void ExpandAll()
    {
        if (_collapsed.Count == 0)
            return;
        _collapsed.Clear();
        Changed();
    }

    /// <summary>The keypad * key: expands the row and everything under it.</summary>
    public void ExpandSubtree(ExplorerNode node)
    {
        var key = node.ExpandKey;
        if (_collapsed.RemoveWhere(k => k == key || Ancestors(k).Contains(key)) > 0)
            Changed();
    }

    /// <summary>
    /// The → key: expands a collapsed row, or returns the first child of an expanded one so the
    /// caller can move the selection there.
    /// </summary>
    public ExplorerNode? ExpandOrFirstChild(ExplorerNode node)
    {
        if (!node.IsExpandable || IsSearching)
            return null;
        if (!node.IsExpanded)
        {
            SetExpanded(node, true);
            return null;
        }
        var index = Nodes.IndexOf(node);
        return index >= 0 && index + 1 < Nodes.Count && Nodes[index + 1] is { IsHeader: false } next && (node.IsHeader || next.Depth == node.Depth + 1)
            ? next
            : null;
    }

    /// <summary>
    /// The ← key: collapses an expanded row, or returns its parent for a collapsed or childless one.
    /// Headings aren't selectable, so an object at the top of a group has no parent to move to.
    /// </summary>
    public ExplorerNode? CollapseOrParent(ExplorerNode node)
    {
        if (IsSearching)
            return null;
        if (node.IsExpandable && node.IsExpanded)
        {
            SetExpanded(node, false);
            return null;
        }
        return _parents.TryGetValue(node.ExpandKey, out var parent)
            ? Nodes.FirstOrDefault(n => !n.IsHeader && n.ExpandKey == parent)
            : null;
    }

    /// <summary>Expands the collapsed ancestors of an object selected elsewhere, so its row shows.</summary>
    public void Reveal(ObjectId id)
    {
        if (_collapsed.RemoveWhere(Ancestors(id.ToString()).Contains) > 0)
            Changed();
    }

    /// <summary>Only visual objects' rows can be dragged; headings and nonvisual objects can't.</summary>
    public bool CanDrag(ExplorerNode node) =>
        node.IsObject && !IsSearching && _shell.World.Types.TryGet(node.TypeKey, out var type) && type.IsVisual;

    /// <summary>
    /// The command a drop would run, or null for a refused drop: onto a container's row (or Screen)
    /// reparents, between rows reorders among the target's siblings. Refused: anything that isn't
    /// draggable, a container into itself or its descendants, and anything the new parent's
    /// <c>Accepts</c> rejects.
    /// </summary>
    public ReparentCommand? PlanDrop(ExplorerNode source, ExplorerNode target, ExplorerDropPosition position)
    {
        if (!CanDrag(source) || target.CodeFile is not null || source.Id == target.Id && !target.IsHeader)
            return null;
        var world = _shell.World;
        ObjectId parentId;
        int? index;
        if (target.IsHeader)
        {
            if (target.Header != Screen)
                return null;
            parentId = world.DesktopId;
            index = null;
        }
        else if (position == ExplorerDropPosition.Into)
        {
            parentId = target.Id;
            index = null;
        }
        else
        {
            if (world.GetSnapshot(target.Id).ParentId is not { } parent)
                return null;
            parentId = parent;
            var siblings = world.GetSnapshot(parent).Children.Remove(source.Id);
            index = siblings.IndexOf(target.Id) + (position == ExplorerDropPosition.After ? 1 : 0);
        }

        if (!world.Types.TryGet(world.GetSnapshot(parentId).TypeKey, out var parentType) ||
            !world.Types.TryGet(source.TypeKey, out var sourceType) || !parentType.Accepts(sourceType))
            return null;
        if (parentId == source.Id || Ancestors(parentId.ToString()).Contains(source.ExpandKey))
            return null;
        var current = world.GetSnapshot(source.Id);
        if (current.ParentId == parentId && (index ?? world.GetSnapshot(parentId).Children.Length - 1) == world.GetSnapshot(parentId).Children.IndexOf(source.Id))
            return null; // dropped where it already is
        return new ReparentCommand(source.Id, parentId, index);
    }

    /// <summary>Runs a planned drop through the shell, so it is one undo step; false if it was refused.</summary>
    public bool Drop(ExplorerNode source, ExplorerNode target, ExplorerDropPosition position)
    {
        if (PlanDrop(source, target, position) is not { } command)
            return false;
        var succeeded = _shell.Run(command).Succeeded;
        if (succeeded)
            _shell.SelectedId = source.Id;
        return succeeded;
    }

    private HashSet<string> Ancestors(string key)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        while (_parents.TryGetValue(key, out var parent) && result.Add(parent))
            key = parent;
        return result;
    }

    public void Rebuild()
    {
        var snapshot = _shell.World.CaptureSnapshot();
        var nodes = new List<ExplorerNode>();
        var term = _searchText.Trim();

        // The tree is always built, so the parents and expandable keys stay current while searching.
        _parents.Clear();
        _expandable.Clear();
        {
            var screen = new List<ExplorerNode>();
            var count = 0;
            foreach (var child in snapshot.Objects[snapshot.DesktopId].Children)
                count += 1 + AddTree(snapshot, child, 0, "#" + Screen, screen);
            AddGroup(Screen, screen, count, nodes);

            var data = snapshot.Objects[snapshot.RootId].Children
                .Where(id => id != snapshot.DesktopId)
                .GroupBy(id => Bucket(snapshot.Objects[id].TypeKey))
                .ToDictionary(g => g.Key, g => g.ToList());
            foreach (var bucket in new[] { Connections, Queries, Other })
            {
                var group = new List<ExplorerNode>();
                count = 0;
                foreach (var id in data.GetValueOrDefault(bucket) ?? [])
                    count += 1 + AddTree(snapshot, id, 0, "#" + bucket, group);
                AddGroup(bucket, group, count, nodes);
            }

            var files = snapshot.Root.Code.Select(f => ExplorerNode.ForCodeFile(f.Name)).ToList();
            foreach (var file in files)
                _parents[file.ExpandKey] = "#" + SharedCode;
            AddGroup(SharedCode, files, files.Count, nodes);
        }
        if (term.Length > 0)
        {
            nodes.Clear();
            nodes.AddRange(snapshot.Objects.Values
                .Where(o => o.Id != snapshot.RootId && o.Id != snapshot.DesktopId && Matches(o, term))
                .OrderBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.TypeKey, StringComparer.Ordinal)
                .Select(o => Node(o, 0)));
            nodes.AddRange(snapshot.Root.Code
                .Where(f => f.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(f => ExplorerNode.ForCodeFile(f.Name)));
        }

        // Skip churn when nothing visible changed, so list selection in the view is not reset.
        if (nodes.SequenceEqual(Nodes))
            return;
        Nodes.Clear();
        foreach (var node in nodes)
            Nodes.Add(node);
    }

    private void AddGroup(string heading, List<ExplorerNode> group, int count, List<ExplorerNode> into)
    {
        if (group.Count == 0)
            return;
        var node = ExplorerNode.Heading(heading) with { IsExpandable = true, DescendantCount = count };
        _expandable.Add(node.ExpandKey);
        node = node with { IsExpanded = !_collapsed.Contains(node.ExpandKey) };
        into.Add(node);
        if (node.IsExpanded)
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

    /// <summary>Adds the object and, unless it is collapsed, its descendants; returns how many descendants it has.</summary>
    private int AddTree(WorldSnapshot snapshot, ObjectId id, int depth, string parentKey, List<ExplorerNode> into)
    {
        var obj = snapshot.Objects[id];
        var expandable = obj.Children.Length > 0 && _shell.World.Types.TryGet(obj.TypeKey, out var type) && type.IsContainer;
        var node = Node(obj, depth) with { IsExpandable = expandable };
        _parents[node.ExpandKey] = parentKey;
        if (expandable)
            _expandable.Add(node.ExpandKey);
        var expanded = !expandable || !_collapsed.Contains(node.ExpandKey);
        var index = into.Count;
        into.Add(node);
        var children = expanded ? into : new List<ExplorerNode>();
        var count = 0;
        foreach (var child in obj.Children)
            count += 1 + AddTree(snapshot, child, depth + 1, node.ExpandKey, children);
        into[index] = node with { IsExpanded = expanded, DescendantCount = count };
        return count;
    }
}
