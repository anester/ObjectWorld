using System.Collections.ObjectModel;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// One action the shell offers: a host action, creating a type, an extension panel or command.
/// The ribbons show it; favorites refer to it by <see cref="Id"/>. <see cref="IsEnabled"/> and
/// <see cref="IsChecked"/> are cached and updated by <see cref="Refresh"/>.
/// </summary>
public sealed class ShellCommand : ObservableObject
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Func<bool>? _isChecked;
    private bool _isEnabled = true;
    private bool _checked;

    /// <param name="isChecked">Makes this a toggle whose state is read from the shell.</param>
    public ShellCommand(string id, string label, string group, Func<Task> execute,
        Func<bool>? canExecute = null, Func<bool>? isChecked = null, string? description = null)
    {
        Id = id;
        Label = label;
        Group = group;
        Description = description;
        _execute = execute;
        _canExecute = canExecute;
        _isChecked = isChecked;
        Refresh();
    }

    public ShellCommand(string id, string label, string group, Action execute,
        Func<bool>? canExecute = null, Func<bool>? isChecked = null, string? description = null)
        : this(id, label, group, () => { execute(); return Task.CompletedTask; }, canExecute, isChecked, description)
    {
    }

    public string Id { get; }
    public string Label { get; }
    public string Group { get; }
    public string? Description { get; }

    /// <summary>Icon name from the shell's set (<c>Views.Icons</c>), or null for text only.</summary>
    public string? Icon { get; init; }

    public bool IsToggle => _isChecked is not null;

    public bool IsEnabled
    {
        get => _isEnabled;
        private set => SetField(ref _isEnabled, value);
    }

    public bool IsChecked
    {
        get => _checked;
        private set => SetField(ref _checked, value);
    }

    public void Refresh()
    {
        IsEnabled = _canExecute?.Invoke() ?? true;
        IsChecked = _isChecked?.Invoke() ?? false;
    }

    /// <summary>Runs the command if it is enabled. The caller refreshes state afterwards.</summary>
    public async Task ExecuteAsync()
    {
        Refresh();
        if (IsEnabled)
            await _execute();
    }
}

public sealed record RibbonGroup(string Name, IReadOnlyList<ShellCommand> Commands);

/// <summary>Names of the bottom ribbon's groups, in display order (custom type categories go after Queries).</summary>
public static class RibbonGroups
{
    public const string World = "World";
    public const string Mode = "Mode";
    public const string Edit = "Edit";
    public const string Controls = "Controls";
    public const string TimeAndLogic = "Time & logic";
    public const string DataViews = "Data views";
    public const string Connections = "Connections";
    public const string Queries = "Queries";
    public const string Other = "Other";

    /// <summary>The files extension's category: its types get their own group even when they are data sources (spec 7 §1).</summary>
    public const string Files = "Computer files";
    public const string Arrange = "Arrange";
    public const string Panels = "Panels";
    public const string Tools = "Tools";

    private static readonly string[] Leading = [World, Mode, Edit, Controls, TimeAndLogic, DataViews, Connections, Queries];
    private static readonly string[] Trailing = [Other, Arrange, Panels, Tools];

    /// <summary>Sort key: fixed groups by position, custom categories alphabetically between them.</summary>
    public static (int Rank, string Name) Order(string group) =>
        Array.IndexOf(Leading, group) is var lead and >= 0 ? (lead, "")
        : Array.IndexOf(Trailing, group) is var trail and >= 0 ? (100 + trail, "")
        : (50, group);

    /// <summary>The icon for a group's dropdown, and the fallback for its types.</summary>
    public static string Icon(string group) => group switch
    {
        World => "Document",
        Mode => "CursorClick",
        Edit => "ArrowUndo",
        Controls => "Apps",
        TimeAndLogic => "Clock",
        DataViews => "DataBarVertical",
        Connections => "PlugConnected",
        Queries => "DatabaseSearch",
        Arrange => "Layer",
        Panels => "PanelLeft",
        Tools => "Wrench",
        Files => "FolderOpen",
        BuiltInTypes.AppsCategory => "Apps",
        _ => "Cube",
    };

