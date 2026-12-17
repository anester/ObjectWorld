using System.Collections.ObjectModel;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One row of the Tools panel: a category, or a tool (a creatable type) under it.</summary>
public sealed record ToolNode(string Label, string? Icon, string? Description, ShellCommand? Command, string? Category)
{
    public bool IsCategory => Command is null;
}

/// <summary>
/// The Tools panel's tree (Spec 28 §1): every creatable type by category, in the ribbon's grouping
/// (<see cref="RibbonGroups.For"/>). A search term keeps the tools whose name, description or
/// category contains it. <see cref="Create"/> makes the object the way the ribbon's commands do.
/// </summary>
public sealed class ToolsTreeViewModel : ObservableObject, IDisposable
{
    private readonly RibbonViewModel _ribbon;
    private string _search = "";

    public ToolsTreeViewModel(RibbonViewModel ribbon)
    {
        _ribbon = ribbon;
        _ribbon.PropertyChanged += OnRibbonChanged;
        Rebuild();
    }

    /// <summary>Categories, each with its tools; empty categories are left out.</summary>
    public ObservableCollection<ToolNode> Categories { get; } = [];

    /// <summary>The tools of a category, in the tree's order.</summary>
    public IReadOnlyList<ToolNode> ToolsOf(string category) => _tools.GetValueOrDefault(category) ?? [];

    private readonly Dictionary<string, List<ToolNode>> _tools = new(StringComparer.Ordinal);

    public string SearchText
    {
        get => _search;
        set
        {
            if (SetField(ref _search, value ?? ""))
                Rebuild();
        }
    }

    public bool IsSearching => _search.Trim().Length > 0;

    /// <summary>Category order: the ribbon's fixed groups, Files, extension categories A to Z, then Other.</summary>
    public static (int, string) CategoryOrder(string category) =>
        category == RibbonGroups.Files ? (RibbonGroups.Order(RibbonGroups.Queries).Rank + 1, "")
        : RibbonGroups.Order(category) is var order && order.Rank == 50 ? (60, category)
        : order;

    /// <summary>Creates the object (selected, as the ribbon does); false if the command can't run.</summary>
    public async Task<bool> Create(ShellCommand command)
    {
        if (!command.IsEnabled)
            return false;
        await _ribbon.ExecuteAsync(command);
        return true;
    }

    /// <summary>
    /// The right-click menu of a tool row (Spec 33 §6): Create here (on the selected container, or the desktop) and Add to
    /// ribbon, with the sections as a submenu. For a category row (<paramref name="command"/> null), Add to ribbon only.
    /// </summary>
    public IReadOnlyList<MenuEntry> RowMenu(ShellCommand? command, string? category = null)
    {
        var entries = new List<MenuEntry>();
        if (command is not null)
            entries.Add(new("Create here", async () => { await Create(command); }, command.IsEnabled));
        var targets = new List<MenuEntry>
        {
            new("Ribbon", () => Do(() => _ = command is not null ? _ribbon.AddTool(command.Id) : _ribbon.AddCategory(category!))),
        };
        foreach (var section in _ribbon.Sections.Keys.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            var name = section;
            targets.Add(new($"Section: {name}", () => Do(() => _ = command is not null ? _ribbon.AddToSection(name, command.Id) : _ribbon.AddCategoryToSection(name, category!) > 0)));
        }
        entries.Add(new("Add to ribbon", Children: targets));
        return entries;
    }

    private static Task Do(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private void OnRibbonChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RibbonViewModel.Commands))
            Rebuild();
    }

    private void Rebuild()
    {
        var term = _search.Trim();
        _tools.Clear();
        Categories.Clear();
        var creatable = _ribbon.Commands.Where(c => c.Id.StartsWith("create:", StringComparison.Ordinal));
        foreach (var group in creatable.GroupBy(c => c.Group).OrderBy(g => CategoryOrder(g.Key)))
        {
            var tools = group
                .Where(c => term.Length == 0 || Matches(c, group.Key, term))
                .OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => new ToolNode(Name(c), c.Icon, c.Description, c, group.Key))
                .ToList();
            if (tools.Count == 0)
                continue;
            _tools[group.Key] = tools;
            Categories.Add(new ToolNode(group.Key, RibbonGroups.Icon(group.Key), null, null, group.Key));
        }
    }

    /// <summary>The type's name without the ribbon's "+ " prefix.</summary>
    public static string Name(ShellCommand command) => command.Label.StartsWith("+ ", StringComparison.Ordinal) ? command.Label[2..] : command.Label;

    private static bool Matches(ShellCommand command, string category, string term) =>
        Name(command).Contains(term, StringComparison.OrdinalIgnoreCase) ||
        (command.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
        category.Contains(term, StringComparison.OrdinalIgnoreCase);

    public void Dispose() => _ribbon.PropertyChanged -= OnRibbonChanged;
}
