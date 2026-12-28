using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Scripted answers for every prompt the document workflow can show.</summary>
public sealed class FakeDialogs : IDialogService
{
    public Queue<string?> OpenPaths { get; } = new();
    public Queue<string?> SavePaths { get; } = new();
    public Queue<string?> Prompts { get; } = new();
    public Queue<bool> Confirms { get; } = new();
    public Queue<string?> Choices { get; } = new();
    public List<string> Chosen { get; } = [];
    public List<string> Errors { get; } = [];
    /// <summary>What to do when folders are asked for: true goes on, if they are all there by then. Cancels when not set.</summary>
    public Func<RequiredMountsViewModel, Task<bool>>? OnRequiredMounts { get; set; }

    /// <summary>Each time folders were asked for, and by whom.</summary>
    public List<RequiredMountsViewModel> MountsAsked { get; } = [];

    public async Task<bool> AskRequiredMountsAsync(RequiredMountsViewModel mounts)
    {
        await mounts.Checking; // a slow computer may ask before it has looked; the user would press Open then
        if (mounts.CanAccept)
            return true;
        MountsAsked.Add(mounts);
        return OnRequiredMounts is { } answer && await answer(mounts);
    }

    public string? FormFieldsResult { get; set; }
    public string? FormFieldsSeen { get; private set; }

    public Task<string?> EditFormFieldsAsync(string fieldsJson)
    {
        FormFieldsSeen = fieldsJson;
        return Task.FromResult(FormFieldsResult);
    }

    public Task<string?> PickOpenPathAsync(string title, string? startDirectory) => Task.FromResult(OpenPaths.Dequeue());
    public Task<string?> PickSavePathAsync(string suggestedFileName, string? startDirectory) => Task.FromResult(SavePaths.Dequeue());
    public Task<string?> PickMarkdownSavePathAsync(string title, string suggestedFileName) => Task.FromResult(SavePaths.Dequeue());
    public Task<string?> PickAppSavePathAsync(string suggestedFileName) => Task.FromResult(SavePaths.Dequeue());
    /// <summary>The questions that were asked.</summary>
    public List<string> Asked { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel)
    {
        Asked.Add(message);
        return Task.FromResult(!Confirms.TryDequeue(out var answer) || answer);
    }

    public Task<string?> ChooseAsync(string title, string message, IReadOnlyList<string> choices)
    {
        Chosen.AddRange(choices);
        return Task.FromResult(Choices.TryDequeue(out var choice) ? choice : null);
    }

    public Task<string?> PromptTextAsync(string title, string label, string initial) => Task.FromResult(Prompts.TryDequeue(out var text) ? text : null);

    /// <summary>What the file and folder pickers were last asked: (title, filter, start directory).</summary>
    public List<(string Title, string? Filter, string? Start)> PathPicks { get; } = [];

    /// <summary>The paths to pick from the world's own files, and what there was to pick from.</summary>
    public Queue<string?> WorldFiles { get; } = new();
    public List<string> WorldFilesOffered { get; } = [];

    public Task<string?> PickWorldFileAsync(string title, IReadOnlyList<string> paths, string? current)
    {
        WorldFilesOffered.AddRange(paths);
        return Task.FromResult(WorldFiles.TryDequeue(out var path) ? path : null);
    }

    public Task<string?> PickFilePathAsync(string title, string? filter, string? startDirectory)
    {
        PathPicks.Add((title, filter, startDirectory));
        return Task.FromResult(OpenPaths.TryDequeue(out var path) ? path : null);
    }

    public Task<string?> PickFolderPathAsync(string title, string? startDirectory)
    {
        PathPicks.Add((title, null, startDirectory));
        return Task.FromResult(OpenPaths.TryDequeue(out var path) ? path : null);
    }

    public Task ShowErrorAsync(string title, string message)
    {
        lock (Errors)
            Errors.Add($"{title}: {message}");
        return Task.CompletedTask;
    }
}

