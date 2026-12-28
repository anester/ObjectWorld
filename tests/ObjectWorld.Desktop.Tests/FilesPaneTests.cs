using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The Files pane (Spec 41 §8).</summary>
public sealed class FilesPaneTests : IDisposable
{
    private static readonly ExtensionCatalog Catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "files-pane", Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly List<string> _problems = [];
    private readonly FilesViewModel _files;

    public FilesPaneTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FilesViewModel(new FilesHost(_shell.World, _shell.Run, _shell.History.BeginGroup, _problems.Add), Catalog.FileTypes, _dialogs);
    }

    public void Dispose()
    {
        _files.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private FileId Folder(string name)
    {
        var id = _files.NewFolder()!.Value;
        Assert.True(_files.Rename(_files.Files.Find(id)!, name));
        return id;
    }

    private FileId Text(string name)
    {
        var id = _files.NewFile(_files.Creatable.Single(t => t.Id == "text"))!.Value;
        Assert.True(_files.Rename(_files.Files.Find(id)!, name));
        return id;
    }

    private string[] Names => [.. _files.Rows.Select(r => r.Name)];

    [AvaloniaFact]
    public void Folders_paths_back_forward_up_and_search()
    {
        var notes = Folder("Notes");
        _files.GoTo(notes);
        Text("todo.txt");
        Assert.Equal("/Notes", _files.PathText);
        _files.Up();
        Assert.Equal(["Notes"], Names);
        _files.Back();
        Assert.Equal(["todo.txt"], Names);
        _files.Back();
        Assert.Equal("/", _files.PathText);
        _files.Forward();
        Assert.Equal("/Notes", _files.PathText);

        Assert.True(_files.GoTo("/"));
        _files.Search = "TOD";
        Assert.Equal("/Notes", Assert.Single(_files.Rows).Where);
        Assert.True(_files.GoTo("notes/todo.txt"));
        Assert.Equal(("/Notes", 1), (_files.PathText, _files.Selection.Count));
        Assert.False(_files.GoTo("/nothing"));
        Assert.Contains("/nothing", Assert.Single(_problems));

        _shell.Run(new DeleteFileCommand(notes, DateTimeOffset.UtcNow));
        Assert.Equal("/", _files.PathText);
    }

    [AvaloniaFact]
    public void Sorting_keeps_folders_first_and_turns_around()
    {
        Text("b.txt");
        Text("a.md");
        Folder("z");
        Assert.Equal(["z", "a.md", "b.txt"], Names);
        _files.SortBy(FileSort.Name);
        Assert.Equal(["z", "b.txt", "a.md"], Names);
        _files.SortBy(FileSort.Type);
        Assert.Equal(["z", "a.md", "b.txt"], Names);
        Assert.Equal(["Folder", "Markdown", "Text"], _files.Rows.Select(r => r.TypeName));
    }

    [AvaloniaFact]
    public void Cut_copy_paste_and_duplicate_never_replace_and_are_one_undo_step()
    {
        var folder = Folder("Box");
        var a = Text("a.txt");
        var b = Text("b.txt");
        _files.Select([a, b]);
        _files.Copy();
        _files.GoTo(folder);
        Assert.True(_files.Paste());
        Assert.True(_files.Paste());
        Assert.Equal(["a (2).txt", "a.txt", "b (2).txt", "b.txt"], Names);
        Assert.True(_shell.History.Undo());
        Assert.Equal(["a.txt", "b.txt"], Names);

        _files.GoTo((FileId?)null);
        _files.Select([a, b]);
        _files.Cut();
        _files.GoTo(folder);
        Assert.True(_files.Paste());
        Assert.False(_files.CanPaste);
        Assert.Equal(4, _files.Rows.Count);
        _files.Select([a]);
        Assert.True(_files.Duplicate());

        // A folder can't go into itself, and what is inside a selected folder goes with it.
        Assert.False(_files.MoveTo([folder], folder));
        Assert.Contains("into itself", Assert.Single(_problems));
        _files.GoTo((FileId?)null);
        Assert.True(_files.CopyTo([folder, a], null));
        Assert.Equal(["Box", "Box (2)"], Names);
    }

    [AvaloniaFact]
    public async Task Delete_goes_to_the_recycle_bin_and_comes_back_beside_a_new_file_of_the_name()
    {
        var a = Text("a.txt");
        _files.Select([a]);
        Assert.True(_files.Delete());
        Text("a.txt");
        _files.ShowsRecycleBin = true;
        Assert.Equal(["a.txt"], Names);
        Assert.False(_files.CanEdit);
        _files.Select([a]);
        Assert.True(_files.RestoreSelection());
        _files.ShowsRecycleBin = false;
        Assert.Equal(["a (2).txt", "a.txt"], Names);

        _files.Select([a]);
        _files.Delete();
        _files.ShowsRecycleBin = true;
        _dialogs.Confirms.Enqueue(false);
        Assert.False(await _files.PurgeAsync(all: true));
        _dialogs.Confirms.Enqueue(true);
        Assert.True(await _files.PurgeAsync(all: true));
        Assert.Empty(_files.Rows);
    }

    [AvaloniaFact]
    public async Task Import_takes_folders_and_files_and_lists_what_it_skipped()
    {
        var source = Path.Combine(_root, "in", "Photos");
        Directory.CreateDirectory(Path.Combine(source, "empty"));
        File.WriteAllText(Path.Combine(source, "a.txt"), "hello");
        File.WriteAllText(Path.Combine(source, "big.log"), new string('x', 100));
        Text("a.txt");
        _shell.World.FileLimits = _shell.World.FileLimits with { MaxFileBytes = 50 };

        Assert.True(await _files.ImportAsync([source, Path.Combine(source, "a.txt")]));

        Assert.Equal(["Photos", "a (2).txt", "a.txt"], Names);
        var made = _files.Files.At("/Photos/a.txt")!;
        Assert.Equal(("text", "hello"), (made.TypeId, Encoding.UTF8.GetString(_shell.World.Contents.ReadAll(made.Content!.Value))));
        Assert.NotNull(_files.Files.At("/Photos/empty"));
        Assert.Contains("big.log", Assert.Single(_dialogs.Errors));
        Assert.True(_shell.History.Undo());
        Assert.Equal(["a.txt"], Names);
    }

    [AvaloniaFact]
    public async Task A_refused_import_adds_nothing()
    {
        foreach (var n in Enumerable.Range(0, 5))
            File.WriteAllText(Path.Combine(_root, $"{n}.txt"), "x");
        _shell.World.FileLimits = _shell.World.FileLimits with { MaxEntries = 3 };
        Assert.False(await _files.ImportAsync([_root]));
        Assert.Contains("Nothing was imported", Assert.Single(_problems));
        Assert.Empty(_files.Rows);
    }

    [Fact]
    public void A_cancelled_import_stops_and_links_are_not_followed()
    {
        var target = Path.Combine(_root, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "secret.txt"), "x");
        var from = Path.Combine(_root, "from");
        Directory.CreateDirectory(from);
        File.WriteAllText(Path.Combine(from, "a.txt"), "x");
        var linked = false;
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(from, "link"), target);
            linked = true;
        }
        catch (IOException) { } // making links needs a right not every Windows user has
        var contents = new InMemoryContentStore();
        var plan = Persistence.WorldFileImport.Read([from], null, FileTree.Empty, contents, WorldFileLimits.Default, _ => null, DateTimeOffset.UtcNow, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["from", "a.txt"], plan.Entries.Select(e => e.Name));
        Assert.Equal(linked ? 1 : 0, plan.Skipped.Count);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            Persistence.WorldFileImport.Read([from], null, FileTree.Empty, contents, WorldFileLimits.Default, _ => null, DateTimeOffset.UtcNow, cancellationToken: cancelled.Token));
    }

    [AvaloniaFact]
    public void Limited_to_a_folder_nothing_above_it_can_be_reached()
    {
        var box = Folder("Box");
        var outside = Text("outside.txt");
        _files.GoTo(box);
        Text("in.txt");
        Text("in.log");
        _files.Limit(box, ["txt"]);
        _files.AllowEdit = false;

        Assert.False(_files.CanGoUp);
        Assert.False(_files.GoTo("/outside.txt"));
        _files.GoTo((FileId?)null);
        Assert.Equal("/Box", _files.PathText);
        Assert.Equal(["in.txt"], Names);
        Assert.Null(_files.NewFolder());
        _files.Select([_files.Rows[0].Entry.Id]);
        Assert.False(_files.Delete());
        Assert.NotNull(_files.Files.Find(outside));
    }

    [AvaloniaFact]
    public void The_view_shows_opens_and_takes_keys()
    {
        var folder = Folder("Box");
        var a = Text("a.txt");
        var opened = new List<FileId>();
        _files.OpenRequested += (id, _) => opened.Add(id);
        using var view = new FilesView(_files, FileViewRegistry.FromCatalog(Catalog), _dialogs);
        var window = new Window { Content = view, Width = 700, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, view.List.ItemCount);
        Assert.True(view.Folders.IsVisible);
        Assert.Equal("2 items", view.Status);

        void Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            view.List.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = view.List });
            Dispatcher.UIThread.RunJobs();
        }
        view.List.SelectedItem = _files.Rows[1];
        Assert.Equal([a], _files.Selection);
        Press(Key.Enter);
        Assert.Equal([a], opened);
        Press(Key.C, KeyModifiers.Control);
        Press(Key.V, KeyModifiers.Control);
        Assert.Equal(3, view.List.ItemCount);
        Press(Key.Delete);
        _dialogs.Prompts.Enqueue("renamed.txt");
        view.List.SelectedItem = _files.Rows.Single(r => r.Entry.Id == a);
        Press(Key.F2);
        Assert.Equal("renamed.txt", _files.Files.Find(a)!.Name);
        _files.GoTo(folder);
        Press(Key.Back);
        Assert.Equal("/", _files.PathText);

        _files.SetIcons(true);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(view.List.ContainerFromIndex(0));
        window.Width = 300;
        Dispatcher.UIThread.RunJobs();
        Assert.False(view.Folders.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Twenty_thousand_files_are_virtualized()
    {
        var content = _shell.World.Contents.Add("x"u8.ToArray());
        var entries = Enumerable.Range(0, 20_000).Select(n => new FileEntry(FileId.New(), null, $"file {n}.txt", content) { TypeId = "text" }).ToList();
        _shell.World.FileLimits = WorldFileLimits.Unlimited;
        _shell.World.ExecuteOrThrow(new SetFileEntriesCommand(entries, [], DateTimeOffset.UtcNow));
        using var view = new FilesView(_files, FileViewRegistry.FromCatalog(Catalog), _dialogs);
        var window = new Window { Content = view, Width = 700, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(20_000, view.List.ItemCount);
        Assert.InRange(view.List.GetRealizedContainers().Count(), 1, 200);
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_opens_a_file_once_and_closes_it_with_its_world()
    {
        var window = TestApp.CreateWindow(_shell);
        window.Show();
        var id = window.FilesModel.NewFile(window.FilesModel.Creatable.Single(t => t.Id == "markdown"))!.Value;
        window.FilesModel.Open(id);
        window.FilesModel.Open(id);
        var open = Assert.Single(window.FileWindows.Open);
        Assert.Equal("New markdown.md", open.Title);
        window.FilesModel.Rename(window.FilesModel.Files.Find(id)!, "b.md");
        Assert.Equal("b.md", open.Title);
        window.Document.New();
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.FileWindows.Open);
        Assert.Empty(window.FilesModel.Rows);
        window.Close();
    }

    [AvaloniaFact]
    public void What_the_pane_showed_is_remembered_in_the_worlds_state()
    {
        var memory = new ExplorerMemory(_root);
        var world = Guid.NewGuid();
        Assert.Null(memory.LoadFiles(world));
        var state = new FilesViewState("/Notes", Icons: true, FileSort.Size, Descending: true, 200);
        Assert.True(memory.SaveFiles(world, state));
        Assert.Equal(state, memory.LoadFiles(world));

        _files.GoTo(Folder("Notes"));
        _files.Restore(state);
        Assert.Equal(state, _files.State);
        _files.Restore(state with { Folder = "/Gone" });
        Assert.Equal("/", _files.PathText);
    }
}
