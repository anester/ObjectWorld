using System.Text;
using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The open world's files with the library (Spec 41 §3): leaving, duplicating, app editor and recovery.</summary>
public sealed class WorldFilesDocumentTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "world-files", Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly ScriptingViewModel _scripting;
    private readonly DocumentViewModel _document;

    public WorldFilesDocumentTests()
    {
        _scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _document = new DocumentViewModel(_shell, _scripting, new WorldLibrary(Path.Combine(_root, "library")), _dialogs);
        _document.New();
    }

    public void Dispose()
    {
        _scripting.Dispose();
        _document.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void Create(string name, string text) =>
        Assert.True(_shell.Run(new CreateFileCommand(null, name, _shell.World.Contents.Add(Encoding.UTF8.GetBytes(text)), null, T0)).Succeeded);

    private string Text(string path) => Encoding.UTF8.GetString(_shell.World.Contents.ReadAll(_shell.World.Files.At(path)!.Content!.Value));

    [AvaloniaFact]
    public async Task An_untitled_world_with_only_files_is_kept_and_a_duplicate_has_the_files()
    {
        var first = _document.CurrentId!.Value;
        Create("a.txt", "kept");
        _document.New();
        Assert.True(_document.Open(first));
        Assert.Equal("kept", Text("/a.txt"));

        Assert.True(await _document.DuplicateAsync());
        Assert.NotEqual(first, _document.CurrentId);
        Assert.Equal("kept", Text("/a.txt"));
        Assert.Same(_document.Library.Contents(_document.CurrentId!.Value), _shell.World.Contents);
    }

    [AvaloniaFact]
    public async Task Recover_files_asks_for_the_world_and_a_folder()
    {
        Assert.False(await _document.RecoverFilesAsync());
        Create("a.txt", "back");
        _document.Rename("Lost");
        Assert.True(_document.SaveNow());
        var label = $"Lost, 1 file, saved {_document.Library.Recoverable()[0].SavedAt.ToLocalTime():g}";
        _dialogs.Choices.Enqueue(label);
        _dialogs.OpenPaths.Enqueue(Path.Combine(_root, "out"));

        Assert.True(await _document.RecoverFilesAsync());

        Assert.Equal("back", File.ReadAllText(Path.Combine(_root, "out", "Lost", "a.txt")));
    }

    [AvaloniaFact]
    public void What_undo_could_bring_back_counts_as_in_use()
    {
        Create("a.txt", "one");
        var content = _shell.World.Files.At("/a.txt")!.Content!.Value;
        _shell.Run(new PurgeFilesCommand([_shell.World.Files.At("/a.txt")!.Id], T0));

        Assert.DoesNotContain(content, _document.ContentsInUse(withUndo: false));
        Assert.Contains(content, _document.ContentsInUse());

        // Also while an app is edited, whose undo history takes the place of the world's.
        var app = _shell.CreateFromPalette(Core.Schema.TypeKeys.App).ObjectId!.Value;
        Assert.True(_shell.EditApp(app));
        Assert.Same(_shell.DocumentWorld.Contents, _shell.World.Contents);
        Create("own.txt", "in the app");
        var own = _shell.World.Files.At("/own.txt")!.Content!.Value;
        _shell.FlushAppEdits();
        Assert.Contains(content, _document.ContentsInUse());
        Assert.Contains(own, _document.ContentsInUse(withUndo: false));
        Assert.True(_document.SaveNow());
        _shell.CloseAppEditor();
        Assert.Equal(own, _shell.World.GetSnapshot(app).App!.World.Files.At("/own.txt")!.Content);
    }
}
