using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The File browser control (Spec 41 §8).</summary>
public sealed class FileBrowserTests : IDisposable
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly Views.MainWindow _window;
    private readonly FileBrowserObject _browser;
    private readonly List<(string Slot, WorldValue? Data)> _events = [];

    public FileBrowserTests()
    {
        _window = TestApp.CreateWindow(_shell);
        _window.Show();
        _shell.World.ExecuteOrThrow(new CreateFolderCommand(null, "Reports", DateTimeOffset.UtcNow));
        Create("/Reports", "a.txt");
        Create("/Reports", "b.log");
        Create("/", "outside.txt");
        _shell.CreateFromPalette(TypeKeys.FileBrowser);
        _browser = (FileBrowserObject)_shell.World.Get(_shell.SelectedId!.Value);
        _shell.ObjectEventRaised += (_, e) => _events.Add((e.Slot, e.Data));
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose() => _window.Close();

    private WorldRuntime World => _shell.World;

    private FileId Create(string folder, string name) =>
        World.ExecuteOrThrow(new CreateFileCommand(World.Files.At(folder)?.Id, name, World.Contents.Add("x"u8.ToArray()), "text", DateTimeOffset.UtcNow)).FileId!.Value;

    private FileBrowserView View => (FileBrowserView)_window.ViewHost.Views[_browser.Id];
    private string[] Names => [.. View.Model!.Rows.Select(r => r.Name)];

    [AvaloniaFact]
    public void It_stays_in_its_folder_and_shows_only_the_file_types_asked_for()
    {
        Assert.Equal(["Reports", "outside.txt"], Names);
        _browser.Folder = "/Reports";
        Assert.Equal(["a.txt", "b.log"], Names);
        Assert.False(View.Model!.CanGoUp);
        Assert.False(View.Model.GoTo("/outside.txt"));
        _browser.FileTypes = "*.txt; .md";
        Assert.Equal(["a.txt"], Names);

        _browser.Folder = "/Nothing";
        Assert.Contains("/Nothing", View.Message);
        World.ExecuteOrThrow(new CreateFolderCommand(null, "Nothing", DateTimeOffset.UtcNow));
        Assert.Null(View.Message);
        Assert.Empty(Names);
        World.ExecuteOrThrow(new DeleteFileCommand(World.Files.At("/Nothing")!.Id, DateTimeOffset.UtcNow));
        Assert.NotNull(View.Message);
    }

    [AvaloniaFact]
    public void Picking_and_opening_raise_events_with_the_file_in_interact_mode_only()
    {
        var file = World.Files.At("/Reports/a.txt")!;
        View.Model!.Open(file.Id);
        View.Model.Select([file.Id]);
        Assert.Empty(_events);
        Assert.Empty(_window.FileWindows.Open);

        View.Model.Select([]);
        _shell.Mode = CanvasMode.Interact;
        View.Model.Select([file.Id]);
        Assert.Equal("/Reports/a.txt", _browser.Selected);
        View.Model.Open(file.Id);
        Assert.Equal([SlotNames.SelectionChanged, SlotNames.FileOpened], _events.Select(e => e.Slot));
        var map = Assert.IsType<MapValue>(_events[1].Data);
        Assert.Equal("a.txt", map.Entries["name"].AsString());

        // Not allowed to change files: the window it opens isn't either.
        var editor = Assert.IsType<TextFileEditor>(((FileView)((Border)Assert.Single(_window.FileWindows.Open).Content!).Child!).Child);
        Assert.True(editor.Editor.IsReadOnly);
        Assert.False(View.Model.CanEdit);
        _browser.AllowEdit = true;
        Assert.True(View.Model.CanEdit);
        _browser.View = "icons";
        Assert.True(View.Model.Icons);
    }
}
