using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Files;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The user's own folders in the Files pane (Spec 42 §3), over folders made here under the temporary folder.</summary>
public sealed class PersonalMountsTests : IDisposable
{
    private const string Telltale = "Telltale-4711";
    private static readonly ExtensionCatalog Catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "personal-mounts", Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private readonly string _own;
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly List<string> _reports = [];
    private readonly FilesViewModel _files;
    private readonly UserSettingsStore _settings;
    private readonly PersonalMountsViewModel _mounts;

    public PersonalMountsTests()
    {
        _folder = Path.Combine(_root, Telltale);
        _own = Path.Combine(_root, "Own");
        Directory.CreateDirectory(Path.Combine(_folder, "Trips", "North"));
        Directory.CreateDirectory(Path.Combine(_own, "state"));
        File.WriteAllText(Path.Combine(_folder, "readme.txt"), "hello");
        File.WriteAllText(Path.Combine(_folder, "Trips", "plan.md"), "# Plan");
        File.WriteAllText(Path.Combine(_folder, "Trips", "North", "plan b.txt"), "other");
        _settings = new UserSettingsStore(Path.Combine(_root, "settings.json"), []);
        _files = new FilesViewModel(new FilesHost(_shell.World, _shell.Run, _shell.History.BeginGroup, _reports.Add), Catalog.FileTypes, _dialogs);
        _mounts = new PersonalMountsViewModel(_settings, _files, _dialogs, () => [_own]);
    }