    /// <summary>A type's own icon when it names a known one, else its group's.</summary>
    public static string IconFor(ObjectTypeDefinition type) =>
        type.Icon is { } icon && Views.Icons.Has(icon) ? icon : Icon(For(type));

    /// <summary>The group a creatable type's command goes in (ribbon spec §4).</summary>
    public static string For(ObjectTypeDefinition type)
    {
        if (type.Category == Files)
            return Files;
        if (!type.IsVisual && type.Capabilities.Contains(DataSources.Capability))
            return Queries;
        if (type.Capabilities.Contains(DataSources.ConnectionCapability))
            return Connections;
        return type.Category switch
        {
            BuiltInTypes.ControlsCategory => Controls,
            BuiltInTypes.LogicCategory => TimeAndLogic,
            "Data" when type.IsVisual => DataViews,
            { Length: > 0 } category when !string.IsNullOrWhiteSpace(category) => category,
            _ => Other,
        };
    }
}

public enum RibbonItemKind
{
    Tool,
    Category,
    Separator,

    /// <summary>A section the user made (Spec 33 §3): a button with its own list of tools.</summary>
    Section,
}

/// <summary>One thing on the ribbon: a tool (a creatable type), a whole category shown as a dropdown, or a separator.</summary>
public sealed record RibbonItem(RibbonItemKind Kind, string Key, ShellCommand? Command = null, RibbonGroup? Group = null, string? Icon = null)
{
    public string Label => Kind switch { RibbonItemKind.Tool => Command!.Label, RibbonItemKind.Category or RibbonItemKind.Section => Group!.Name, _ => "" };
}

/// <summary>
/// The ribbon (Spec 28 §3): what the user put on it, in order, saved in <see cref="UserSettingsStore"/>,
/// not in the world. Until the user edits it, it is the default: every category of creatable types.
/// Host groups (World, Mode, Edit, Arrange, Panels, Tools) live in the menus and can't be added.
/// Commands come from the host, the current world's creatable types and extension panels and
/// commands; type commands are rebuilt when the world is replaced.
/// </summary>
public sealed class RibbonViewModel : ObservableObject, IDisposable
{
    public const string CategoryPrefix = "cat:";
    public const string ToolPrefix = "tool:";
    public const string SeparatorKey = "sep";
    public const string SectionPrefix = "sec:";

    /// <summary>The icon a new section starts with.</summary>
    public const string DefaultSectionIcon = "Wrench";

    /// <summary>The longest a section's name may be.</summary>
    public const int MaxSectionNameLength = 40;

    private readonly ShellViewModel _shell;
    private readonly IReadOnlyList<ShellCommand> _hostCommands;
    private readonly HostToolsViewModel _tools;
    private readonly UserSettingsStore _settings;
    private IReadOnlyList<ShellCommand> _commands = [];
    private IReadOnlyList<RibbonGroup> _groups = [];

    public RibbonViewModel(ShellViewModel shell, IReadOnlyList<ShellCommand> hostCommands, HostToolsViewModel tools, UserSettingsStore settings)
    {
        _shell = shell;
        _hostCommands = hostCommands;
        _tools = tools;
        _settings = settings;
        Rebuild();
        _shell.WorldReplaced += OnWorldReplaced;
        _shell.PropertyChanged += OnShellChanged;
        _shell.History.PropertyChanged += OnHistoryChanged;
        _tools.OpenPanels.CollectionChanged += OnPanelsChanged;
    }

    /// <summary>
    /// The favorites of earlier versions, kept in the settings file so a downgrade still finds them. The ribbon
    /// no longer uses them: it is the layout below (Spec 28).
    /// </summary>
    public static IReadOnlyList<string> DefaultFavorites { get; } =
    [
        "world.new", "world.open", "world.save", "edit.undo", "edit.redo", "mode.interact", "mode.safe",
        .. new[] { TypeKeys.Panel, TypeKeys.Label, TypeKeys.Button, TypeKeys.TextBox, TypeKeys.Note, TypeKeys.Clock, TypeKeys.Counter }.Select(CreateId),
        "arrange.delete",
    ];

