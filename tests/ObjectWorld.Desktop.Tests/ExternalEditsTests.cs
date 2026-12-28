using System.Text;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Edit in another program and Export (Spec 41 §8), with a fake launcher: nothing is ever really opened.</summary>
public sealed class ExternalEditsTests : IDisposable
{
    private sealed class FakeLauncher : IProgramLauncher
    {
        public List<string> Opened { get; } = [];
        public bool Fails { get; set; }

        public void Open(string path)
        {
            if (Fails)
                throw new InvalidOperationException("no program");
            Opened.Add(path);
        }
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "external", Guid.NewGuid().ToString("N"));
    private readonly FakeLauncher _launcher = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly List<string> _problems = [];
    private readonly ExternalEdits _edits;
    private DateTime _saved = DateTime.UtcNow.AddMinutes(1);

    public ExternalEditsTests() => _edits = new ExternalEdits(Path.Combine(_root, "edits"), _launcher, _dialogs);

    public void Dispose()
    {
        _edits.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private WorldRuntime World => _shell.World;

    private FileId Create(string name, string text = "one") =>
        World.ExecuteOrThrow(new CreateFileCommand(null, name, World.Contents.Add(Encoding.UTF8.GetBytes(text)), null, DateTimeOffset.UtcNow)).FileId!.Value;

    private string Read(string path) => Encoding.UTF8.GetString(World.Contents.ReadAll(World.Files.At(path)!.Content!.Value));

    private Task<string?> Start(FileId id, bool imported = false) => _edits.StartAsync(World, id, _shell.Run, _problems.Add, imported);

    /// <summary>What a program does on Save; the time is set so it always differs.</summary>
    private void SaveOutside(string text)
    {
        File.WriteAllText(_launcher.Opened[^1], text);
        File.SetLastWriteTimeUtc(_launcher.Opened[^1], _saved = _saved.AddSeconds(5));
    }

    private void ChangeInWorld(FileId id, string text) => World.ExecuteOrThrow(new WriteFileCommand(id, World.Contents.Add(Encoding.UTF8.GetBytes(text)), DateTimeOffset.UtcNow));

    private async Task Poll()
    {
        await _edits.PollAsync();
        await _edits.PollAsync();
    }

    [AvaloniaFact]
    public async Task Each_save_comes_back_as_a_version_until_editing_is_finished()
    {
        var id = Create("a.txt");
        Assert.Null(await Start(id));
        var copy = Assert.Single(_launcher.Opened);
        Assert.Equal(("a.txt", "one"), (Path.GetFileName(copy), File.ReadAllText(copy)));
        await Poll();
        Assert.False(_shell.History.CanUndo);

        SaveOutside("two");
        await _edits.PollAsync();
        Assert.Equal("one", Read("/a.txt")); // it may still be writing
        await _edits.PollAsync();
        Assert.Equal("two", Read("/a.txt"));
        Assert.True(_shell.History.Undo());
        Assert.Equal("one", Read("/a.txt"));

        _shell.History.Redo();
        SaveOutside("three");
        await _edits.FinishAsync(World, id);
        Assert.Equal("three", Read("/a.txt"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(copy)));
        Assert.Equal(0, _edits.Count);
    }

    [AvaloniaTheory]
    [InlineData("exe")] [InlineData("com")] [InlineData("bat")] [InlineData("cmd")] [InlineData("ps1")] [InlineData("vbs")] [InlineData("js")]
    [InlineData("msi")] [InlineData("lnk")] [InlineData("url")] [InlineData("hta")] [InlineData("scr")] [InlineData("reg")] [InlineData("jar")]
    [InlineData("SCR")] [InlineData("txt.exe")]
    public async Task Programs_scripts_and_shortcuts_are_refused(string extension)
    {
        Assert.Contains("isn't opened", await Start(Create($"a.{extension}")));
        Assert.Empty(_launcher.Opened);
        Assert.False(Directory.Exists(Path.Combine(_root, "edits")));
    }

    [AvaloniaFact]
    public async Task An_imported_world_asks_first_and_marks_the_copy()
    {
        var id = Create("a.txt");
        _dialogs.Confirms.Enqueue(false);
        Assert.Null(await Start(id, imported: true));
        Assert.Empty(_launcher.Opened);
        _dialogs.Confirms.Enqueue(true);
        Assert.Null(await Start(id, imported: true));
        if (OperatingSystem.IsWindows())
            Assert.Contains("ZoneId=3", File.ReadAllText(_launcher.Opened[0] + ":Zone.Identifier"));
    }

    [AvaloniaTheory]
    [InlineData("The one saved in the other program", "outside", 1)]
    [InlineData("The one in the world", "inside", 1)]
    [InlineData("Keep both", "inside", 2)]
    public async Task A_change_on_both_sides_asks(string answer, string kept, int files)
    {
        var id = Create("a.txt");
        await Start(id);
        ChangeInWorld(id, "inside");
        SaveOutside("outside");
        _dialogs.Choices.Enqueue(answer);
        await Poll();
        Assert.Equal((kept, files), (Read("/a.txt"), World.Files.Count));
        if (files == 2)
            Assert.Equal("outside", Read("/a (edited).txt"));
        await Poll();
        Assert.Equal(files, World.Files.Count);
    }

    [AvaloniaFact]
    public async Task Closing_the_world_takes_the_last_save_and_keeps_both_without_asking()
    {
        var a = Create("a.txt");
        var b = Create("b.txt");
        await Start(a);
        SaveOutside("late");
        await Start(b);
        SaveOutside("outside");
        ChangeInWorld(b, "inside");
        World.FlushFiles(closing: true);
        Assert.Equal(("late", "inside", "outside"), (Read("/a.txt"), Read("/b.txt"), Read("/b (edited).txt")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, "edits")));
    }

