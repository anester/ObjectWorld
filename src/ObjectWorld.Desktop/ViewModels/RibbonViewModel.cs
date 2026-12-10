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
    public const string Files = "Files";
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

/// <summary>
/// The two ribbons: favorites (personal, ordered, stored in <see cref="UserSettingsStore"/>) and the
/// groups row. Commands come from the host, the current world's creatable types and extension
/// panels and commands; type commands are rebuilt when the world is replaced.
/// </summary>
public sealed class RibbonViewModel : ObservableObject, IDisposable
{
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

    /// <summary>First-run favorites: file and mode actions, the basic built-in tools, and Delete.</summary>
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

    /// <summary>Favorites available this session, in the user's order.</summary>
    public ObservableCollection<ShellCommand> Favorites { get; } = [];

    public ShellCommand? Find(string id) => _commands.FirstOrDefault(c => c.Id == id);

    public bool IsFavorite(string id) => _settings.Favorites.Contains(id, StringComparer.Ordinal);

    public void ToggleFavorite(string id)
    {
        if (IsFavorite(id))
            RemoveFavorite(id);
        else
            AddFavorite(id);
    }

    public void AddFavorite(string id)
    {
        if (!IsFavorite(id))
            Save([.. _settings.Favorites, id]);
    }

    public void RemoveFavorite(string id) => Save(_settings.Favorites.Where(f => f != id));

    /// <summary>Moves a favorite past its nearest visible neighbor (-1 left, +1 right). Hidden favorites keep their places.</summary>
    public void MoveFavorite(string id, int direction)
    {
        var all = _settings.Favorites.ToList();
        var from = all.IndexOf(id);
        if (from < 0 || direction == 0)
            return;
        var step = Math.Sign(direction);
        for (var to = from + step; to >= 0 && to < all.Count; to += step)
        {
            if (Find(all[to]) is null)
                continue;
            (all[from], all[to]) = (all[to], all[from]);
            Save(all);
            return;
        }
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

    private void Save(IEnumerable<string> favorites)
    {
        _settings.SetFavorites(favorites);
        SyncFavorites();
    }

    private void Rebuild()
    {
        var typeCommands = _shell.PaletteTypes
            .Where(t => !t.IsPlaceholder)
            .Select(t => new ShellCommand(CreateId(t.Key), $"+ {t.DisplayName}", RibbonGroups.For(t), () => { _shell.CreateFromPalette(t.Key); },
                description: $"Create: {t.DisplayName}") { Icon = RibbonGroups.IconFor(t) });
        var panelCommands = _tools.Panels.Select(p => new ShellCommand($"panel:{p.Id}", p.Definition.Title, RibbonGroups.Panels,
            () => _tools.Toggle(p.Id), isChecked: () => _tools.IsOpen(p.Id), description: p.Definition.Description ?? $"From {p.ExtensionId}") { Icon = "PanelLeft" });
        var toolCommands = _tools.Commands.Select(c => new ShellCommand($"tool:{c.Id}", c.Definition.Label, RibbonGroups.Tools,
            () => _tools.RunAsync(c), description: c.Definition.Description ?? $"From {c.ExtensionId}") { Icon = "Wrench" });

        _commands = [.. _hostCommands, .. typeCommands, .. panelCommands, .. toolCommands];
        Groups = [.. _commands
            .GroupBy(c => c.Group)
            .OrderBy(g => RibbonGroups.Order(g.Key))
            .Select(g => new RibbonGroup(g.Key, IsTypeGroup(g.Key) ? [.. g.OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase)] : [.. g]))];
        OnPropertyChanged(nameof(Commands));
        SyncFavorites();
        RefreshState();
    }

    /// <summary>Host groups keep their authored order; type groups are alphabetical.</summary>
    private static bool IsTypeGroup(string group) =>
        group is not (RibbonGroups.World or RibbonGroups.Mode or RibbonGroups.Edit or RibbonGroups.Arrange or RibbonGroups.Panels or RibbonGroups.Tools);

    private void SyncFavorites()
    {
        var visible = _settings.Favorites.Select(Find).OfType<ShellCommand>().ToList();
        if (visible.SequenceEqual(Favorites))
            return;
        Favorites.Clear();
        foreach (var command in visible)
            Favorites.Add(command);
    }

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
