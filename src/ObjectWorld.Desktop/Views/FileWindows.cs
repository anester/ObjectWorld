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

    // ---- Several files in one window (Spec 43 §6) ----

    private sealed class SetWindow
    {
        public required Window Window { get; init; }
        public IFileSetView? View;
        public WorldRuntime? World;
        public CancellationTokenRegistration Closing;
        public IDisposable? Source;

        public void Let()
        {
            Closing.Dispose();
            Source?.Dispose();
            (World, Closing, Source) = (null, default, null);
        }
    }

    private readonly Dictionary<FileSetViewDefinition, SetWindow> _sets = [];

    /// <summary>What decides which files open together.</summary>
    public FileSets Sets { get; } = new(views, settings);

    /// <summary>The windows that show several files.</summary>
    public IReadOnlyCollection<Window> SetWindows => [.. _sets.Values.Select(s => s.Window)];

    /// <summary>Shows files together, in the window that is open already if there is one.</summary>
    /// <param name="world">The world, or the world of the app, the files belong to: the window closes with it. Null for the user's own folders.</param>
    public Window ShowTogether(FileSetRequest request, WorldRuntime? world)
    {
        var definition = request.View;
        if (!_sets.TryGetValue(definition, out var set))
        {
            set = _sets[definition] = new SetWindow
            {
                Window = new Window { Title = definition.Title, Width = definition.Width, Height = definition.Height, MinWidth = 280, MinHeight = 120, WindowStartupLocation = WindowStartupLocation.CenterOwner },
            };
            set.Window.Closed += (_, _) =>
            {
                _sets.Remove(definition);
                Guard(set, () => set.View?.Dispose());
                set.Let();
            };
            Guard(set, () =>
            {
                set.View = definition.Create();
                set.Window.Content = set.View.Control;
            });
            if (owner.IsVisible)
                set.Window.Show(owner);
            else
                set.Window.Show();
        }
        else
            set.Window.Activate();
        Guard(set, () => set.View?.Show(request.Files)); // before what they were read through is closed
        set.Let();
        (set.World, set.Source) = (world, request.Source);
        if (world is not null)
            set.Closing = world.Closing.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (set.World == world)
                    set.Window.Close();
            }));
        return set.Window;
    }

    /// <summary>The view is an extension's code: when it fails the window says so.</summary>
    private static void Guard(SetWindow set, Action act)
    {
        try { act(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            set.Window.Content = new TextBlock { Text = $"The files can't be shown: {ex.Message}", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(12) };
        }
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
