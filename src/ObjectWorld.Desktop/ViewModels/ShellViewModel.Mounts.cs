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
        TestMounts is null && host.TryGetSnapshot(app) is { } found
            ? RequireAsync(MountNeed.StartApp, Text(found, PropertyKeys.Title), host.WorldId, app.Value, Required(found))
            : Task.FromResult(true); // there is nothing to start, which the launch itself says

    /// <summary>The required mounts of an app that have no folder now. It looks at the disk; may be called on any thread.</summary>
    internal IReadOnlyList<string> MissingMounts(WorldRuntime host, ObjectId app) =>
        TestMounts is null && host.TryGetSnapshot(app) is { } found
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

    // ---- Test mounts (Spec 42 §6) ----

    /// <summary>The world as it was before the test, with its undo histories and the app that was being edited.</summary>
    private sealed record Untested(WorldSnapshot World, WorldRuntime Was, ObjectId? App, UndoHistory History, Dictionary<ObjectId, UndoHistory> AppHistories);

    private Untested? _untested;
    private bool _testSwitching;

    /// <summary>What code gets instead of the folders its mounts have; null outside a test. The open world is then a copy that is never saved.</summary>
    public TestMountKind? TestMounts { get; internal set; }

    /// <summary>Whether there is something to test: the app being edited, or the world or an app in it, declares a mount.</summary>
    public bool DeclaresMounts => EditingAppId is { } app
        ? DocumentWorld.TryGetSnapshot(app) is { } edited && Declares(edited)
        : DocumentWorld.CaptureSnapshot().Objects.Values.Any(Declares);

    /// <summary>The mounts of whatever is shown, by name, as its scripts have them.</summary>
    internal IReadOnlyList<string> DeclaredMountNames => MountOwner is ({ } world, var app) && world.TryGetSnapshot(app ?? world.RootId) is { } declares
        ? [.. MountDeclarations.Parse(Text(declares, PropertyKeys.Mounts), out _).Select(m => m.Name)] : [];

    private static bool Declares(ObjectSnapshot obj) => MountDeclarations.Parse(Text(obj, PropertyKeys.Mounts), out _).Count > 0;

    /// <summary>Shows a copy of the world, or runs the app being edited in one, with stand-ins for all mounts.</summary>
    internal void BeginMountTest(TestMountKind kind)
    {
        if (TestMounts is not null)
            return;
        var app = EditingAppId;
        CloseAppEditor();
        FlushFileEdits();
        var histories = new Dictionary<ObjectId, UndoHistory>(_appHistories);
        _untested = new Untested(_world.CaptureSnapshot(), _world, app, History.Swap(null), histories);
        TestMounts = kind;
        ShowCopy(_untested, run: true);
    }

    /// <summary>Starts the test again from the world as it was.</summary>
    internal void RestartMountTest()
    {
        if (_untested is { } was)
            ShowCopy(was, run: true);
    }

    /// <summary>The world as it was before the test, with its undo history. False when no test runs, as when another world was opened from it.</summary>
    internal bool EndMountTest(Action shown)
    {
        if (_untested is not { } was)
            return false;
        TestMounts = null;
        ShowCopy(was with { App = null }, run: false);
        _untested = null;
        foreach (var (app, history) in was.AppHistories)
            _appHistories[app] = history;
        History.Swap(was.History);
        shown();
        if (was.App is { } edited)
            EditApp(edited);
        return true;
    }

    private void ShowCopy(Untested was, bool run)
    {
        var world = WorldRuntime.Restore(was.World, was.Was.Dispatcher, was.Was.Types, was.Was.Handles);
        world.Contents = was.Was.Contents;
        world.FileLimits = was.Was.FileLimits;
        _testSwitching = true;
        try { ReplaceWorld(world, IsTrusted); }
        finally { _testSwitching = false; }
        if (was.App is { } app && EditApp(app) && run)
            BeginAppRun();
    }

    /// <summary>Another world is shown: a test of this one is over, and what it was is what was saved.</summary>
    private void ForgetMountTest()
    {
        if (!_testSwitching)
            (TestMounts, _untested) = (null, null);
    }

    private static List<MountDeclaration> Required(ObjectSnapshot declares) =>
        [.. MountDeclarations.Parse(Text(declares, PropertyKeys.Mounts), out _).Where(m => m.Required)];

    private static string Text(ObjectSnapshot obj, string key) => obj.Properties.TryGetValue(key, out var value) ? value.AsStringOrNull() ?? "" : "";
}
