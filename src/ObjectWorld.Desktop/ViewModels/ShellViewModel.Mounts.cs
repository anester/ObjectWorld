using ObjectWorld.Core;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Required mounts (Spec 42 §5): asked for before a world is shown or an app starts, never while it runs.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>How long folders are looked at before the dialog is shown, so that a dead network drive doesn't look like nothing happens.</summary>
    private static readonly TimeSpan QuietCheck = TimeSpan.FromSeconds(3);

    /// <summary>Shows the dialog for required folders; true when the user goes on. Without it nothing that lacks a folder opens.</summary>
    public Func<RequiredMountsViewModel, Task<bool>>? MountAsker { get; set; }

    /// <summary>Whether this world may be shown: at once when it requires no mounts or they are all there, else as the user answers.</summary>
    /// <param name="id">The world's ID in the library.</param>
    /// <param name="wanted">False when something else was opened while the folders were looked at: then nothing is asked.</param>
    internal Task<bool> RequireMountsAsync(Guid id, WorldSnapshot world, Func<bool> wanted) =>
        RequireAsync(MountNeed.OpenWorld, Text(world.Root, PropertyKeys.Title), id, null, Required(world.Root), wanted);

    /// <summary>The same for an app that is about to start.</summary>
    internal Task<bool> RequireMountsAsync(WorldRuntime host, ObjectId app) =>
        host.TryGetSnapshot(app) is { } found
            ? RequireAsync(MountNeed.StartApp, Text(found, PropertyKeys.Title), host.WorldId, app.Value, Required(found))
            : Task.FromResult(true); // there is nothing to start, which the launch itself says

    /// <summary>The required mounts of an app that have no folder now. It looks at the disk; may be called on any thread.</summary>
    internal IReadOnlyList<string> MissingMounts(WorldRuntime host, ObjectId app) =>
        host.TryGetSnapshot(app) is { } found
            ? [.. Required(found).Where(m => RequiredMountsViewModel.ProblemWith(MountChoices.Find(host.WorldId, app.Value, m.Name), OwnFolders()) is not null).Select(m => m.Name)]
            : [];

    internal static bool HasRequiredMounts(WorldSnapshot world) => Required(world.Root).Count > 0;

    /// <summary>
    /// An author edited the mounts of an open world, or of an app in it: those that become required need a folder now, and without one they
    /// don't become required.
    /// </summary>
    /// <returns>What to store, or null when the world was left meanwhile.</returns>
    public async Task<string?> SettleMountsAsync(ObjectId on, string json)
    {
        var world = _world;
        if (world.TryGetSnapshot(on) is not { } before)
            return json;
        var app = before.TypeKey == TypeKeys.App ? on.Value : (Guid?)null;
        var were = Required(before).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var after = MountDeclarations.Parse(json, out _);
        var added = after.Where(m => m.Required && !were.Contains(m.Name)).ToList();
        var settled = await RequireAsync(MountNeed.Declare, Text(before, PropertyKeys.Title), world.WorldId, app, added);
        if (_world != world || !world.Contains(on))
            return null;
        if (settled)
            return json;
        return MountDeclarations.Write([.. after.Select(m => added.Contains(m) ? m with { Required = false } : m)]);
    }

    private async Task<bool> RequireAsync(MountNeed need, string who, Guid world, Guid? app, IReadOnlyList<MountDeclaration> mounts, Func<bool>? wanted = null)
    {
        if (mounts.Count == 0)
            return true;
        var asked = new RequiredMountsViewModel(need, who, world, app, mounts, MountChoices, () => OwnFolders());
        await Task.WhenAny(asked.CheckAsync(), Task.Delay(QuietCheck));
        return asked.CanAccept || (wanted?.Invoke() ?? true) && MountAsker is { } ask && await ask(asked) && asked.CanAccept;
    }

    private static List<MountDeclaration> Required(ObjectSnapshot declares) =>
        [.. MountDeclarations.Parse(Text(declares, PropertyKeys.Mounts), out _).Where(m => m.Required)];

    private static string Text(ObjectSnapshot obj, string key) => obj.Properties.TryGetValue(key, out var value) ? value.AsStringOrNull() ?? "" : "";
}
