using System.Text.Json;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// What the explorer remembers about a world (tab, scroll, collapsed rows), kept in that world's state database under
/// the reserved scope <see cref="Scope"/> (Spec 32 §5). Scripts reach state only through the scopes of their objects,
/// the shared space and the workspace, so they can't read or write this. Every call opens the file for a moment, so
/// it works whichever world is open; a state that can't be opened is forgotten silently and the explorer works as before.
/// </summary>
public sealed class ExplorerMemory(string stateFolder)
{
    /// <summary>The reserved scope: the <c>app:</c> key space.</summary>
    public const string Scope = "app:explorer";

    private const string CollapsedKey = "collapsed";
    private const string ViewKey = "view";
    private const string FilesKey = "files";

    public IReadOnlyList<string>? LoadCollapsed(Guid world) => Read<List<string>>(world, CollapsedKey);

    public ExplorerViewState? LoadView(Guid world) => Read<ExplorerViewState>(world, ViewKey);

    /// <summary>Saves the collapsed rows; none left means forgetting them. False when the state couldn't be written.</summary>
    public bool SaveCollapsed(Guid world, IReadOnlyList<string> keys) => Write(world, CollapsedKey, keys.Count == 0 ? null : JsonSerializer.Serialize(keys));

    public bool SaveView(Guid world, ExplorerViewState view) =>
        Write(world, ViewKey, view is { Tab: "Objects", Scroll: 0 } ? null : JsonSerializer.Serialize(view));

    /// <summary>The Files pane's folder, view and sorting (Spec 41 §8).</summary>
    public FilesViewState? LoadFiles(Guid world) => Read<FilesViewState>(world, FilesKey);

    public bool SaveFiles(Guid world, FilesViewState view) =>
        Write(world, FilesKey, view == new FilesViewState() ? null : JsonSerializer.Serialize(view));

    private string PathOf(Guid world) => SqliteWorldState.FileFor(stateFolder, world);

    private T? Read<T>(Guid world, string key) where T : class
    {
        try
        {
            if (!File.Exists(PathOf(world)))
                return null;
            using var state = new SqliteWorldState(PathOf(world));
            return state.GetValue(Scope, key) is { } json ? JsonSerializer.Deserialize<T>(json) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private bool Write(Guid world, string key, string? json)
    {
        try
        {
            // Nothing to remember and nothing remembered: don't make a file for it.
            if (json is null && !File.Exists(PathOf(world)))
                return true;
            Directory.CreateDirectory(stateFolder);
            using var state = new SqliteWorldState(PathOf(world));
            if (json is null)
                state.RemoveValue(Scope, key);
            else
                state.SetValue(Scope, key, json);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
