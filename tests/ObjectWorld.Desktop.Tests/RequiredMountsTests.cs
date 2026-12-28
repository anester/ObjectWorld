using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>A world opens, and an app starts, only when their required folders are there (Spec 42 §5).</summary>
public sealed class RequiredMountsTests : IDisposable
{
    private const string Telltale = "Telltale-4712";
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "required-mounts", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _folder;
    private readonly FakeDialogs _dialogs = new();
    private readonly List<IDisposable> _cleanup = [];

    public RequiredMountsTests()
    {
        _folder = Directory.CreateDirectory(Path.Combine(_root, Telltale)).FullName; // empty, which is enough
        Directory.CreateDirectory(Path.Combine(_root, "Own"));
    }

    public void Dispose()
    {
        foreach (var each in _cleanup)
            each.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed record App(ShellViewModel Shell, ScriptingViewModel Scripting, DocumentViewModel Document)
    {
        public WorldLibrary Library => Document.Library;
        public string Title => Document.Title;
    }

    /// <summary>The app over this test's library and data folder, as after a restart.</summary>
    private App Start(IDialogService? dialogs = null)
    {
        var shell = TestApp.CreateShell();
        shell.MountChoices = new MountChoices(Path.Combine(_root, "data"));
        shell.OwnFolders = () => [Path.Combine(_root, "Own")];
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var document = new DocumentViewModel(shell, scripting, new WorldLibrary(Path.Combine(_root, "library")), dialogs ?? _dialogs);
        _cleanup.AddRange([scripting, document]);
        return new App(shell, scripting, document);
    }

    private static MountDeclaration Music => new() { Name = "Music", Purpose = "Songs to play", Required = true };

    private static void Declare(ShellViewModel shell, ObjectId on, params MountDeclaration[] mounts) =>
        Assert.True(shell.Run(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write(mounts)))).Succeeded);

    /// <summary>A world that is open, and another in the library that requires a folder and has an earlier version.</summary>
    private static (Guid Plain, Guid Needy) TwoWorlds(App app)
    {
        app.Document.New();
        app.Document.Rename("Needy");
        Declare(app.Shell, app.Shell.World.RootId, Music);
        app.Shell.World.Create<LabelObject>("Player");
        app.Document.SaveNow();
        var needy = app.Document.CurrentId!.Value;
        app.Document.New();
        app.Document.Rename("Plain");
        app.Shell.World.Create<LabelObject>("Mine");
        app.Document.SaveNow();
        return (app.Document.CurrentId!.Value, needy);
    }

    private static SampleWorld NeedySample => new("needy", "Needy sample", environment =>
    {
        var world = environment.CreateWorld();
        world.ExecuteOrThrow(new SetPropertyCommand(world.RootId, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write([Music]))));
        return world;
    }, "");

    [AvaloniaTheory]
    [InlineData("open")]
    [InlineData("library")]
    [InlineData("run by title")]
    [InlineData("run by id")]
    [InlineData("import")]
    [InlineData("sample")]
    [InlineData("safe mode")]
    public async Task Every_way_in_asks_first_and_cancelling_leaves_the_open_world_as_it_was(string way)
    {
        var app = Start();
        var (plain, needy) = TwoWorlds(app);
        var file = Path.Combine(_root, "Brought.oworld.json");
        app.Library.Export(needy, file);
        app.Scripting.SafeMode = way == "safe mode";
        var before = app.Shell.World;
        var used = app.Library.Find(needy)!.LastOpened;
        Task<bool> Enter() => way switch
        {
            "library" => new LibraryViewModel(app.Document, _dialogs) is var library ? library.OpenAsync(library.Rows.Single(r => r.Title == "Needy")) : null!,
            "run by title" => app.Document.StartRunAsync("needy"),
            "run by id" => app.Document.StartRunAsync(needy.ToString()),
            "import" => app.Document.ImportAsync(file),
            "sample" => app.Document.OpenSampleAsync(NeedySample),
            _ => app.Document.OpenAsync(needy),
        };

        Assert.False(await Enter());
        var asked = Assert.Single(_dialogs.MountsAsked);
        Assert.Equal(("Music", false), (Assert.Single(asked.Rows).Mount.Name, asked.CanAccept));
        Assert.Same(before, app.Shell.World);
        Assert.False(before.IsClosed);
        Assert.Equal(plain, app.Document.CurrentId);
        Assert.NotNull(before.Find("Mine"));
        Assert.Equal(used, app.Library.Find(needy)!.LastOpened); // it wasn't opened, so it isn't the most recent one either
        Assert.Equal(way == "import" ? 3 : 2, app.Library.Worlds.Count); // an import is kept all the same

        // Going on without a folder isn't possible; with an empty one it is.
        _dialogs.OnRequiredMounts = _ => Task.FromResult(true);
        Assert.False(await Enter());
        Assert.Equal(plain, app.Document.CurrentId);
        _dialogs.OpenPaths.Enqueue(_folder);
        _dialogs.OnRequiredMounts = mounts => mounts.ChooseAsync("Music", _dialogs);
        Assert.True(await Enter());
        Assert.NotEqual(plain, app.Document.CurrentId);
        Assert.True(before.IsClosed);
        Assert.DoesNotContain(app.Shell.World.Diagnostics.Entries, e => e.Message.Contains(Telltale, StringComparison.Ordinal));

        if (way is "import")
            return; // every import is a world of its own, with its own folders
        app.Document.New();
        _dialogs.MountsAsked.Clear();
        Assert.True(await Enter());
        Assert.Empty(_dialogs.MountsAsked);

        // The folder is gone, such as a drive that was unplugged: asked again, and Try again finds it once it is back.
        app.Document.New();
        Directory.Delete(_folder);
        _dialogs.OnRequiredMounts = null;
        Assert.False(await Enter());
        Assert.NotNull(Assert.Single(Assert.Single(_dialogs.MountsAsked).Rows).Folder);
        _dialogs.OnRequiredMounts = async mounts =>
        {
            Directory.CreateDirectory(_folder);
            await mounts.CheckAsync();
            return true;
        };
        Assert.True(await Enter());
    }

    [AvaloniaFact]
    public async Task At_startup_cancelling_shows_the_library()
    {
        var first = Start();
        var (_, needy) = TwoWorlds(first);
        first.Shell.MountChoices.Set(needy, null, "Music", _folder);
        Assert.True(await first.Document.OpenAsync(needy)); // the most recent one now
        first.Document.Leave();
        Assert.True(await Start().Document.StartAsync());
        Assert.Empty(_dialogs.MountsAsked);

        first.Shell.MountChoices.Set(needy, null, "Music", null);
        var shown = 0;
        var closed = Start();
        closed.Document.LibraryShower = () => { shown++; return Task.CompletedTask; };
        Assert.True(await closed.Document.StartAsync());
        Assert.Equal((1, 1), (shown, _dialogs.MountsAsked.Count)); // it doesn't go on to ask for the next world
        Assert.Equal("Untitled world", closed.Title); // nothing chosen there: a new world, which is saved like any other
        Assert.NotNull(closed.Document.CurrentId);
        closed.Document.Leave();

        var chosen = Start();
        chosen.Document.LibraryShower = () => chosen.Document.OpenAsync(chosen.Library.Worlds.Single(w => w.Title == "Plain").Id);
        Assert.True(await chosen.Document.StartAsync());
        Assert.Equal("Plain", chosen.Title);

        var run = Start();
        run.Document.LibraryShower = () => { shown++; return Task.CompletedTask; };
        Assert.False(await run.Document.StartRunAsync("Needy"));
        Assert.Equal(2, shown);
        Assert.NotEqual(needy, run.Document.CurrentId);
    }

    [AvaloniaFact]
    public async Task Restoring_a_version_and_reloading_ask_too()
    {
        var app = Start();
        app.Document.New();
        Declare(app.Shell, app.Shell.World.RootId, Music);
        app.Document.SaveNow();
        var id = app.Document.CurrentId!.Value;
        var saved = File.ReadAllBytes(app.Library.PathOf(id));
        Declare(app.Shell, app.Shell.World.RootId);
        app.Shell.World.Create<LabelObject>("Later");
        app.Document.SaveNow();
        var path = Path.Combine(_root, "old.oworld.json");
        File.WriteAllBytes(path, saved);
        var version = new WorldVersion(DateTimeOffset.UtcNow, path);
        var now = File.ReadAllBytes(app.Library.PathOf(id));

        Assert.False(await app.Document.RestoreVersionAsync(version));
        Assert.NotNull(app.Shell.World.Find("Later"));
        Assert.Equal(now, File.ReadAllBytes(app.Library.PathOf(id))); // nor was the saved world replaced
        File.WriteAllBytes(app.Library.PathOf(id), saved);
        Assert.False(await app.Document.ReloadAsync());
        Assert.NotNull(app.Shell.World.Find("Later"));
        Assert.Equal(2, _dialogs.MountsAsked.Count);

        app.Shell.MountChoices.Set(id, null, "Music", _folder);
        Assert.True(await app.Document.RestoreVersionAsync(version));
        Assert.DoesNotContain(app.Shell.World.CaptureSnapshot().Objects.Values, o => o.Name == "Later");
        Assert.True(await app.Document.ReloadAsync());
        Assert.Equal(2, _dialogs.MountsAsked.Count);
    }

    [AvaloniaFact]
    public async Task The_library_works_without_the_folders_and_there_is_no_lockout()
    {
        var app = Start();
        var (plain, needy) = TwoWorlds(app);
        var library = new LibraryViewModel(app.Document, _dialogs);
        LibraryRow Row(string title) => library.Rows.Single(r => r.Title == title);
        _dialogs.Prompts.Enqueue("Needy too");
        Assert.True(await library.RenameAsync(Row("Needy")));
        Assert.True(await library.DuplicateAsync(Row("Needy too")));
        _dialogs.SavePaths.Enqueue(Path.Combine(_root, "Out.oworld.json"));
        Assert.True(await library.ExportAsync(Row("Needy too")));
        library.Delete(Row("Needy too copy"));

        // Deleting the open world is no moment to be asked: what is shown next needs no folder.
        library.Delete(Row("Plain"));
        Assert.NotNull(app.Document.CurrentId);
        Assert.NotEqual(needy, app.Document.CurrentId);
        Assert.NotEqual(plain, app.Document.CurrentId);
        Assert.Empty(_dialogs.MountsAsked);
    }

    [AvaloniaFact]
    public async Task An_optional_mount_never_asks_and_a_folder_that_goes_leaves_the_world_open()
    {
        var app = Start();
        var (plain, needy) = TwoWorlds(app);
        app.Shell.MountChoices.Set(needy, null, "Music", _folder);
        Assert.True(await app.Document.OpenAsync(needy));
        Declare(app.Shell, app.Shell.World.RootId, Music, new MountDeclaration { Name = "Pictures" });
        Assert.True(await app.Document.OpenAsync(plain));
        Assert.True(await app.Document.OpenAsync(needy));
        Directory.Delete(_folder);
        app.Shell.World.Create<LabelObject>("Still here");
        Assert.True(app.Document.SaveNow());
        Assert.Equal(needy, app.Document.CurrentId);
        Assert.Empty(_dialogs.MountsAsked);
    }

    [AvaloniaFact]
    public async Task Making_a_mount_required_asks_right_then()
    {
        var shell = Start().Shell;
        var root = shell.World.RootId;
        MountDeclaration optional = Music with { Required = false }, pictures = new() { Name = "Pictures" };
        Declare(shell, root, optional);
        var wanted = MountDeclarations.Write([Music, pictures]);

        Assert.Equal(MountDeclarations.Write([optional, pictures]), await shell.SettleMountsAsync(root, wanted)); // cancelled
        Assert.Equal(MountNeed.Declare, Assert.Single(_dialogs.MountsAsked).Need);
        _dialogs.OpenPaths.Enqueue(_folder);
        _dialogs.OnRequiredMounts = mounts => mounts.ChooseAsync("Music", _dialogs);
        Assert.Equal(wanted, await shell.SettleMountsAsync(root, wanted));

        // Another edit of a mount that is required already doesn't ask again.
        Declare(shell, root, Music);
        shell.MountChoices.Set(shell.World.WorldId, null, "Music", null);
        Assert.Equal(wanted, await shell.SettleMountsAsync(root, wanted));
        Assert.Equal(2, _dialogs.MountsAsked.Count);
    }

    [AvaloniaFact]
    public async Task An_app_starts_only_with_its_folders()
    {
        var app = Start();
        app.Document.New();
        var shell = app.Shell;
        var player = shell.Run(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        Declare(shell, player, Music);
        app.Document.SaveNow();
        shell.MountChoices.Set(shell.World.WorldId, null, "Music", _folder); // the world's own: no use to the app

        // By a click: the dialog. By a script: an error, and never the dialog.
        Assert.False(await app.Scripting.LaunchAppAsync(player));
        Assert.Equal(MountNeed.StartApp, Assert.Single(_dialogs.MountsAsked).Need);
        var error = Assert.Throws<WorldException>(() => shell.World.Get<AppObject>(player).Launch());
        Assert.Contains("'Music'", error.Message);
        Assert.Single(_dialogs.MountsAsked);

        // Running it in the app editor is starting it as well.
        var run = new RunModeViewModel(shell, app.Document, app.Scripting);
        Assert.True(shell.EditApp(player));
        Assert.False(await run.EnterAsync());
        Assert.False(run.IsRunning);
        shell.CloseAppEditor();
        Assert.Empty(app.Scripting.Apps!.All);

        _dialogs.OpenPaths.Enqueue(_folder);
        _dialogs.OnRequiredMounts = mounts => mounts.ChooseAsync("Music", _dialogs);
        Assert.True(await app.Scripting.LaunchAppAsync(player));
        Assert.Equal(_folder, _dialogs.PathPicks[^1].Start); // the world's folder is only suggested
        shell.World.Get<AppObject>(player).Launch();
        Assert.Equal(2, app.Scripting.Apps.All.Count);
        Assert.Equal(3, _dialogs.MountsAsked.Count);

        // Gone while they run: they keep running, but no other one starts, and none is closed to be started again.
        Directory.Delete(_folder);
        _dialogs.OnRequiredMounts = null;
        error = Assert.Throws<WorldException>(() => shell.World.Get<AppObject>(player).Launch());
        Assert.DoesNotContain(Telltale, error.Message);
        var document = shell.World.GetSnapshot(player).App!;
        shell.World.ExecuteOrThrow(new SetAppDocumentCommand(player, document with { WorkspaceText = "// newer" }));
        Assert.Equal(2, app.Scripting.Apps.Outdated(player).Count);
        await app.Scripting.RestartAppAsync(player);
        Assert.Throws<WorldException>(() => app.Scripting.Apps.RestartOutdated(player));
        Assert.Equal(2, app.Scripting.Apps.Outdated(player).Count);
        Assert.All(app.Scripting.Apps.All, i => Assert.False(i.IsClosed));
        Assert.DoesNotContain(shell.World.Diagnostics.Entries, e => e.Message.Contains(Telltale, StringComparison.Ordinal));

        // Bringing the running one to the front starts nothing.
        shell.World.ExecuteOrThrow(new SetPropertyCommand(player, PropertyKeys.SingleInstance, WorldValue.Of(true)));
        var before = _dialogs.MountsAsked.Count;
        Assert.True(await app.Scripting.LaunchAppAsync(player));
        shell.World.Get<AppObject>(player).Launch();
        Assert.Equal((before, 2), (_dialogs.MountsAsked.Count, app.Scripting.Apps.All.Count));
    }

    [AvaloniaFact]
    public async Task The_dialog_lists_what_is_missing_and_opens_only_with_all_of_it()
    {
        var choices = new MountChoices(null);
        var world = Guid.NewGuid();
        choices.Set(world, null, "Pictures", Path.Combine(_root, "Gone"));
        var model = new RequiredMountsViewModel(MountNeed.OpenWorld, "Jukebox", world, null, [Music, new() { Name = "Pictures", Required = true }], choices, () => [Path.Combine(_root, "Own")]);
        await model.CheckAsync();
        var dialog = new RequiredMountsDialog(model, _dialogs);
        dialog.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Button Named(string name) => dialog.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name || b.Content as string == name);
        string Shown() => string.Join('\n', dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        async Task Choose(string name, string folder)
        {
            _dialogs.OpenPaths.Enqueue(folder);
            Assert.Equal(!folder.EndsWith("Own", StringComparison.Ordinal), await model.ChooseAsync(name, _dialogs));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        Assert.Contains("Jukebox", Shown());
        Assert.Contains("Songs to play", Shown());
        Assert.Contains("will be able to read the files", Shown());
        Assert.False(Named("Open").IsEnabled);
        Assert.True(Named("Try again").IsVisible);
        Assert.NotNull(Named("Choose folder for Music"));

        await Choose("Music", Path.Combine(_root, "Own")); // refused, as everywhere
        Assert.Single(_dialogs.Errors);
        await Choose("Music", _folder);
        Assert.False(Named("Open").IsEnabled);
        Directory.CreateDirectory(Path.Combine(_root, "Gone"));
        await model.CheckAsync();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.True(Named("Open").IsEnabled);
        dialog.Close();
    }
}