    public static string CreateId(string typeKey) => $"create:{typeKey}";

    public IReadOnlyList<ShellCommand> Commands => _commands;

    /// <summary>Non-empty groups in display order.</summary>
    public IReadOnlyList<RibbonGroup> Groups
    {
        get => _groups;
        private set => SetField(ref _groups, value);
    }

    /// <summary>Groups whose commands are in the menus, not on the ribbon.</summary>
    public static bool IsHostGroup(string group) =>
        group is RibbonGroups.World or RibbonGroups.Mode or RibbonGroups.Edit or RibbonGroups.Arrange or RibbonGroups.Panels or RibbonGroups.Tools;

    /// <summary>The ribbon's entries this session, in order. Entries that aren't available are left out.</summary>
    public ObservableCollection<RibbonItem> Items { get; } = [];

    /// <summary>Whether the ribbon is the default, which follows the extensions that are turned on.</summary>
    public bool IsDefault => _settings.Ribbon.Items is null;

    public bool IconsOnly => _settings.Ribbon.IconsOnly;

    public void SetIconsOnly(bool iconsOnly)
    {
        _settings.SetRibbon(_settings.Ribbon with { IconsOnly = iconsOnly });
        OnPropertyChanged(nameof(IconsOnly));
    }

    public ShellCommand? Find(string id) => _commands.FirstOrDefault(c => c.Id == id);

    /// <summary>Every saved entry, including the ones hidden because their tool isn't available now.</summary>
    public IReadOnlyList<string> Entries => _settings.Ribbon.Items ?? DefaultEntries();

    private List<string> DefaultEntries() => [.. _groups.Where(g => !IsHostGroup(g.Name)).Select(g => CategoryPrefix + g.Name)];

    private void SaveEntries(List<string> entries)
    {
        _settings.SetRibbon(_settings.Ribbon with { Items = entries });
        SyncItems();
    }

    /// <summary>Puts a creatable type's tool on the ribbon, at a position among the shown items (or the end). False if it can't go there.</summary>
    public bool AddTool(string commandId, int? index = null)
    {
        if (!commandId.StartsWith("create:", StringComparison.Ordinal) || Find(commandId) is null || Entries.Contains(ToolPrefix + commandId))
            return false;
        Insert(ToolPrefix + commandId, index);
        return true;
    }

    /// <summary>Puts a whole category on the ribbon as a dropdown. Host groups and categories already there are refused.</summary>
    public bool AddCategory(string category, int? index = null)
    {
        if (IsHostGroup(category) || Groups.All(g => g.Name != category) || Entries.Contains(CategoryPrefix + category))
            return false;
        Insert(CategoryPrefix + category, index);
        return true;
    }

    public void AddSeparator(int? index = null) => Insert(SeparatorKey, index);

    // ---- Sections (Spec 33 §3) ----

    /// <summary>The sections the user made, by name.</summary>
    public IReadOnlyDictionary<string, RibbonSection> Sections => _settings.Ribbon.Sections ?? new Dictionary<string, RibbonSection>();

