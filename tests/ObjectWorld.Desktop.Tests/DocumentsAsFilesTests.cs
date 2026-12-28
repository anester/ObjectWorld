using System.Text;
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
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Documents that are links to files (Spec 41 §10), as the user meets them: undo, paste, delete, the inspector and the editor.</summary>
public sealed class DocumentsAsFilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "documents-as-files", Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly ScriptingViewModel _scripting;
    private readonly DocumentViewModel _document;
    private readonly Views.MainWindow _window;
    private readonly EditOperations _edits;
    private readonly MemoryClipboard _clipboard = new();

    public DocumentsAsFilesTests()
    {
        _scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _document = new DocumentViewModel(_shell, _scripting, new WorldLibrary(Path.Combine(_root, "library")), _dialogs);
        _window = new Views.MainWindow(_shell, _scripting, RendererRegistry.CreateBuiltIn(), _document);
        _edits = new EditOperations(_shell, () => _clipboard);
        _window.Show();
        _document.New();
        Settle();
    }

    public void Dispose()
    {
        _window.CloseAndFlush();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private ObjectId NewDocument(string content)
    {
        var id = _shell.CreateFromPalette(TypeKeys.Document).ObjectId!.Value;
        Set(id, "content", content);
        return id;
    }

    private void Set(ObjectId id, string key, string value) => Assert.True(_shell.Run(new SetPropertyCommand(id, key, WorldValue.Of(value))).Succeeded);
    private string Get(ObjectId id, string key) => _shell.World.GetSnapshot(id).GetProperty(key).AsString();
    private int Files => _shell.World.Files.Entries.Values.Count(e => !e.IsFolder);

    private string Text(FileId id) => Encoding.UTF8.GetString(_shell.World.Contents.ReadAll(_shell.World.Files.Find(id)!.Content!.Value));
    private FileId FileOf(ObjectId id) => FileReference.TryParse(Get(id, "file"), out var reference) ? reference.Id : throw new InvalidOperationException("No file.");

    private FileId NewFile(string name, string text) => _shell.World.ExecuteOrThrow(new CreateFileCommand(null, name, _shell.World.Contents.Add(Encoding.UTF8.GetBytes(text)), name.EndsWith(".md") ? "markdown" : "text", DateTimeOffset.UtcNow)).FileId!.Value;

    [AvaloniaFact]
    public void Undo_and_redo_of_a_new_document_and_of_its_text_go_with_its_file()
    {
        var id = NewDocument("one");
        Assert.Equal("one", Text(FileOf(id)));
        _shell.CreateFromPalette(TypeKeys.Label); // so the next edit is a step of its own
        Set(id, "content", "two");

        _shell.History.Undo();
        Assert.Equal("one", Get(id, "content"));
        Assert.Equal("one", Text(FileOf(id)));
        _shell.History.Redo();
        Assert.Equal("two", Text(FileOf(id)));

        while (_shell.History.Undo()) { }
        Assert.Null(_shell.World.TryGetSnapshot(id));
        Assert.Equal(0, Files);
        while (_shell.History.Redo()) { }
        Assert.Equal("two", Get(id, "content"));
        Assert.Equal("two", Text(FileOf(id)));
        Assert.Equal(1, Files);
    }

    [AvaloniaFact]
    public void Deleting_a_document_keeps_its_file_and_says_so_and_undo_links_them_again()
    {
        var id = NewDocument("kept");
        var file = FileOf(id);
        _shell.SelectedId = id;
        Assert.True(_shell.DeleteSelected()!.Succeeded);
        Assert.Equal("kept", Text(file));
        Assert.Contains(_shell.World.Files.PathOf(file), _shell.StatusMessage);

        _shell.History.Undo();
        Assert.Equal(file, FileOf(id));
        Assert.Equal("kept", Get(id, "content"));
        Set(id, "content", "again");
        Assert.Equal("again", Text(file));
    }

    [AvaloniaFact]
    public async Task A_pasted_document_has_a_file_of_its_own_also_in_another_world()
    {
        var id = NewDocument("shared?");
        _shell.SelectedId = id;
        Assert.True(await _edits.CopyAsync());
        Assert.True(await _edits.PasteAsync());
        var copy = _shell.SelectedId!.Value;
        Assert.NotEqual(FileOf(id), FileOf(copy));
        Set(copy, "content", "mine");
        Assert.Equal("shared?", Get(id, "content"));
        _shell.History.Undo();
        _shell.History.Undo();
        Assert.Equal(1, Files);

        _document.New();
        Assert.Equal(0, Files);
        Assert.True(await _edits.PasteAsync());
        Assert.Equal("shared?", Get(_shell.SelectedId!.Value, "content"));
        Assert.Equal("shared?", Text(FileOf(_shell.SelectedId.Value)));
    }

    [AvaloniaFact]
    public async Task An_app_pasted_in_another_world_brings_its_documents()
    {
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        Assert.True(_shell.EditApp(app));
        var inner = NewDocument("inside the app");
        _shell.CloseAppEditor();
        Assert.True(_document.SaveNow());
        _shell.SelectedId = app;
        Assert.True(await _edits.CopyAsync());

        _document.New();
        Assert.True(await _edits.PasteAsync());
        var pasted = _shell.World.CaptureSnapshot().Objects.Values.Single(o => o.App is not null);
        Assert.True(_shell.EditApp(pasted.Id));
        var document = _shell.World.CaptureSnapshot().Objects.Values.Single(o => o.TypeKey == TypeKeys.Document);
        Assert.Equal("inside the app", document.GetProperty("content").AsString());
        Assert.Equal("", document.GetProperty("fileStatus").AsString());
        _shell.CloseAppEditor();
        Assert.True(inner != default);
    }

    [AvaloniaFact]
    public async Task The_inspector_chooses_a_document_file_by_its_path()
    {
        var file = NewFile("plan.md", "# Plan");
        var id = NewDocument("");
        _shell.SelectedId = id;
        var row = _shell.Inspector.Properties.Single(p => p.Key == "file");
        Assert.False(await row.ChooseFileAsync(_dialogs)); // cancelled
        Assert.Contains("/plan.md", _dialogs.WorldFilesOffered);

        _dialogs.WorldFiles.Enqueue("/plan.md");
        Assert.True(await row.ChooseFileAsync(_dialogs));
        Assert.Equal(file, FileOf(id));
        Assert.Equal("# Plan", Get(id, "content"));
        Assert.Equal("markdown", Get(id, "kind"));
        Assert.Equal("/plan.md", _shell.Inspector.Properties.Single(p => p.Key == "file").FilePath);
    }

    [AvaloniaFact]
    public void The_editor_edits_a_file_without_a_document()
    {
        var file = NewFile("plan.txt", "one");
        var editor = _shell.CreateFromPalette(TypeKeys.DocumentEditor).ObjectId!.Value;
        _shell.Mode = CanvasMode.Interact;
        Set(editor, "file", new FileReference(file).ToString());
        Settle();
        var view = (DocumentEditorView)_window.ViewHost.Views[editor];
        Assert.NotNull(view.FileEditor);

        // A document, when there is one, comes first.
        var id = NewDocument("the document");
        Assert.True(_shell.Run(new SetReferenceCommand(editor, "document", id)).Succeeded);
        Settle();
        Assert.Null(view.FileEditor);
        Assert.Equal("the document", view.Editor.Text);
        Assert.True(_shell.Run(new SetReferenceCommand(editor, "document", null)).Succeeded);
        Settle();
        Assert.NotNull(view.FileEditor);

        Assert.True(_shell.Run(new DeleteFileCommand(file, DateTimeOffset.UtcNow)).Succeeded);
        Settle();
        Assert.Null(view.FileEditor);
    }

    [AvaloniaFact]
    public void A_file_of_the_world_shown_in_an_app_follows_filesAccess()
    {
        var file = NewFile("plan.txt", "one");
        var app = _shell.CreateFromPalette(TypeKeys.App).ObjectId!.Value;
        Assert.True(_shell.EditApp(app));
        var editor = _shell.CreateFromPalette(TypeKeys.DocumentEditor).ObjectId!.Value;
        Set(editor, "file", new FileReference(file, OfWorld: true).ToString());
        // A document in an app uses the app's own files only.
        var inner = _shell.CreateFromPalette(TypeKeys.Document).ObjectId!.Value;
        Assert.False(_shell.Run(new SetPropertyCommand(inner, "file", WorldValue.Of(new FileReference(file, OfWorld: true).ToString()))).Succeeded);
        _shell.CloseAppEditor();
        Settle();

        Assert.True(_scripting.LaunchApp(app));
        Settle();
        var view = (DocumentEditorView)_window.Instances.All.Single().Content.Views[editor];
        Assert.NotNull(view.FileEditor);
        Set(app, PropertyKeys.FilesAccess, "none");
        Settle();
        Assert.Null(view.FileEditor);
        Set(app, PropertyKeys.FilesAccess, "read");
        Settle();
        Assert.NotNull(view.FileEditor);
        Assert.Equal("one", Text(file));
    }
}
