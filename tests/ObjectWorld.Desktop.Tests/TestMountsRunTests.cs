using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 42.6: Run → Test mounts shows an author what their code does with the folders of other people, and keeps nothing.</summary>
public sealed class TestMountsRunTests : IDisposable
{
    /// <summary>Relies on a file that only the author has.</summary>
    private const string Assumes = """
        App.Store["ran"] = "yes";
        string found = null;
        await foreach (var item in Mounts["Songs"].ListAsync())
            if (item.Name == "words.txt" && item.TryReadText(out var text))
                found = text;
        ((ButtonObject)Self).Text = found.ToUpperInvariant();
        """;

    private const string Careful = """
        var count = 0;
        if (Mounts["Songs"].IsAvailable)
            await foreach (var item in Mounts["Songs"].SearchAsync())
                if (item.TryReadText(out _))
                    count++;
        ((ButtonObject)Self).Text = $"{count} read";
        """;

    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "test-mounts-run", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _songs;
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly ScriptingViewModel _scripting;
    private readonly DocumentViewModel _document;
    private readonly RunModeViewModel _run;
    private readonly FakeDialogs _dialogs = new();

    public TestMountsRunTests()
    {
        _songs = Directory.CreateDirectory(Path.Combine(_root, "Songs of mine")).FullName;
        File.WriteAllText(Path.Combine(_songs, "words.txt"), "words");
        _shell.MountChoices = new MountChoices(null);
        _shell.OwnFolders = () => [];
        _scripting = new ScriptingViewModel(_shell, TestApp.Compiler, dataFolder: Path.Combine(_root, "data"), stateFolder: Path.Combine(_root, "state"));
        _document = new DocumentViewModel(_shell, _scripting, new WorldLibrary(Path.Combine(_root, "library")), _dialogs);
        _run = new RunModeViewModel(_shell, _document, _scripting);
        Assert.True(_document.New());
    }

