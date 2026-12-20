using System.Collections.ObjectModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Desktop.ViewModels;

/// <param name="TypeName">The type's display name, e.g. "SQL Server query".</param>
/// <param name="Icon">Icon name from the shell's set.</param>
public sealed record ExplorerNode(ObjectId Id, string TypeKey, string? Name, int Depth, string TypeName = "", string Icon = "Cube")
{
    /// <summary>The name of a shared code file (Spec 13), whose row isn't an object; otherwise null.</summary>
    public string? CodeFile { get; init; }

    /// <summary>Whether the row stands for an object, rather than a code file.</summary>
    public bool IsObject => CodeFile is null && Group is null;

    /// <summary>Containers with children (spec 6 §2) show a chevron.</summary>
    public bool IsExpandable { get; init; }

    public bool IsExpanded { get; init; } = true;

    /// <summary>All descendants, shown while collapsed.</summary>
    public int DescendantCount { get; init; }

    /// <summary>" (12)" on a collapsed row, otherwise empty.</summary>
    public string CountSuffix => Group is null && IsExpandable && !IsExpanded ? $" ({DescendantCount})" : "";

    public string Display => (Name is null ? TypeName : $"{Name}  ({TypeName})") + CountSuffix;

    /// <summary>The key the collapsed state is kept by: the object's ID.</summary>
    public string ExpandKey => Group is { } group ? "group:" + group : CodeFile is { } file ? "code:" + file : Id.ToString();

    /// <summary>For a group row (Spec 39 §3), the type key its objects share; otherwise null. A group isn't an object and can't be selected.</summary>
    public string? Group { get; init; }

    public static ExplorerNode ForCodeFile(string name) => new(default, "", name, 0, "Code file", Icon: "Code") { CodeFile = name };
}

/// <summary>The explorer's tabs (Spec 39): the visual tree, data, documents, logic, apps, and the rest (hidden while empty).</summary>
public enum ExplorerTab
{
    Objects,
    Data,
    Documents,
    Logic,
    Apps,
    Other,
}

/// <summary>Which tab a type's objects are listed in, and how remembered tab names are read.</summary>
public static class ExplorerTabs
{
    /// <summary>The old <c>Queries</c> tab is now Data; an unknown name is Objects.</summary>
    public static ExplorerTab Parse(string? name) =>
        name == "Queries" ? ExplorerTab.Data : Enum.TryParse<ExplorerTab>(name, out var tab) && Enum.IsDefined(tab) ? tab : ExplorerTab.Objects;

    /// <summary>Built-in types by key; extensions set <see cref="Core.Schema.ObjectTypeDefinition.ExplorerTab"/> on their own.</summary>
    public static readonly IReadOnlyDictionary<string, string> BuiltIn = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Core.Schema.TypeKeys.Document] = "documents",
        [Core.Schema.TypeKeys.TextTable] = "documents",
        [Core.Schema.TypeKeys.StateTable] = "documents",
        [Core.Schema.TypeKeys.Counter] = "logic",
        [Core.Schema.TypeKeys.Variable] = "logic",
        [Core.Schema.TypeKeys.Queue] = "logic",
        [Core.Schema.TypeKeys.App] = "apps",
    };

    /// <summary>The tab for a nonvisual type: its own value, the built-in table, connections and queries by their ribbon group, else Other.</summary>
    public static ExplorerTab For(Core.Schema.ObjectTypeDefinition type)
    {
        var name = type.ExplorerTab ?? (BuiltIn.TryGetValue(type.Key, out var known) ? known : null);
        return name switch
        {
            "data" => ExplorerTab.Data,
            "documents" => ExplorerTab.Documents,
            "logic" => ExplorerTab.Logic,
            "apps" => ExplorerTab.Apps,
            _ => RibbonGroups.For(type) is RibbonGroups.Connections or RibbonGroups.Queries ? ExplorerTab.Data : ExplorerTab.Other,
        };
    }
}

/// <summary>Where a dragged row lands relative to the row under the pointer (spec 6 §5).</summary>
public enum ExplorerDropPosition
{
    Before,
    Into,
    After,
}

