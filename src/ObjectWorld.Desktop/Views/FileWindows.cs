using Avalonia;
using Avalonia.Controls;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Views;

/// <summary>The windows with an open file (Spec 41 §8): one a file, closed with its world.</summary>
public sealed class FileWindows(Window owner, FileViewRegistry views, UserSettingsStore? settings, Action<string> openUrl)
{
    private readonly Dictionary<(WorldRuntime World, FileId Id), Window> _open = [];

    public IReadOnlyCollection<Window> Open => _open.Values;

    /// <param name="run">Runs the changes the viewer makes.</param>
    /// <param name="asType">The type chosen in Open with…; null for the remembered or the file's own.</param>
    /// <returns>The file's window; null when the file is gone.</returns>
    public Window? Show(WorldRuntime world, FileId id, Func<WorldCommand, CommandResult> run, string? asType = null, bool readOnly = false)
    {
        if (world.Files.Find(id) is not { IsFolder: false } entry || world.Files.IsDeleted(id))
            return null;
        if (_open.TryGetValue((world, id), out var existing))
        {
            if (asType is null)
            {
                existing.Activate();
                return existing;
            }
            existing.Close();
        }
        var file = new WorldFileContext(world, id, run, readOnly) { OpenUrl = openUrl, OpenFile = made => Show(world, made, run) };
        var type = asType ?? views.OpenAs(entry.Name, entry.TypeId, settings?.OpenWith ?? new Dictionary<string, string>());
        var view = new FileView(views, file, type, world.Types);
        var window = new Window { Title = entry.Name, Width = 760, Height = 560, MinWidth = 280, MinHeight = 160, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new Border { Padding = new Thickness(6), Child = view } };
        file.Changed += (_, _) =>
        {
            window.Title = file.IsGone ? $"{file.Name} (deleted)" : file.Name;
        };
        // An app's own world closes with the app.
        var closing = world.Closing.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(window.Close));
        window.Closed += (_, _) =>
        {
            closing.Dispose();
            _open.Remove((world, id));
            view.Dispose();
        };
        _open[(world, id)] = window;
        if (owner.IsVisible)
            window.Show(owner);
        else
            window.Show();
        return window;
    }

    /// <summary>Shows a file of this computer that was already read (Spec 42 §3). The window is the app's: it stays when another world is opened.</summary>
    public Window ShowMounted(string name, byte[] contents, Core.Schema.TypeRegistry types)
    {
        var type = views.OpenAs(name, views.Types.TypeIdFor(name), settings?.OpenWith ?? new Dictionary<string, string>());
        var view = new FileView(views, new MountedFileContext(name, type, contents) { OpenUrl = openUrl }, type, types);
        var window = new Window { Title = $"{name} (on this computer)", Width = 760, Height = 560, MinWidth = 280, MinHeight = 160, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new Border { Padding = new Thickness(6), Child = view } };
        window.Closed += (_, _) =>
        {
            _mounted.Remove(window);
            view.Dispose();
        };
        _mounted.Add(window);
        if (owner.IsVisible)
            window.Show(owner);
        else
            window.Show();
        return window;
    }

    private readonly List<Window> _mounted = [];

    /// <summary>The windows with a file of this computer.</summary>
    public IReadOnlyCollection<Window> Mounted => _mounted;

    /// <summary>Closes the windows of worlds that aren't the given one.</summary>
    public void CloseExcept(params WorldRuntime[] worlds)
    {
        foreach (var (key, window) in _open.ToList())
            if (!worlds.Contains(key.World))
                window.Close();
    }
}