    /// <summary>Why <paramref name="name"/> can't be a section's name (empty, too long, or used by another section), or null.</summary>
    public string? SectionNameError(string? name, string? renaming = null)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name))
            return "A section needs a name.";
        if (name.Length > MaxSectionNameLength)
            return $"A section's name can be at most {MaxSectionNameLength} characters.";
        return Sections.Keys.Any(k => !string.Equals(k, renaming, StringComparison.Ordinal) && string.Equals(k, name, StringComparison.CurrentCultureIgnoreCase))
            ? $"There is already a section named '{name}'."
            : null;
    }

    private void SaveSections(Dictionary<string, RibbonSection> sections, List<string>? entries = null)
    {
        _settings.SetRibbon(_settings.Ribbon with { Items = entries ?? Entries.ToList(), Sections = sections.Count == 0 ? null : sections });
        SyncItems();
    }

    private Dictionary<string, RibbonSection> SectionsCopy() => new(Sections);

    /// <summary>Makes an empty section and puts it on the ribbon (before the shown item at <paramref name="index"/>, or at the end). Returns why not, or null.</summary>
    public string? AddSection(string name, int? index = null, IReadOnlyList<string>? tools = null)
    {
        if (SectionNameError(name) is { } error)
            return error;
        name = name.Trim();
        var sections = SectionsCopy();
        sections[name] = new RibbonSection(DefaultSectionIcon, tools ?? []);
        var entries = Entries.ToList();
        entries.Insert(EntryIndexFor(entries, index), SectionPrefix + name);
        SaveSections(sections, entries);
        return null;
    }

    /// <summary>Makes an editable section with the tools of a built-in category (a copy, not a link).</summary>
    public string? CopyCategoryToSection(string category, int? index = null)
    {
        if (Groups.FirstOrDefault(g => g.Name == category) is not { } group)
            return $"There is no category '{category}'.";
        var name = category;
        for (var n = 2; SectionNameError(name) is not null; n++)
            name = $"{category} {n}";
        return AddSection(name, index, [.. group.Commands.Where(c => c.Id.StartsWith("create:", StringComparison.Ordinal)).Select(c => c.Id)]);
    }

    public string? RenameSection(string name, string newName)
    {
        if (!Sections.TryGetValue(name, out var section))
            return $"There is no section '{name}'.";
        if (SectionNameError(newName, renaming: name) is { } error)
            return error;
        newName = newName.Trim();
        if (newName == name)
            return null;
        var sections = SectionsCopy();
        sections.Remove(name);
        sections[newName] = section;
        SaveSections(sections, [.. Entries.Select(e => e == SectionPrefix + name ? SectionPrefix + newName : e)]);
        return null;
    }

    public bool SetSectionIcon(string name, string icon)
    {
        if (!Sections.TryGetValue(name, out var section) || !Views.Icons.Has(icon))
            return false;
        var sections = SectionsCopy();
        sections[name] = section with { Icon = icon };
        SaveSections(sections);
        return true;
    }

    /// <summary>
    /// Takes a section off the ribbon. With <paramref name="keepTools"/> its tools stay on the ribbon where it was
    /// (the ones already there as a single tool are not repeated).
    /// </summary>
    public void DeleteSection(string name, bool keepTools)
    {
        if (!Sections.TryGetValue(name, out var section))
            return;
        var sections = SectionsCopy();
        sections.Remove(name);
        var entries = new List<string>();
        foreach (var entry in Entries)
        {
            if (entry != SectionPrefix + name)
            {
                entries.Add(entry);
                continue;
            }
            if (keepTools)
                entries.AddRange(section.Tools.Select(t => ToolPrefix + t).Where(t => !Entries.Contains(t) && !entries.Contains(t)));
        }
        SaveSections(sections, entries);
    }

    /// <summary>Puts a tool in a section, before its tool at <paramref name="index"/> (or at the end). A tool can be in several sections, once in each.</summary>
    public bool AddToSection(string name, string commandId, int? index = null)
    {
        if (!Sections.TryGetValue(name, out var section) || !commandId.StartsWith("create:", StringComparison.Ordinal) || Find(commandId) is null || section.Tools.Contains(commandId))
            return false;
        var tools = section.Tools.ToList();
        tools.Insert(index is { } at && at >= 0 && at < tools.Count ? at : tools.Count, commandId);
        var sections = SectionsCopy();
        sections[name] = section with { Tools = tools };
        SaveSections(sections);
        return true;
    }

    /// <summary>Adds every tool of a category to a section (a copy, not a link); returns how many were new.</summary>
    public int AddCategoryToSection(string name, string category)
    {
        if (Groups.FirstOrDefault(g => g.Name == category) is not { } group)
            return 0;
        var added = 0;
        foreach (var command in group.Commands.Where(c => c.Id.StartsWith("create:", StringComparison.Ordinal)))
            added += AddToSection(name, command.Id) ? 1 : 0;
        return added;
    }

    public bool RemoveFromSection(string name, string commandId)
    {
        if (!Sections.TryGetValue(name, out var section) || !section.Tools.Contains(commandId))
            return false;
        var sections = SectionsCopy();
        sections[name] = section with { Tools = [.. section.Tools.Where(t => t != commandId)] };
        SaveSections(sections);
        return true;
    }

    /// <summary>Moves a tool within a section to just before the tool at <paramref name="to"/> (past the end appends).</summary>
    public bool MoveInSection(string name, int from, int to)
    {
        if (!Sections.TryGetValue(name, out var section) || from < 0 || from >= section.Tools.Count || to == from || to == from + 1)
            return false;
        var tools = section.Tools.ToList();
        var tool = tools[from];
        tools.RemoveAt(from);
        var target = to < 0 || to >= section.Tools.Count ? tools.Count : (to > from ? to - 1 : to);
        tools.Insert(target, tool);
        var sections = SectionsCopy();
        sections[name] = section with { Tools = tools };
        SaveSections(sections);
        return true;
    }

    /// <summary>Inserts before the shown item at <paramref name="index"/>; null or past the end appends.</summary>
    private void Insert(string key, int? index)
    {
        var entries = Entries.ToList();
        entries.Insert(EntryIndexFor(entries, index), key);
        SaveEntries(entries);
    }

    /// <summary>The entry-list position that lands just before the shown item at <paramref name="shownIndex"/>.</summary>
    private int EntryIndexFor(List<string> entries, int? shownIndex) =>
        shownIndex is { } at && at >= 0 && at < Items.Count ? EntryIndexOfShown(entries, at) : entries.Count;

    public static string KeyOf(RibbonItem item) => item.Kind switch
    {
        RibbonItemKind.Category => CategoryPrefix + item.Key,
        RibbonItemKind.Tool => ToolPrefix + item.Key,
        RibbonItemKind.Section => SectionPrefix + item.Key,
        _ => SeparatorKey,
    };

    /// <summary>Moves the shown item at <paramref name="from"/> to just before the shown item at <paramref name="to"/> (past the end appends).</summary>
    public void MoveItem(int from, int to)
    {
        if (from < 0 || from >= Items.Count || to == from || to == from + 1)
            return;
        var entries = Entries.ToList();
        var movingAt = EntryIndexOfShown(entries, from);
        var targetAt = to >= Items.Count || to < 0 ? entries.Count : EntryIndexOfShown(entries, to);
        var key = entries[movingAt];
        entries.RemoveAt(movingAt);
        entries.Insert(targetAt > movingAt ? targetAt - 1 : targetAt, key);
        SaveEntries(entries);
    }

    // The entry list holds hidden entries too; shown item n is the n-th entry that resolves.
    private int EntryIndexOfShown(List<string> entries, int shown)
    {
        var seen = -1;
        for (var i = 0; i < entries.Count; i++)
        {
            if (Resolve(entries[i]) is null)
                continue;
            if (++seen == shown)
                return i;
        }
        return entries.Count;
    }

    public void RemoveItem(int index)
    {
        if (index < 0 || index >= Items.Count)
            return;
        var entries = Entries.ToList();
        entries.RemoveAt(EntryIndexOfShown(entries, index));
        SaveEntries(entries);
    }

    /// <summary>Back to the default ribbon (labels shown, every category).</summary>
    public void Reset()
    {
        _settings.SetRibbon(new RibbonSettings(null)); // sections go too
        SyncItems();
        OnPropertyChanged(nameof(IconsOnly));
    }

    private RibbonItem? Resolve(string entry)
    {
        if (entry == SeparatorKey)
            return new RibbonItem(RibbonItemKind.Separator, "");
        if (entry.StartsWith(CategoryPrefix, StringComparison.Ordinal))
        {
            var name = entry[CategoryPrefix.Length..];
            return !IsHostGroup(name) && Groups.FirstOrDefault(g => g.Name == name) is { } group ? new RibbonItem(RibbonItemKind.Category, name, Group: group) : null;
        }
        if (entry.StartsWith(SectionPrefix, StringComparison.Ordinal))
        {
            var name = entry[SectionPrefix.Length..];
            if (!Sections.TryGetValue(name, out var section))
                return null;
            // A tool that isn't available (an extension turned off) is hidden but kept.
            var tools = section.Tools.Select(Find).OfType<ShellCommand>().ToList();
            return new RibbonItem(RibbonItemKind.Section, name, Group: new RibbonGroup(name, tools), Icon: Views.Icons.Has(section.Icon) ? section.Icon : DefaultSectionIcon);
        }
        if (entry.StartsWith(ToolPrefix, StringComparison.Ordinal))
        {
            var id = entry[ToolPrefix.Length..];
            return id.StartsWith("create:", StringComparison.Ordinal) && Find(id) is { } command ? new RibbonItem(RibbonItemKind.Tool, id, command) : null;
        }
        return null;
    }

    private void SyncItems()
    {
        var shown = Entries.Select(Resolve).OfType<RibbonItem>().ToList();
        if (shown.SequenceEqual(Items))
            return;
        Items.Clear();
        foreach (var item in shown)
            Items.Add(item);
    }

    /// <summary>Runs a command and refreshes every command's state, since most actions change it.</summary>
    public async Task ExecuteAsync(ShellCommand command)
    {
        try
        {
            await command.ExecuteAsync();
        }
        finally
        {
            RefreshState();
        }
    }

    /// <summary>Re-evaluates enabled and checked state; call when selection, mode, trust or panels change.</summary>
    public void RefreshState()
    {
        foreach (var command in _commands)
            command.Refresh();
    }

    private void Rebuild()
    {
        var typeCommands = _shell.PaletteTypes
            .Where(t => !t.IsPlaceholder)
            .Select(t => new ShellCommand(CreateId(t.Key), $"+ {t.DisplayName}", RibbonGroups.For(t), () => { _shell.CreateFromPalette(t.Key); },
                description: $"Create: {t.DisplayName}") { Icon = RibbonGroups.IconFor(t) });
        var panelCommands = _tools.Panels.Select(p => new ShellCommand($"panel:{p.Id}", p.Definition.Title, RibbonGroups.Panels,
            () => _tools.Toggle(p.Id), isChecked: () => _tools.IsOpen(p.Id), description: p.Definition.Description ?? $"From {p.ExtensionId}") { Icon = "PanelLeft" });
        var toolCommands = _tools.Commands.Select(c => new ShellCommand($"tool:{c.Id}", c.Definition.Label, c.Definition.IsWorldCommand ? RibbonGroups.World : RibbonGroups.Tools,
            () => _tools.RunAsync(c), description: c.Definition.Description ?? $"From {c.ExtensionId}") { Icon = c.Definition.IsWorldCommand ? "Document" : "Wrench" });

        _commands = [.. _hostCommands, .. typeCommands, .. panelCommands, .. toolCommands];
        Groups = [.. _commands
            .GroupBy(c => c.Group)
            .OrderBy(g => RibbonGroups.Order(g.Key))
            .Select(g => new RibbonGroup(g.Key, IsTypeGroup(g.Key) ? [.. g.OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase)] : [.. g]))];
        OnPropertyChanged(nameof(Commands));
        SyncItems();
        RefreshState();
    }

    /// <summary>Host groups keep their authored order; type groups are alphabetical.</summary>
    private static bool IsTypeGroup(string group) => !IsHostGroup(group);

    private void OnWorldReplaced(object? sender, EventArgs e) => Rebuild();

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.SelectedId) or nameof(ShellViewModel.Mode))
            RefreshState();
    }

    private void OnHistoryChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => RefreshState();

    private void OnPanelsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => RefreshState();

    public void Dispose()
    {
        _shell.WorldReplaced -= OnWorldReplaced;
        _shell.PropertyChanged -= OnShellChanged;
        _shell.History.PropertyChanged -= OnHistoryChanged;
        _tools.OpenPanels.CollectionChanged -= OnPanelsChanged;
    }
}