/// <summary>
/// Lists the world's objects (spec 1 §5, spec 39) in tabs: Objects (visual objects in their
/// containment tree and z-order), Data, Documents, Logic (with the shared code files), Apps and Other
/// (hidden while empty). Outside Objects, objects are grouped under a node per type. The world root and the desktop are not listed.
/// Containers collapse (spec 6); a search term switches the current tab to a flat list matched
/// against name, type and ID, which ignores the collapsed state.
/// </summary>
public sealed class ExplorerViewModel : ObservableObject
{
    /// <summary>With this many objects or more in a tab, its groups start collapsed (Spec 39 §3).</summary>
    public const int CrowdedTab = 30;

    private readonly ShellViewModel _shell;
    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
    // From the last Rebuild: each row's parent row key (none for the top of a tab), and every
    // expandable key, hidden or not.
    private readonly Dictionary<string, string> _parents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandable = new(StringComparer.Ordinal);
    private readonly Dictionary<ExplorerTab, HashSet<string>> _expandableByTab = [];
    private readonly Dictionary<ObjectId, ExplorerTab> _tabOf = [];
    private readonly Dictionary<ExplorerTab, int> _totals = [];
    private readonly Dictionary<ExplorerTab, int> _matches = [];
    private readonly HashSet<string> _expandedGroups = new(StringComparer.Ordinal);
    private string _searchText = "";
    private ExplorerTab _selectedTab;
    private bool _comfortable;
    private bool _restoring;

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
            {
                Reveal(id);
                if (_tabOf.TryGetValue(id, out var tab))
                    SelectedTab = tab; // the object's own tab, so its row shows
            }
        };
        Rebuild();
    }

    /// <summary>The current tab's rows, in display order.</summary>
    public ObservableCollection<ExplorerNode> Nodes { get; } = [];

    /// <summary>Just the objects, without code files.</summary>
    public IEnumerable<ExplorerNode> ObjectNodes => Nodes.Where(n => n.IsObject);

    /// <summary>Taller rows with the type on the right (Spec 27 §2); compact is the default.</summary>
    public bool Comfortable
    {
        get => _comfortable;
        set => SetField(ref _comfortable, value);
    }

    /// <summary>Where the view is scrolled to, as last reported by it; kept so it can be remembered.</summary>
    public double ScrollOffset { get; set; }

    /// <summary>Asks the view to scroll to an offset, e.g. the one remembered for the world just opened.</summary>
    public event EventHandler<double>? ScrollRequested;

    /// <summary>Switches tab and scroll without it counting as a user change (remembered state being restored).</summary>
    public void RestoreView(ExplorerTab tab, double scroll)
    {
        ScrollOffset = scroll;
        _restoring = true;
        try { SelectedTab = tab; }
        finally { _restoring = false; }
        ScrollRequested?.Invoke(this, scroll);
    }

    /// <summary>Raised when the user (or a selection) changes the tab, but not when one is restored.</summary>
    public event EventHandler? TabChanged;

    public ExplorerTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetField(ref _selectedTab, value))
            {
                Rebuild();
                if (!_restoring)
                {
                    ScrollOffset = 0; // a tab starts at its top
                    TabChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
    }

    /// <summary>The tab's name and count; while searching, the count is the matches in that tab.</summary>
    public string TabLabel(ExplorerTab tab) => $"{tab} ({TabCount(tab)})";

    /// <summary>The count on a tab's badge: the matches while searching, otherwise everything in it.</summary>
    public int TabCount(ExplorerTab tab) => (IsSearching ? _matches : _totals).GetValueOrDefault(tab);

    /// <summary>The Other tab is hidden while it holds nothing.</summary>
    public bool IsTabVisible(ExplorerTab tab) => tab != ExplorerTab.Other || _totals.GetValueOrDefault(ExplorerTab.Other) > 0;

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
    /// The collapsed keys worth keeping: objects that still exist. IDs of deleted
    /// objects are dropped here, when the state is saved.
    /// </summary>
    public IReadOnlyList<string> CollapsedKeysToSave() =>
        [.. _collapsed.Where(k => _expandable.Contains(k)).Concat(_expandedGroups.Where(k => _expandable.Contains(k)).Select(k => OpenPrefix + k)).Order(StringComparer.Ordinal)];

    /// <summary>Groups opened in a crowded tab (where groups start closed) are remembered as <c>open:group:…</c> next to the collapsed keys.</summary>
    private const string OpenPrefix = "open:";

    /// <summary>Replaces the collapsed state, e.g. with the one remembered for this world.</summary>
    public void RestoreCollapsed(IEnumerable<string> keys)
    {
        _collapsed.Clear();
        _expandedGroups.Clear();
        foreach (var key in keys)
        {
            if (key.StartsWith(OpenPrefix, StringComparison.Ordinal))
                _expandedGroups.Add(key[OpenPrefix.Length..]);
            else
                _collapsed.Add(key);
        }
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
        var key = node.ExpandKey;
        var changed = expanded ? _collapsed.Remove(key) : _collapsed.Add(key);
        if (node.Group is not null)
            changed |= expanded ? _expandedGroups.Add(key) : _expandedGroups.Remove(key);
        if (changed)
            Changed();
    }

    public void Toggle(ExplorerNode node) => SetExpanded(node, !node.IsExpanded);

    private IReadOnlyCollection<string> CurrentTabKeys => _expandableByTab.GetValueOrDefault(_selectedTab) ?? [];

    /// <summary>Collapses every container and group in the current tab (spec 6 §3, Spec 40.13); other tabs keep their state.</summary>
    public void CollapseAll()
    {
        var keys = CurrentTabKeys;
        var changed = false;
        foreach (var key in keys)
        {
            changed |= _collapsed.Add(key);
            changed |= _expandedGroups.Remove(key);
        }
        if (changed)
            Changed();
    }

    /// <summary>Expands every container and group in the current tab; other tabs keep their state.</summary>
    public void ExpandAll()
    {
        var keys = CurrentTabKeys;
        var changed = false;
        foreach (var key in keys)
        {
            changed |= _collapsed.Remove(key);
            if (key.StartsWith("group:", StringComparison.Ordinal))
                changed |= _expandedGroups.Add(key);
        }
        if (changed)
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
        return index >= 0 && index + 1 < Nodes.Count && Nodes[index + 1] is { } next && next.Depth == node.Depth + 1
            ? next
            : null;
    }

    /// <summary>
    /// The ← key: collapses an expanded row, or returns its parent for a collapsed or childless one.
    /// An object at the top of a tab has no parent to move to.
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
            ? Nodes.FirstOrDefault(n => n.ExpandKey == parent)
            : null;
    }

    /// <summary>Expands the collapsed ancestors of an object selected elsewhere, so its row shows.</summary>
    public void Reveal(ObjectId id)
    {
        if (_collapsed.RemoveWhere(Ancestors(id.ToString()).Contains) > 0)
            Changed();
    }

    /// <summary>Only visual objects' rows can be dragged; nonvisual objects can't.</summary>
    public bool CanDrag(ExplorerNode node) =>
        node.IsObject && !IsSearching && _shell.World.Types.TryGet(node.TypeKey, out var type) && type.IsVisual;

    /// <summary>
    /// The command a drop would run, or null for a refused drop: onto a container's row (or the empty part of the Objects tab)
    /// reparents, between rows reorders among the target's siblings. Refused: anything that isn't
    /// draggable, a container into itself or its descendants, and anything the new parent's
    /// <c>Accepts</c> rejects.
    /// </summary>
    public ReparentCommand? PlanDrop(ExplorerNode source, ExplorerNode target, ExplorerDropPosition position)
    {
        if (!CanDrag(source) || target.CodeFile is not null || source.Id == target.Id)
            return null;
        var world = _shell.World;
        ObjectId parentId;
        int? index;
        if (position == ExplorerDropPosition.Into)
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

    /// <summary>Moves a dragged object to the end of the screen, e.g. when dropped on the empty part of the Objects tab.</summary>
    public bool DropOnScreen(ExplorerNode source)
    {
        var world = _shell.World;
        if (!CanDrag(source) || !world.Types.TryGet(world.GetSnapshot(world.DesktopId).TypeKey, out var desktopType) ||
            !world.Types.TryGet(source.TypeKey, out var sourceType) || !desktopType.Accepts(sourceType) ||
            world.GetSnapshot(source.Id).ParentId == world.DesktopId)
            return false;
        var succeeded = _shell.Run(new ReparentCommand(source.Id, world.DesktopId, null)).Succeeded;
        if (succeeded)
            _shell.SelectedId = source.Id;
        return succeeded;
    }

    public void Rebuild()
    {
        var snapshot = _shell.World.CaptureSnapshot();
        var term = _searchText.Trim();

        // The trees are always built, so the parents, expandable keys and counts stay current
        // while searching.
        _parents.Clear();
        _expandable.Clear();
        _expandableByTab.Clear();
        _tabOf.Clear();
        var tabs = Enum.GetValues<ExplorerTab>().ToDictionary(t => t, _ => new List<ExplorerNode>());
        foreach (var child in snapshot.Objects[snapshot.DesktopId].Children)
            AddTree(snapshot, child, 0, ExplorerTab.Objects, "", tabs[ExplorerTab.Objects]);

        var top = snapshot.Objects[snapshot.RootId].Children
            .Where(id => id != snapshot.DesktopId)
            .Select(id => snapshot.Objects[id])
            .GroupBy(o => _shell.World.Types.TryGet(o.TypeKey, out var type) ? ExplorerTabs.For(type) : ExplorerTab.Other);
        foreach (var group in top)
            AddGrouped(snapshot, group.Key, group.ToList(), tabs[group.Key]);

        var files = snapshot.Root.Code.Select(f => ExplorerNode.ForCodeFile(f.Name)).OrderBy(f => f.CodeFile, StringComparer.OrdinalIgnoreCase).ToList();
        tabs[ExplorerTab.Logic].AddRange(files);

        _totals.Clear();
        _matches.Clear();
        foreach (var tab in tabs.Keys)
            _totals[tab] = _tabOf.Values.Count(t => t == tab) + (tab == ExplorerTab.Logic ? files.Count : 0);

        List<ExplorerNode> nodes;
        if (term.Length > 0)
        {
            var found = snapshot.Objects.Values
                .Where(o => o.Id != snapshot.RootId && o.Id != snapshot.DesktopId && _tabOf.ContainsKey(o.Id) && Matches(o, term))
                .OrderBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ThenBy(o => o.TypeKey, StringComparer.Ordinal)
                .ToList();
            var foundFiles = files.Where(f => f.CodeFile!.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var o in found)
                _matches[_tabOf[o.Id]] = _matches.GetValueOrDefault(_tabOf[o.Id]) + 1;
            _matches[ExplorerTab.Logic] = _matches.GetValueOrDefault(ExplorerTab.Logic) + foundFiles.Count;
            nodes = [.. found.Where(o => _tabOf[o.Id] == _selectedTab).Select(o => Node(o, 0)), .. _selectedTab == ExplorerTab.Logic ? foundFiles : []];
        }
        else
            nodes = tabs[_selectedTab];

        if (_selectedTab == ExplorerTab.Other && !IsTabVisible(ExplorerTab.Other))
        {
            // Other disappears when its last object leaves; show Objects instead.
            _selectedTab = ExplorerTab.Objects;
            nodes = tabs[ExplorerTab.Objects];
            OnPropertyChanged(nameof(SelectedTab));
        }

        OnPropertyChanged(nameof(TabLabel));

        // Skip churn when nothing visible changed, so list selection in the view is not reset.
        if (nodes.SequenceEqual(Nodes))
            return;
        Nodes.Clear();
        foreach (var node in nodes)
            Nodes.Add(node);
    }

    /// <summary>Lists a tab's top-level objects under a node per type, or directly when the tab holds one type only (Spec 39 §3).</summary>
    private void AddGrouped(WorldSnapshot snapshot, ExplorerTab tab, List<ObjectSnapshot> objects, List<ExplorerNode> into)
    {
        var byType = objects.GroupBy(o => o.TypeKey, StringComparer.Ordinal)
            .OrderBy(g => PluralName(g.Key), StringComparer.OrdinalIgnoreCase)
            .ToList();
        var crowded = objects.Count >= CrowdedTab;
        foreach (var group in byType)
        {
            var ordered = group.OrderBy(o => o.Name ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(o => o.Id.ToString(), StringComparer.Ordinal).ToList();
            if (byType.Count == 1)
            {
                foreach (var o in ordered)
                    AddTree(snapshot, o.Id, 0, tab, "", into);
                continue;
            }
            var key = "group:" + group.Key;
            var expanded = !_collapsed.Contains(key) && (!crowded || _expandedGroups.Contains(key));
            var header = new ExplorerNode(default, "", null, 0, $"{PluralName(group.Key)} ({ordered.Count})", Icon: GroupIcon(group.Key))
            {
                Group = group.Key,
                IsExpandable = true,
                IsExpanded = expanded,
            };
            MarkExpandable(tab, key);
            _parents.Remove(key);
            into.Add(header);
            var children = expanded ? into : new List<ExplorerNode>();
            foreach (var o in ordered)
                AddTree(snapshot, o.Id, 1, tab, key, children);
        }
    }

    private void MarkExpandable(ExplorerTab tab, string key)
    {
        _expandable.Add(key);
        if (!_expandableByTab.TryGetValue(tab, out var keys))
            _expandableByTab[tab] = keys = new HashSet<string>(StringComparer.Ordinal);
        keys.Add(key);
    }

    private string GroupIcon(string typeKey) => _shell.World.Types.TryGet(typeKey, out var type) ? RibbonGroups.IconFor(type) : "Cube";

    /// <summary>The type's display name in the plural, for a group row.</summary>
    private string PluralName(string typeKey)
    {
        var name = TypeName(typeKey);
        return name.EndsWith('s') ? name : name.EndsWith('y') && name.Length > 1 && !"aeiou".Contains(name[^2]) ? name[..^1] + "ies" : name + "s";
    }

    private string TypeName(string typeKey) => _shell.World.Types.TryGet(typeKey, out var type) ? type.DisplayName : typeKey;

    private ExplorerNode Node(ObjectSnapshot obj, int depth) =>
        new(obj.Id, obj.TypeKey, obj.Name, depth, TypeName(obj.TypeKey), Icon: _shell.World.Types.TryGet(obj.TypeKey, out var type) ? RibbonGroups.IconFor(type) : "Cube");

    private bool Matches(ObjectSnapshot obj, string term) =>
        (obj.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
        obj.TypeKey.Contains(term, StringComparison.OrdinalIgnoreCase) ||
        TypeName(obj.TypeKey).Contains(term, StringComparison.OrdinalIgnoreCase) ||
        obj.Id.ToString().Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds the object and, unless it is collapsed, its descendants; returns how many descendants it has.</summary>
    private int AddTree(WorldSnapshot snapshot, ObjectId id, int depth, ExplorerTab tab, string parentKey, List<ExplorerNode> into)
    {
        var obj = snapshot.Objects[id];
        var expandable = obj.Children.Length > 0 && _shell.World.Types.TryGet(obj.TypeKey, out var type) && type.IsContainer;
        var node = Node(obj, depth) with { IsExpandable = expandable };
        _tabOf[id] = tab;
        if (parentKey.Length > 0)
            _parents[node.ExpandKey] = parentKey;
        else
            _parents.Remove(node.ExpandKey);
        if (expandable)
            MarkExpandable(tab, node.ExpandKey);
        var expanded = !expandable || !_collapsed.Contains(node.ExpandKey);
        var index = into.Count;
        into.Add(node);
        var children = expanded ? into : new List<ExplorerNode>();
        var count = 0;
        foreach (var child in obj.Children)
            count += 1 + AddTree(snapshot, child, depth + 1, tab, node.ExpandKey, children);
        into[index] = node with { IsExpanded = expanded, DescendantCount = count };
        return count;
    }
}