    public void Dispose()
    {
        _document.Dispose();
        _scripting.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void Pump(Func<bool> until) => Assert.True(_shell.Dispatcher().RunUntil(() =>
    {
        Dispatcher.UIThread.RunJobs();
        return until();
    }, TimeSpan.FromSeconds(60)), "Timed out.");

    private void Declare(ObjectId on, bool choose = true)
    {
        var world = _shell.DocumentWorld;
        world.ExecuteOrThrow(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write([new MountDeclaration { Name = "Songs", FileTypes = "txt", Required = true }]))));
        if (choose)
            _shell.MountChoices.Set(world.WorldId, on == world.RootId ? null : on.Value, "Songs", _songs);
    }

    private ObjectId Button(string code)
    {
        var button = _shell.World.Create<ButtonObject>("Go");
        button.Text = "Go";
        button.SetBehavior(SlotNames.Click, code);
        return button.Id;
    }

    private string TextOf(ObjectId button) => _shell.World.GetSnapshot(button).GetProperty(PropertyKeys.Text).AsString();

    private void Click(ObjectId button) => _scripting.Session.Behaviors.Raise(button, SlotNames.Click);

    private bool KeptSomething => new[] { "data", "state" }.Select(f => Path.Combine(_root, f)).Any(f => Directory.Exists(f) && Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories).Any(p => !p.EndsWith(".log", StringComparison.Ordinal)));

    [AvaloniaTheory]
    [InlineData(TestMountKind.Missing)]
    [InlineData(TestMountKind.Empty)]
    [InlineData(TestMountKind.Scrambled)]
    [InlineData(TestMountKind.Vanishing)]
    public void An_assumption_shows_as_an_error_and_nothing_is_kept(TestMountKind kind)
    {
        Declare(_shell.World.RootId);
        var assumes = Button("State.Set(\"ran\", \"yes\");\n" + Assumes);
        var careful = Button(Careful);
        _shell.SelectedId = careful;
        _shell.Run(new SetPropertyCommand(careful, PropertyKeys.Text, WorldValue.Of("Edited")));
        var before = _document.Snapshot;

        Assert.True(_run.Test(kind));
        Assert.Equal((kind, 0, true), (_run.TestMounts!.Value, _run.ScriptErrors, _document.SavingSuspended));
        Click(careful);
        Pump(() => TextOf(careful).EndsWith(" read", StringComparison.Ordinal));
        Assert.Equal(kind == TestMountKind.Scrambled ? "1 read" : "0 read", TextOf(careful));
        Assert.Equal(0, _run.ScriptErrors);
        Click(assumes);
        Pump(() => _run.ScriptErrors > 0);
        Assert.All(_run.Messages, m => Assert.Contains(kind == TestMountKind.Missing ? "isn't available" : "Object reference", m.ToString()));
        Assert.Equal("Go", TextOf(assumes));
        Assert.DoesNotContain(_run.Messages, m => m.Message.Contains("Songs of mine", StringComparison.Ordinal));
        Assert.False(KeptSomething);

        Assert.True(_run.RestartTest());
        Assert.Equal((0, "Edited"), (_run.ScriptErrors, TextOf(careful)));

        Assert.True(_run.Exit());
        Assert.Null(_run.TestMounts);
        Assert.False(_document.IsDirty || KeptSomething);
        Assert.Equal(before.WorldId, _document.Snapshot.WorldId);
        Assert.Equal(before.Objects.Values.Select(o => $"{o.Id} {o.Name}").Order(), _document.Snapshot.Objects.Values.Select(o => $"{o.Id} {o.Name}").Order());
        Assert.Equal(careful, _shell.SelectedId);
        _shell.History.Undo(); // the editor's own history is back
        Assert.Equal("Go", TextOf(careful));
        Click(assumes);
        Pump(() => TextOf(assumes) == "WORDS");
        Assert.True(KeptSomething);
        Assert.Equal(["words.txt"], Directory.GetFileSystemEntries(_songs).Select(Path.GetFileName));
    }

    [AvaloniaFact]
    public void An_app_being_edited_runs_with_them_and_is_edited_again_after()
    {
        var app = _shell.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        Declare(app, choose: false); // no folder is asked for either
        Assert.True(_shell.EditApp(app));
        var button = Button(Assumes);
        Assert.True(_run.Test(TestMountKind.Scrambled));
        Assert.True(_shell.IsEditingApp);
        Assert.Empty(_dialogs.MountsAsked);
        Click(button);
        Pump(() => _run.ScriptErrors > 0);
        Assert.All(_run.Messages, m => Assert.Contains("Object reference", m.ToString()));
        _shell.World.Get<ButtonObject>(button).Text = "Changed while testing";

        Assert.True(_run.Exit());
        Assert.Equal(app, _shell.EditingAppId);
        Assert.Equal("Go", TextOf(button));
        _shell.CloseAppEditor();
        Assert.Contains(button, _shell.World.GetSnapshot(app).App!.World.Objects.Keys);
        Assert.False(KeptSomething);
    }

    [AvaloniaFact]
    public void An_app_started_while_testing_gets_them_too_and_its_errors_count()
    {
        var app = _shell.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        Declare(app, choose: false);
        _shell.EditApp(app);
        var button = Button(Assumes);
        _shell.CloseAppEditor();
        Assert.True(_run.Test(TestMountKind.Empty));
        Assert.True(_scripting.LaunchApp(app));
        Assert.Empty(_dialogs.MountsAsked);
        var instance = Assert.Single(_scripting.Apps!.All);
        instance.Session.Behaviors.Raise(button, SlotNames.Click);
        Pump(() => _run.ScriptErrors > 0);
        Assert.All(_run.Messages, m => Assert.Contains("Object reference", m.ToString()));
        Assert.True(_run.Exit());
        Assert.Empty(_scripting.Apps!.All);
        Assert.False(KeptSomething);
    }

    [AvaloniaFact]
    public void Without_mounts_there_is_nothing_to_test()
    {
        Assert.False(_run.Test(TestMountKind.Empty));
        Assert.False(_run.IsRunning || _document.SavingSuspended);
        Assert.Contains("no folders", _shell.StatusMessage);
    }

    [AvaloniaFact]
    public void The_bar_says_what_is_tested_and_another_world_ends_it()
    {
        var other = _document.CurrentId!.Value;
        _shell.World.Create<LabelObject>("Keep");
        Assert.True(_document.New());
        Declare(_shell.World.RootId);
        var button = Button(Assumes);
        var tested = _document.CurrentId!.Value;
        var window = new MainWindow(_shell, _scripting, Rendering.RendererRegistry.CreateBuiltIn(), _document);
        window.Show();
        string[] Bar() => [.. window.RunBar.GetVisualDescendants().OfType<Control>().Where(c => c.IsVisible)
            .Select(c => (c as TextBlock)?.Text ?? (c as Button)?.Content as string ?? "")];
        window.RunMode.Enter();
        Assert.DoesNotContain(Bar(), t => t.StartsWith("Test mounts", StringComparison.Ordinal));
        window.RunMode.Exit();

        Assert.True(window.RunMode.Test(TestMountKind.Scrambled));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Test mounts: Scrambled", Bar());
        Assert.Contains("0 script errors", Bar());
        Click(button);
        Pump(() => window.RunMode.ScriptErrors > 0);
        Assert.Contains("1 script error", Bar());

        var opening = _document.OpenAsync(other);
        Pump(() => opening.IsCompleted);
        Assert.Null(window.RunMode.TestMounts);
        Assert.True(window.RunMode.IsRunning);
        Assert.DoesNotContain(Bar(), t => t.StartsWith("Test mounts", StringComparison.Ordinal));
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = window });
        Assert.Equal(other, _document.CurrentId);
        Assert.Equal("Go", _document.Library.Peek(tested).Snapshot.Objects[button].GetProperty(PropertyKeys.Text).AsString());
        window.CloseAndFlush();
    }
}