/// <summary>Spec 1b: the open world as a member of the library.</summary>
public sealed class DocumentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "library", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeDialogs _dialogs = new();
    private readonly List<IDisposable> _cleanup = [];

    /// <summary>This test class's own folder for files made outside the library: nothing shared that another test could delete.</summary>
    private readonly string _scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "library-files", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        foreach (var item in _cleanup)
            item.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        try { Directory.Delete(_scratch, recursive: true); } catch (IOException) { }
    }

    private sealed record App(ShellViewModel Shell, ScriptingViewModel Scripting, DocumentViewModel Document)
    {
        public WorldLibrary Library => Document.Library;
    }

    /// <summary>A fresh app over the same library folder, as after a restart.</summary>
    private App Start(bool start = true, string? stateFolder = null)
    {
        var shell = TestApp.CreateShell();
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler, _time, stateFolder: stateFolder);
        var document = new DocumentViewModel(shell, scripting, new WorldLibrary(_root, _time), _dialogs, time: _time);
        _cleanup.Add(scripting);
        _cleanup.Add(document);
        if (start)
            Assert.True(document.StartAsync().GetAwaiter().GetResult());
        return new App(shell, scripting, document);
    }

    private static void Restart(App app)
    {
        app.Document.Leave();
        app.Shell.World.Close();
    }

    [Fact]
    public void AnEmptyLibrary_StartsWithATrustedUntitledWorld()
    {
        var app = Start();
        Assert.Equal("Untitled world", app.Document.Title);
        Assert.Equal("Untitled world — ObjectWorld", app.Document.WindowTitle);
        Assert.NotNull(app.Document.CurrentId);
        Assert.True(app.Scripting.IsTrusted);
        Assert.Single(app.Library.Worlds);
    }

    [Fact]
    public void Startup_ReopensTheLastWorld_WithItsContentAndWorkspace()
    {
        var app = Start();
        app.Document.Rename("Dashboard");
        app.Shell.World.Create<LabelObject>("Hello");
        app.Scripting.WorkspaceText = "Print(42);";
        Restart(app);

        var again = Start();
        Assert.Equal("Dashboard", again.Document.Title);
        Assert.NotNull(again.Shell.World.Find("Hello"));
        Assert.Equal("Print(42);", again.Scripting.WorkspaceText);
    }

    [Fact]
    public void Changes_AreSavedAfterAQuietPeriod_AndCtrlSSavesAtOnce()
    {
        var app = Start();
        app.Document.Rename("Autosaved");
        var label = app.Shell.World.Create<LabelObject>("L");
        Assert.Equal(SaveState.Pending, app.Document.State);
        Assert.Equal("Saving…", app.Document.SaveStatus);

        _time.Advance(TimeSpan.FromSeconds(2));
        label.Text = "still typing"; // restarts the countdown
        _time.Advance(TimeSpan.FromSeconds(2));
        app.Shell.Dispatcher().RunPending();
        Assert.Equal(SaveState.Pending, app.Document.State);

        _time.Advance(TimeSpan.FromSeconds(2));
        app.Shell.Dispatcher().RunPending();
        Assert.Equal(SaveState.Saved, app.Document.State);
        Assert.False(app.Document.IsDirty);
        Assert.Contains("still typing", File.ReadAllText(app.Library.PathOf(app.Document.CurrentId!.Value)));

        label.Text = "now";
        Assert.True(app.Document.SaveNow());
        Assert.Contains("\"now\"", File.ReadAllText(app.Library.PathOf(app.Document.CurrentId!.Value)));
    }

    [Fact]
    public void AnUntouchedUntitledWorld_IsDiscardedWhenLeft_AnythingElseIsKept()
    {
        var app = Start();
        var first = app.Document.CurrentId!.Value;
        Assert.True(app.Document.New()); // leaving the empty first world discards it
        Assert.Null(app.Library.Find(first));

        app.Shell.World.Create<LabelObject>("Keep me");
        var kept = app.Document.CurrentId!.Value;
        app.Document.New();
        Assert.NotNull(app.Library.Find(kept));
        Assert.Equal(2, app.Library.Worlds.Count); // the kept one and the new untitled one
    }

    [Fact]
    public async Task Imports_AreUntrusted_UntilTrustedOnce_WhichIsRemembered()
    {
        var source = TestApp.CreateShell();
        var button = source.World.Create<ButtonObject>("Go");
        button.SetBehavior(SlotNames.Click, "Print(1);");
        var file = Path.Combine(_scratch, $"{Guid.NewGuid():N}.oworld.json");
        File.WriteAllBytes(file, WorldDocumentSerializer.Serialize(source.World.CaptureSnapshot(), WorldMetadata.Empty, _time.GetUtcNow()));

        var app = Start();
        _dialogs.OpenPaths.Enqueue(file);
        Assert.True(await app.Document.ImportAsync());
        Assert.False(app.Scripting.IsTrusted);
        Assert.Equal("imported", app.Library.Find(app.Document.CurrentId!.Value)!.Origin);

        app.Scripting.TrustWorld();
        Restart(app);
        var again = Start();
        Assert.True(again.Scripting.IsTrusted); // never re-trusted
    }

    [Fact]
    public void YourOwnWorlds_StayTrusted_ButOutsideEditsToTheirCodeAreNot()
    {
        var app = Start();
        app.Document.Rename("Mine");
        var button = app.Shell.World.Create<ButtonObject>("Go");
        app.Shell.Run(new BindBehaviorCommand(button.Id, SlotNames.Click, "Print(1);")); // edited in the app
        Restart(app);

        var again = Start();
        Assert.True(again.Scripting.IsTrusted);
        var id = again.Document.CurrentId!.Value;
        Restart(again);

        var path = again.Library.PathOf(id);
        File.WriteAllText(path, File.ReadAllText(path).Replace("Print(1);", "Print(2);"));
        var third = Start();
        Assert.False(third.Scripting.IsTrusted);
        Assert.Contains("changed outside", third.Shell.StatusMessage);
    }

    [Fact]
    public async Task Samples_OpenTheirLibraryCopy_UnlessYouRenamedIt()
    {
        var app = Start();
        Assert.True(await app.Document.OpenSampleAsync("counter"));
        var sample = app.Document.CurrentId!.Value;
        Assert.Equal("Counter sample", app.Document.Title);
        Assert.True(app.Scripting.IsTrusted);

        app.Document.New();
        await app.Document.OpenSampleAsync("counter");
        Assert.Equal(sample, app.Document.CurrentId); // the same copy, not another

        app.Document.Rename("My counter");
        app.Document.New();
        await app.Document.OpenSampleAsync("counter");
        Assert.NotEqual(sample, app.Document.CurrentId); // yours is left alone
        Assert.Equal(["Counter sample", "My counter"], app.Library.Worlds.Select(w => w.Title).Order());
    }

    [Fact]
    public async Task Duplicate_Export_AndRenameViaPrompt()
    {
        var app = Start();
        app.Document.Rename("Report");
        app.Shell.World.Create<LabelObject>("Body");

        Assert.True(await app.Document.DuplicateAsync());
        Assert.Equal("Report copy", app.Document.Title);
        Assert.NotNull(app.Shell.World.Find("Body"));

        var exported = Path.Combine(_scratch, $"{Guid.NewGuid():N}");
        _dialogs.SavePaths.Enqueue(exported);
        Assert.True(await app.Document.ExportAsync());
        Assert.True(File.Exists(exported + ".oworld.json")); // the extension is added

        _dialogs.Prompts.Enqueue("Report v2");
        Assert.True(await app.Document.RenameAsync());
        Assert.Equal("Report v2 — ObjectWorld", app.Document.WindowTitle);
    }

    [Fact]
    public async Task Export_SaysThatADataMapNamesTables_AndStopsWhenThatIsNotWanted()
    {
        var app = Start();
        var world = app.Shell.World;
        Assert.True(world.Execute(new ObjectWorld.Core.Files.CreateFileCommand(null, "Shop.owdatamap", world.Contents.Add(new MemoryStream("{}"u8.ToArray())), "sqltools.datamap", DateTimeOffset.UnixEpoch)).Succeeded);
        _dialogs.Confirms.Enqueue(false);
        Assert.False(await app.Document.ExportAsync()); // no file was asked for: the fake has none
        Assert.Empty(_dialogs.Confirms);
    }

    [Fact]
    public async Task ExportWithState_ThenImport_AttachesTheStateToTheNewWorld()
    {
        var app = Start();
        app.Document.Rename("Stateful");
        app.Scripting.State.SetValue("shared", "k", "\"kept\"");
        app.Scripting.State.Insert("log", new Dictionary<string, object?> { ["n"] = 5L });
        var file = Path.Combine(_scratch, $"{Guid.NewGuid():N}");
        _dialogs.SavePaths.Enqueue(file);
        _dialogs.Confirms.Enqueue(true); // include state
        Assert.True(await app.Document.ExportAsync());
        Assert.True(File.Exists(file + ".oworld.json"));
        Assert.True(File.Exists(file + ".oworld-state"));
        var first = app.Document.CurrentId;

        _dialogs.Confirms.Enqueue(true); // import its state too
        Assert.True(await app.Document.ImportAsync(file + ".oworld.json"));

        Assert.NotEqual(first, app.Document.CurrentId);
        Assert.Equal("\"kept\"", app.Scripting.State.GetValue("shared", "k"));
        Assert.Equal(1, app.Scripting.State.Count("log"));
    }

    [Fact]
    public async Task ExportWithoutState_WritesNoStateFile_AndImportDeclinedLeavesNone()
    {
        var app = Start();
        app.Scripting.State.SetValue("shared", "k", "1");
        var file = Path.Combine(_scratch, $"{Guid.NewGuid():N}");
        _dialogs.SavePaths.Enqueue(file);
        _dialogs.Confirms.Enqueue(false);
        Assert.True(await app.Document.ExportAsync());
        Assert.False(File.Exists(file + ".oworld-state"));

        File.Copy(file + ".oworld.json", file + "-b.oworld.json");
        app.Scripting.State.ExportTo(file + "-b.oworld-state");
        _dialogs.Confirms.Enqueue(false);
        Assert.True(await app.Document.ImportAsync(file + "-b.oworld.json"));
        Assert.Null(app.Scripting.State.GetValue("shared", "k"));
    }

    [Fact]
    public async Task StateExport_ImportAndClear_GoThroughTheDialogs()
    {
        var app = Start();
        app.Scripting.State.SetValue("shared", "k", "1");
        app.Scripting.State.Insert("log", new Dictionary<string, object?> { ["n"] = 5L });
        var file = Path.Combine(_scratch, $"{Guid.NewGuid():N}");
        _dialogs.SavePaths.Enqueue(file);
        Assert.True(await app.Document.ExportStateAsync());
        Assert.True(File.Exists(file + ".oworld-state"));
        Assert.Contains("Table log: 1 rows", app.Document.StateSummary());

        _dialogs.Choices.Enqueue("Clear all");
        _dialogs.Confirms.Enqueue(true);
        Assert.True(await app.Document.ShowStateAsync()); // Clear all
        Assert.Equal(0, app.Scripting.State.Info().Keys);

        _dialogs.OpenPaths.Enqueue(file + ".oworld-state");
        _dialogs.Confirms.Enqueue(false);
        Assert.False(await app.Document.ImportStateAsync()); // declined
        Assert.Equal(0, app.Scripting.State.Info().Keys);

        _dialogs.OpenPaths.Enqueue(file + ".oworld-state");
        _dialogs.Confirms.Enqueue(true);
        Assert.True(await app.Document.ImportStateAsync());
        Assert.Equal("1", app.Scripting.State.GetValue("shared", "k"));
        Assert.Equal(1, app.Scripting.State.Count("log"));
    }

    [Fact]
    public async Task StatePage_ClearsOneTable_AndOpensTheFolder()
    {
        var app = Start();
        app.Scripting.State.SetValue("shared", "k", "1");
        app.Scripting.State.Insert("log", new Dictionary<string, object?> { ["n"] = 5L });
        app.Scripting.State.Insert("other", new Dictionary<string, object?> { ["n"] = 6L });

        _dialogs.Choices.Enqueue("Clear table log");
        _dialogs.Confirms.Enqueue(false); // declined: nothing happens
        Assert.False(await app.Document.ShowStateAsync());
        Assert.Equal(1, app.Scripting.State.Count("log"));

        _dialogs.Choices.Enqueue("Clear table log");
        _dialogs.Confirms.Enqueue(true);
        Assert.True(await app.Document.ShowStateAsync());
        Assert.Equal(0, app.Scripting.State.Count("log"));
        Assert.Equal(1, app.Scripting.State.Count("other"));
        Assert.Equal("1", app.Scripting.State.GetValue("shared", "k"));
        Assert.Contains("Clear table other", _dialogs.Chosen);

    }

    [Fact]
    public async Task StatePage_OpensTheStateFolder_WhenTheStateIsAFile()
    {
        var app = Start(stateFolder: Path.Combine(_root, "state"));
        app.Scripting.State.SetValue("shared", "k", "1");
        string? opened = null;
        app.Document.OpenStateFolder = path => opened = path;
        _dialogs.Choices.Enqueue("Open folder");

        await app.Document.ShowStateAsync();

        Assert.NotNull(opened);
        Assert.Equal(app.Scripting.StatePath, opened);
        Assert.True(File.Exists(opened));
    }

    [Fact]
    public async Task ACorruptWorld_DoesNotReplaceTheOpenOne()
    {
        var app = Start();
        app.Shell.World.Create<LabelObject>("Current");
        var current = app.Document.CurrentId!.Value;
        app.Document.New();
        var broken = app.Document.CurrentId!.Value;
        app.Shell.World.Create<LabelObject>("Doomed");
        await app.Document.OpenAsync(current);
        File.WriteAllText(app.Library.PathOf(broken), "{ not a world");

        Assert.False(await app.Document.OpenAsync(broken));
        Assert.Equal(current, app.Document.CurrentId);
        Assert.Contains(_dialogs.Errors, e => e.StartsWith("Could not open world"));
    }

    [Fact]
    public void AFailedSave_KeepsTheChanges_AndSaysSo()
    {
        var app = Start();
        app.Shell.World.Create<LabelObject>("L");
        var path = app.Library.PathOf(app.Document.CurrentId!.Value);
        app.Document.SaveNow();
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            app.Shell.World.Create<LabelObject>("More");
            Assert.False(app.Document.SaveNow());
            Assert.Equal(SaveState.Failed, app.Document.State);
            Assert.StartsWith("Not saved:", app.Document.SaveStatus);
            Assert.True(app.Document.IsDirty);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
        Assert.True(app.Document.SaveNow());
        Assert.Equal(SaveState.Saved, app.Document.State);
    }

    [Fact]
    public async Task EarlierVersions_CanBeRestored()
    {
        var app = Start();
        var label = app.Shell.World.Create<LabelObject>("L");
        label.Text = "morning";
        app.Document.SaveNow();
        _time.Advance(TimeSpan.FromMinutes(10));
        label.Text = "afternoon";
        app.Document.SaveNow();

        Assert.Equal(2, app.Document.Versions.Count); // the world as created, and as it was this morning
        var version = app.Document.Versions[0];
        Assert.True(await app.Document.RestoreVersionAsync(version));
        Assert.Equal("morning", app.Shell.World.Find<LabelObject>("L")!.Text);
        Assert.True(app.Scripting.IsTrusted);
    }

    [Fact]
    public void TrashingTheOpenWorld_SwitchesToAnother()
    {
        var app = Start();
        app.Document.Rename("Older");
        app.Shell.World.Create<LabelObject>("A");
        var older = app.Document.CurrentId!.Value;
        app.Document.New();
        app.Document.Rename("Newer");
        var newer = app.Document.CurrentId!.Value;

        app.Document.MoveToTrash(newer);
        Assert.Equal(older, app.Document.CurrentId);
        Assert.Equal(["Newer"], app.Library.Trash.Select(w => w.Title));
    }
}