    [AvaloniaFact]
    public async Task Changes_that_cannot_be_stored_keep_their_copy()
    {
        var id = Create("a.txt");
        await Start(id);
        World.FileLimits = World.FileLimits with { MaxFileBytes = 5 };
        SaveOutside("much too large");
        World.FlushFiles(closing: true);
        Assert.Contains(_launcher.Opened[0], Assert.Single(_problems));
        using var next = new ExternalEdits(Path.Combine(_root, "edits"), _launcher, _dialogs);
        Assert.Equal("much too large", File.ReadAllText(_launcher.Opened[0]));
    }

    [AvaloniaFact]
    public async Task Leftovers_go_at_the_next_start_but_not_what_is_still_open_or_not_ours()
    {
        await Start(Create("a.txt"));
        var folder = Path.Combine(_root, "edits");
        var old = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, ".lock"), "");
        File.WriteAllText(Path.Combine(old, "old.txt"), "x");
        Directory.CreateDirectory(Path.Combine(folder, "mine"));

        using var next = new ExternalEdits(folder, _launcher, _dialogs);
        Assert.False(Directory.Exists(old));
        Assert.True(File.Exists(_launcher.Opened[0]));
        Assert.True(Directory.Exists(Path.Combine(folder, "mine")));
    }

    [AvaloniaFact]
    public async Task When_no_program_opens_it_nothing_is_left_behind()
    {
        _launcher.Fails = true;
        Assert.Contains("no program", await Start(Create("a.txt")));
        Assert.Equal(0, _edits.Count);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, "edits")));
    }

    [AvaloniaFact]
    public async Task Export_writes_real_names_and_asks_before_replacing()
    {
        using var files = new FilesViewModel(new FilesHost(World, _shell.Run, _shell.History.BeginGroup, _problems.Add),
            ExtensionCatalog.Build([BuiltInTypesExtension.Source]).FileTypes, _dialogs);
        var folder = files.NewFolder()!.Value;
        files.GoTo(folder);
        files.NewFile(files.Creatable.Single(t => t.Id == "text"));
        files.Up();
        files.Select([folder]);
        var target = Path.Combine(_root, "out");
        var written = Path.Combine(target, "New folder", "New text.txt");
        async Task Export(string? answer)
        {
            _dialogs.OpenPaths.Enqueue(target);
            if (answer is not null)
                _dialogs.Choices.Enqueue(answer);
            await files.ExportAsync();
        }

        await Export(null);
        Assert.Equal("", File.ReadAllText(written));
        File.WriteAllText(written, "theirs");
        await Export("Leave them out");
        await Export("Keep both");
        Assert.Equal("theirs", File.ReadAllText(written));
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(written)!).Length);
        await Export("Replace them");
        Assert.Equal("", File.ReadAllText(written));
    }
}
