using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Scripted answers for the document workflow's prompts.</summary>
internal sealed class FakeDialogs : IDialogService
{
    public Queue<string?> OpenPaths { get; } = new();
    public Queue<string?> SavePaths { get; } = new();
    public Queue<UnsavedChoice> UnsavedChoices { get; } = new();
    public List<string> Errors { get; } = [];
    public int UnsavedPrompts { get; private set; }

    public Task<string?> PickOpenPathAsync(string title, string? startDirectory) => Task.FromResult(OpenPaths.Dequeue());
    public Task<string?> PickSavePathAsync(string suggestedFileName, string? startDirectory) => Task.FromResult(SavePaths.Dequeue());

    /// <summary>Answer used when no choice was queued.</summary>
    public UnsavedChoice DefaultUnsavedChoice { get; init; } = UnsavedChoice.Discard;

    public Task<UnsavedChoice> ConfirmUnsavedAsync(string documentName)
    {
        UnsavedPrompts++;
        return Task.FromResult(UnsavedChoices.TryDequeue(out var choice) ? choice : DefaultUnsavedChoice);
    }

    public Task ShowErrorAsync(string title, string message)
    {
        lock (Errors)
            Errors.Add($"{title}: {message}");
        return Task.CompletedTask;
    }
}

public sealed class DocumentTests : IDisposable
{
    private const string ClickSource = """
        var counter = World.Get<CounterObject>(Self.GetReference("counter"));
        counter.Value++;
        World.Get<LabelObject>(Self.GetReference("label")).Text = counter.Value.ToString();
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "objectworld-tests", Guid.NewGuid().ToString("N"));
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly FakeTimeProvider _time;
    private readonly FakeDialogs _dialogs = new();
    private readonly DocumentViewModel _document;

    public DocumentTests()
    {
        Directory.CreateDirectory(_dir);
        (_shell, _scripting, _time) = TestApp.CreateScriptedShell();
        _document = new DocumentViewModel(_shell, _scripting, new WorldFileStore(), _dialogs,
            new DocumentOptions { RecoveryDirectory = Path.Combine(_dir, "recovery"), AutosaveIdle = TimeSpan.FromSeconds(30) },
            _time);
    }

    public void Dispose()
    {
        _document.Dispose();
        _shell.World.Close();
        _scripting.Dispose();
        foreach (var file in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_dir, recursive: true);
    }

    private string PathFor(string name) => Path.Combine(_dir, name + WorldFormat.FileExtension);

    // These tests stay synchronous on purpose: the deterministic dispatcher belongs to the test thread,
    // and an await could resume the test elsewhere, leaving nobody to pump it.
    private T Pump<T>(Task<T> task)
    {
        _shell.PumpUntil(() => task.IsCompleted);
        return task.GetAwaiter().GetResult(); // already complete: does not block
    }

    private void Pump(Task task)
    {
        _shell.PumpUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private void BuildCounterWorld(long startValue = 0)
    {
        var world = _shell.World;
        var count = world.Create<CounterObject>("Count");
        count.Value = startValue;
        var label = world.Create<LabelObject>("CountLabel");
        var button = world.Create<ButtonObject>("Increment");
        button.SetReference("counter", count);
        button.SetReference("label", label);
        button.SetBehavior(SlotNames.Click, ClickSource);
    }

    private void Click()
    {
        var before = _scripting.Session.Behaviors.CompletedInvocations;
        _shell.RaiseObjectEvent(_shell.World.Find("Increment").Id, SlotNames.Click);
        _shell.PumpUntil(() => _scripting.Session.Behaviors.CompletedInvocations > before && _scripting.Session.Scheduler.Current is null);
    }

    [Fact]
    public void CounterWorld_SurvivesRestart_AndResumesAfterTrust() // A08, A14, spec §5.3
    {
        BuildCounterWorld();
        Click();
        Click();
        _scripting.WorkspaceText = "Print(\"saved workspace\");";
        var worldId = _shell.World.WorldId;
        var path = PathFor("counter");
        _dialogs.SavePaths.Enqueue(path);
        Assert.True(Pump(_document.SaveAsync()));
        Assert.False(_document.IsDirty);

        // "Restart": a brand new world, then open the saved file.
        Assert.True(Pump(_document.NewAsync()));
        Assert.True(Pump(_document.OpenAsync(path)));

        Assert.Equal(worldId, _shell.World.WorldId);
        Assert.Equal(2, _shell.World.Find<CounterObject>("Count").Value);
        Assert.Equal(ClickSource, _shell.World.Find("Increment").GetBehavior(SlotNames.Click)!.Source);
        Assert.Equal("Print(\"saved workspace\");", _scripting.WorkspaceText);
        Assert.False(_document.IsDirty);

        // Untrusted after open: clicking does nothing.
        Assert.False(_scripting.IsTrusted);
        _shell.RaiseObjectEvent(_shell.World.Find("Increment").Id, SlotNames.Click);
        _shell.Dispatcher().RunPending();
        Assert.Equal(0, _scripting.Session.Behaviors.CompletedInvocations);
        Assert.Equal(2, _shell.World.Find<CounterObject>("Count").Value);

        // Trusted: resumes from the saved value.
        _scripting.TrustWorld();
        Click();
        Assert.Equal(3, _shell.World.Find<CounterObject>("Count").Value);
        Assert.Equal("3", _shell.World.Find<LabelObject>("CountLabel").Text);
    }

    [Fact]
    public void BehaviorEdit_RoundTrips()
    {
        BuildCounterWorld();
        _shell.World.Find("Increment").SetBehavior(SlotNames.Click, ClickSource.Replace("counter.Value++", "counter.Value += 10"));
        var path = PathFor("edited");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());

        Pump(_document.NewAsync());
        Pump(_document.OpenAsync(path));
        _scripting.TrustWorld();
        Click();

        Assert.Equal(10, _shell.World.Find<CounterObject>("Count").Value);
    }

    [Fact]
    public void TrustResetsOnEveryOpen()
    {
        BuildCounterWorld();
        var path = PathFor("trust");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());

        Pump(_document.OpenAsync(path));
        _scripting.TrustWorld();
        Assert.True(_scripting.IsTrusted);

        Pump(_document.OpenAsync(path));
        Assert.False(_scripting.IsTrusted);

        Pump(_document.NewAsync());
        Assert.True(_scripting.IsTrusted); // worlds created in this session are trusted
    }

    [Fact]
    public void OpenInSafeMode_DisablesBehaviorsEvenWhenTrusted()
    {
        BuildCounterWorld();
        var path = PathFor("safe");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());

        Pump(_document.OpenAsync(path, safeMode: true));
        _scripting.TrustWorld();
        _shell.RaiseObjectEvent(_shell.World.Find("Increment").Id, SlotNames.Click);
        _shell.Dispatcher().RunPending();

        Assert.True(_scripting.SafeMode);
        Assert.False(_scripting.Session.BehaviorsActive);
        Assert.Equal(0, _scripting.Session.Behaviors.CompletedInvocations);
    }

    [Fact]
    public void CorruptOrFutureFile_KeepsCurrentWorld() // A13
    {
        BuildCounterWorld(startValue: 5);
        var world = _shell.World;
        var corrupt = PathFor("corrupt");
        File.WriteAllText(corrupt, "{ this is not json");
        var future = PathFor("future");
        File.WriteAllText(future, """{"format":"objectworld","formatVersion":42}""");
        _dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Discard);
        _dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Discard);

        Assert.False(Pump(_document.OpenAsync(corrupt)));
        Assert.False(Pump(_document.OpenAsync(future)));

        Assert.Same(world, _shell.World);
        Assert.False(world.IsClosed);
        Assert.Equal(5, world.Find<CounterObject>("Count").Value);
        Assert.Equal(2, _dialogs.Errors.Count);
        Assert.Contains("newer version", _dialogs.Errors[1]);
        Assert.Equal("{ this is not json", File.ReadAllText(corrupt));
    }

    [Fact]
    public void DirtyTracking_FollowsWorldAndWorkspace()
    {
        Assert.False(_document.IsDirty);
        Assert.Equal("Untitled — ObjectWorld", _document.WindowTitle);

        _shell.World.Create<NoteObject>();
        Assert.True(_document.IsDirty);
        Assert.EndsWith("* — ObjectWorld", _document.WindowTitle);

        var path = PathFor("dirty");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());
        Assert.False(_document.IsDirty);
        Assert.Equal("dirty.oworld.json — ObjectWorld", _document.WindowTitle);

        _scripting.WorkspaceText = "changed";
        Assert.True(_document.IsDirty);
    }

    [Fact]
    public void ChangeDuringSave_LeavesWorldDirty() // A16
    {
        var note = _shell.World.Create<NoteObject>();
        var path = PathFor("racing");
        _dialogs.SavePaths.Enqueue(path);

        var save = _document.SaveAsync(); // snapshot captured synchronously on this (owner) thread
        note.Text = "edited while saving";
        Assert.True(Pump(save));

        Assert.True(_document.IsDirty);
        var saved = Pump(new WorldFileStore().LoadAsync(path));
        Assert.Equal("", saved.Snapshot.Objects[note.Id].GetProperty("text").AsString());
    }

    [Fact]
    public void FailedSave_StaysDirty_AndReportsError() // A16
    {
        _shell.World.Create<NoteObject>();
        var path = PathFor("readonly");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var original = File.ReadAllBytes(path);

        _shell.World.Create<NoteObject>();
        Assert.False(Pump(_document.SaveAsync()));

        Assert.True(_document.IsDirty);
        Assert.Contains("Save failed", _shell.StatusMessage);
        Assert.Single(_dialogs.Errors);
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData(UnsavedChoice.Cancel, false)]
    [InlineData(UnsavedChoice.Discard, true)]
    public void UnsavedChanges_ArePromptedBeforeReplacingWorld(UnsavedChoice choice, bool replaced)
    {
        var world = _shell.World;
        world.Create<NoteObject>();
        _dialogs.UnsavedChoices.Enqueue(choice);

        Assert.Equal(replaced, Pump(_document.NewAsync()));
        Assert.Equal(replaced, !ReferenceEquals(world, _shell.World));
        Assert.Equal(1, _dialogs.UnsavedPrompts);
    }

    [Fact]
    public void UnsavedChanges_SaveChoice_SavesThenProceeds()
    {
        _shell.World.Create<NoteObject>("Keep me");
        var path = PathFor("prompted");
        _dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Save);
        _dialogs.SavePaths.Enqueue(path);

        Assert.True(Pump(_document.NewAsync()));

        var saved = Pump(new WorldFileStore().LoadAsync(path));
        Assert.Contains(saved.Snapshot.Objects.Values, o => o.Name == "Keep me");
    }

    [Fact]
    public void CleanWorld_IsReplacedWithoutPrompt()
    {
        Assert.True(Pump(_document.NewAsync()));
        Assert.Equal(0, _dialogs.UnsavedPrompts);
    }

    [Fact]
    public void Autosave_WritesRecoveryFileAfterIdle_NotTheSavedFile()
    {
        var note = _shell.World.Create<NoteObject>();
        var path = PathFor("auto");
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());
        var savedBytes = File.ReadAllBytes(path);

        note.Text = "unsaved edit";
        _time.Advance(TimeSpan.FromSeconds(10));
        _shell.Dispatcher().RunPending();
        Assert.Null(_document.PendingAutosave);
        Assert.False(File.Exists(_document.AutosavePath));

        _time.Advance(TimeSpan.FromSeconds(25));
        _shell.Dispatcher().RunPending();
        Pump(_document.PendingAutosave!);

        Assert.True(File.Exists(_document.AutosavePath));
        Assert.Equal(savedBytes, File.ReadAllBytes(path));
        Assert.True(_document.IsDirty); // autosave does not count as saving

        // Recovery opens as an untitled copy, so Save cannot overwrite the autosave.
        var autosave = _document.AutosavePath;
        _dialogs.UnsavedChoices.Enqueue(UnsavedChoice.Discard);
        _dialogs.OpenPaths.Enqueue(autosave);
        Assert.True(Pump(_document.OpenRecoveryAsync()));
        Assert.Null(_document.FilePath);
        Assert.Contains("recovered", _document.DisplayName);
        Assert.Equal("unsaved edit", _shell.World.Get<NoteObject>(note.Id).Text);
    }

    [Fact]
    public void ManualSave_RemovesAutosave()
    {
        _shell.World.Create<NoteObject>();
        _time.Advance(TimeSpan.FromSeconds(31));
        _shell.Dispatcher().RunPending();
        Pump(_document.PendingAutosave!);
        var autosave = _document.AutosavePath;
        Assert.True(File.Exists(autosave));

        _dialogs.SavePaths.Enqueue(PathFor("manual"));
        Pump(_document.SaveAsync());

        Assert.False(File.Exists(autosave));
    }

    [Fact]
    public void Backup_OpensPreviousSave()
    {
        var count = _shell.World.Create<CounterObject>("Count");
        var path = PathFor("backed");
        count.Value = 1;
        _dialogs.SavePaths.Enqueue(path);
        Pump(_document.SaveAsync());
        count.Value = 2;
        Pump(_document.SaveAsync());

        Assert.True(Pump(_document.OpenBackupAsync()));

        Assert.Equal(1, _shell.World.Find<CounterObject>("Count").Value);
        Assert.Null(_document.FilePath);
    }

    [Fact]
    public void SaveAs_AddsExtension()
    {
        _dialogs.SavePaths.Enqueue(Path.Combine(_dir, "plain"));
        Pump(_document.SaveAsAsync());

        Assert.Equal(PathFor("plain"), _document.FilePath);
        Assert.True(File.Exists(PathFor("plain")));
    }
}