    public void Dispose()
    {
        _mounts.Dispose();
        _files.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string[] Names => [.. _mounts.Rows.Select(r => r.Name)];

    private async Task AddAsync(string name = "My things")
    {
        _dialogs.OpenPaths.Enqueue(_folder);
        _dialogs.Prompts.Enqueue(name);
        await _mounts.AddAsync();
        await _mounts.Loading;
    }

    private void Select(params string[] names) => _mounts.Selection = [.. _mounts.Rows.Where(r => names.Contains(r.Name))];

    [AvaloniaFact]
    public async Task Add_browse_search_rename_and_remove_leave_the_folder_alone()
    {
        await AddAsync();
        Assert.Equal(["Trips", "readme.txt"], Names);
        Select("Trips");
        await _mounts.OpenAsync();
        await _mounts.Loading;
        Assert.Equal(("Trips", "North,plan.md"), (_mounts.Folder, string.Join(",", Names)));
        _mounts.Search = "PLAN";
        await _mounts.Loading;
        Assert.Equal(["plan b.txt", "plan.md"], Names);
        Assert.Equal("Trips/North", _mounts.Rows[0].Where);

        _dialogs.Prompts.Enqueue("Travel");
        await _mounts.RenameAsync();
        var kept = Assert.Single(new UserSettingsStore(Path.Combine(_root, "settings.json"), []).Mounts);
        Assert.Equal(new PersonalMount("Travel", _folder), kept);

        _dialogs.Confirms.Enqueue(false);
        await _mounts.RemoveAsync();
        Assert.Single(_mounts.Mounts);
        await _mounts.RemoveAsync();
        Assert.Empty(_mounts.Mounts);
        Assert.Empty(_mounts.Rows);
        Assert.Equal(3, Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Length);
    }

    [AvaloniaFact]
    public async Task Our_own_folders_and_taken_names_are_refused()
    {
        foreach (var refused in new[] { _own, Path.Combine(_own, "state"), _root, Path.Combine(_root, "not there") })
        {
            _dialogs.OpenPaths.Enqueue(refused);
            _dialogs.Prompts.Enqueue("x");
            await _mounts.AddAsync();
            _dialogs.Prompts.Clear();
        }
        Assert.Equal(4, _dialogs.Errors.Count);
        Assert.Empty(_mounts.Mounts);

        await AddAsync();
        await AddAsync("MY THINGS");
        Assert.Single(_mounts.Mounts);
        Assert.Contains("already", _dialogs.Errors[^1]);

        // Written into the settings file by hand: looked at again when it is shown.
        var edited = new PersonalMount("Edited", _own);
        _settings.SetMounts([edited]);
        _mounts.Choose(edited);
        await _mounts.Loading;
        Assert.Empty(_mounts.Rows);
        Assert.Contains("can't be mounted", _mounts.Status);
    }

    [AvaloniaFact]
    public async Task Copy_into_world_is_one_step_and_tells_the_world_nothing_else()
    {
        var logged = _shell.World.Diagnostics.Entries.Count;
        var changes = 0;
        _shell.World.Changed += (_, _) => changes++;
        await AddAsync();
        _mounts.Search = "plan";
        await _mounts.Loading;
        _mounts.Search = "";
        await _mounts.Loading;
        Select("readme.txt");
        string? opened = null;
        _mounts.OpenRequested += (name, contents) => opened = $"{name}:{Encoding.UTF8.GetString(contents)}";
        await _mounts.OpenAsync();
        Assert.Equal("readme.txt:hello", opened);
        Assert.Equal((0, logged), (changes, _shell.World.Diagnostics.Entries.Count));
        Assert.Equal(0, _files.Files.Count);

        // Dropped where it can't be used: asks, and does nothing without a yes.
        Select("Trips", "readme.txt");
        _dialogs.Confirms.Enqueue(false);
        await _mounts.OfferCopyAsync();
        Assert.Equal(0, _files.Files.Count);
        _dialogs.Confirms.Enqueue(true);
        await _mounts.OfferCopyAsync();
        Assert.Equal(5, _files.Files.Count);
        var plan = _files.Files.At("/Trips/North/plan b.txt")!;
        using (var reader = new StreamReader(_shell.World.Contents.Open(plan.Content!.Value)))
            Assert.Equal("other", reader.ReadToEnd());
        Assert.DoesNotContain(_shell.World.Diagnostics.Entries, e => e.Message.Contains(Telltale, StringComparison.Ordinal));
        Assert.Empty(_reports);
        _shell.History.Undo();
        Assert.Equal(0, _files.Files.Count);
    }

    [AvaloniaFact]
    public async Task A_folder_that_goes_away_is_said_without_its_place()
    {
        await AddAsync();
        Select("readme.txt");
        Directory.Move(Path.Combine(_folder, "Trips"), Path.Combine(_root, "moved"));
        File.Delete(Path.Combine(_folder, "readme.txt"));
        await _mounts.OpenAsync();
        Assert.Contains("can't be read", Assert.Single(_dialogs.Errors));
        Assert.DoesNotContain(Telltale, _dialogs.Errors[0]);
        _mounts.GoTo("Trips");
        await _mounts.Loading;
        Assert.Empty(_mounts.Rows);
        Assert.DoesNotContain(Telltale, _mounts.Status);
    }

    [AvaloniaFact]
    public async Task The_window_belongs_to_the_app_and_its_file_has_no_world()
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = new MainWindow(shell, scripting, RendererRegistry.CreateBuiltIn(), TestApp.CreateDocument(shell, scripting));
        try
        {
            window.Show();
            var shown = window.FileWindows.ShowMounted("readme.txt", "hello"u8.ToArray(), shell.World.Types);
            window.FileWindows.CloseExcept();
            Assert.Same(shown, Assert.Single(window.FileWindows.Mounted));
            Assert.Empty(window.FileWindows.Open);
            shown.Close();
            Assert.Empty(window.FileWindows.Mounted);

            using var file = new MountedFileContext("readme.txt", "text", "hello"u8.ToArray());
            Assert.Null(file.World);
            Assert.True(file.IsReadOnly);
            Assert.False(file.Save([], out _));
            Assert.NotNull(file.CreateBeside("x.txt", "text", []));

            // A File browser's view has no way to them; only the pane is given one.
            using var browser = new FilesView(_files, window.FileViews, _dialogs);
            Assert.Null(browser.Mounted);
            await AddAsync();
            var view = new PersonalMountsView(_mounts);
            Assert.Equal(2, view.List.ItemCount);
            Assert.Equal("2 items", view.Status);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void Every_folder_of_a_run_is_its_own()
    {
        string At(string name) => Path.Combine(_root, name);
        var own = StartupOptions.Parse(["--library", At("lib"), "--settings", At("set/s.json"), "--data", At("data"), "--browser-data", At("web"), "--secrets", At("sec/s.bin")])
            .OwnFolders(At("d1/settings.json"), At("d2/secrets.bin"), At("d3"), At("local"));
        Assert.Equal(new[] { "lib", "data", "web", "set", "sec", "d3", "d1", "d2" }.Select(At), own);
    }
}
