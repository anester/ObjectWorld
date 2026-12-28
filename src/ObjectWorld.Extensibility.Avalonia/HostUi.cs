using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// What a panel or menu command may use from the host. One context exists per open world: when the
/// user opens another world, the host disposes open panels and creates them again with a new
/// context, so <see cref="World"/> never changes. Raises <see cref="INotifyPropertyChanged.PropertyChanged"/>
/// for <see cref="SelectedId"/>. All members are UI-thread only.
/// </summary>
public interface IToolContext : INotifyPropertyChanged
{
    WorldRuntime World { get; }

    ObjectId? SelectedId { get; set; }

    /// <summary>Cancelled when this world closes; pass it to long-running work.</summary>
    CancellationToken WorldClosing { get; }

    /// <summary>Executes a command; a failure is reported to the user rather than thrown.</summary>
    CommandResult Run(WorldCommand command);

    /// <summary>What <see cref="Run"/> does until the returned scope ends is the user's own edit: one undo step takes all of it back (SDK 1.14).</summary>
    IDisposable? BeginUserEdit(string description) => null;

    /// <summary>Shows a message in the status bar and logs it. Errors are shown in red.</summary>
    void ShowStatus(string message, bool isError = false);
}

/// <summary>
/// A dockable panel, opened from the View menu. <see cref="Create"/> runs on the UI thread each time
/// the panel opens and for each new world; a returned control that implements <see cref="IDisposable"/>
/// is disposed when the panel closes or its world goes away.
/// </summary>
/// <param name="Id">Unique within the extension; lower case letters, digits, '-' and '.'.</param>
public sealed record PanelDefinition(string Id, string Title, Func<IToolContext, Control> Create)
{
    public string? Description { get; init; }
}

/// <summary>
/// A Tools-menu command. Runs on the UI thread when clicked; awaited work may continue elsewhere.
/// The token is cancelled when the world closes. Exceptions are reported to the user.
/// </summary>
/// <param name="Id">Unique within the extension; lower case letters, digits, '-' and '.'.</param>
public sealed record MenuCommandDefinition(string Id, string Label, Func<IToolContext, CancellationToken, Task> Run)
{
    /// <summary>It adds something to the world, so it is with the world's commands instead of under Tools (SDK 1.14).</summary>
    public bool IsWorldCommand { get; init; }

    public string? Description { get; init; }
}

/// <summary>Panels and menu commands an extension contributes; collected by the host at startup.</summary>
public sealed partial class HostUiRegistrations
{
    private readonly List<PanelDefinition> _panels = [];
    private readonly List<MenuCommandDefinition> _commands = [];

    public IReadOnlyList<PanelDefinition> Panels => _panels;
    public IReadOnlyList<MenuCommandDefinition> Commands => _commands;

    public void Add(PanelDefinition panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        Validate(panel.Id, panel.Title, "panel", _panels.Select(p => p.Id));
        _panels.Add(panel);
    }

    public void Add(MenuCommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        Validate(command.Id, command.Label, "menu command", _commands.Select(c => c.Id));
        _commands.Add(command);
    }

    private static void Validate(string id, string title, string what, IEnumerable<string> existing)
    {
        if (id is null || !ValidId().IsMatch(id))
            throw new InvalidOperationException($"The {what} id '{id}' must be lower case letters, digits, '-' and '.'.");
        if (existing.Contains(id, StringComparer.Ordinal))
            throw new InvalidOperationException($"A {what} with id '{id}' is already registered.");
        if (string.IsNullOrWhiteSpace(title))
            throw new InvalidOperationException($"The {what} '{id}' needs a title.");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]*$")]
    private static partial Regex ValidId();
}

public static class HostUiBuilderExtensions
{
    /// <summary>Adds a panel the user can open from the View menu.</summary>
    public static IExtensionBuilder AddPanel(this IExtensionBuilder builder, PanelDefinition panel)
    {
        builder.GetFeature<HostUiRegistrations>().Add(panel);
        return builder;
    }

    /// <summary>Adds a command to the Tools menu.</summary>
    public static IExtensionBuilder AddMenuCommand(this IExtensionBuilder builder, MenuCommandDefinition command)
    {
        builder.GetFeature<HostUiRegistrations>().Add(command);
        return builder;
    }
}
