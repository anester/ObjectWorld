using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The built-in file types' editors and viewers (Spec 41 §7).</summary>
public sealed class FileEditorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private readonly WorldEnvironment _environment = WorldEnvironment.BuiltIn(new Core.Threading.ManualDispatcher());
    private readonly WorldRuntime _world;
    private readonly List<FileId> _opened = [];
    private readonly List<string> _links = [];

    public FileEditorTests() => _world = _environment.CreateWorld();

    private FileId Create(string name, byte[] bytes) =>
        _world.ExecuteOrThrow(new CreateFileCommand(null, name, _world.Contents.Add(bytes), _environment.Catalog.FileTypes.TypeIdFor(name), T0)).FileId!.Value;

    private FileId Create(string name, string text) => Create(name, Encoding.UTF8.GetBytes(text));

    private FileView Open(FileId id)
    {
        var file = new WorldFileContext(_world, id, c => _world.Execute(c)) { OpenFile = _opened.Add, OpenUrl = _links.Add };
        return new FileView(_environment.CreateFileViews(), file, file.TypeId, _world.Types);
    }

    private TextFileEditor Text(FileId id) => Assert.IsType<TextFileEditor>(Open(id).Child);

    private byte[] Bytes(string path) => _world.Contents.ReadAll(_world.Files.At(path)!.Content!.Value);
    private string Read(string path) => Encoding.UTF8.GetString(Bytes(path));

    private static void Click(Control view, string text) =>
        view.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaTheory]
    [InlineData("a.txt", "text")]
    [InlineData("a.LOG", "text")]
    [InlineData("a.md", "markdown")]
    [InlineData("a.yml", "yaml")]
    [InlineData("a.ps1", "powershell")]
    [InlineData("a.sh", "shell")]
    [InlineData("a.owtable", "table")]
    [InlineData("a.jpeg", "image")]
    [InlineData("a.bin", null)]
    public void Names_give_the_built_in_types(string name, string? type) => Assert.Equal(type, _environment.Catalog.FileTypes.TypeIdFor(name));

    [AvaloniaFact]
    public void Every_type_with_a_template_makes_a_file_its_editor_opens_without_a_problem()
    {
        foreach (var type in _environment.Catalog.FileTypes.All.Where(t => t.Template is not null))
        {
            var id = Create($"new.{type.Extensions[0]}", type.Template!());
            using var view = Open(id);
            Assert.Null(view.Message);
            Assert.Null((view.Child as TextFileEditor)?.Message ?? (view.Child as TableFileEditor)?.Message);
        }
    }

    [AvaloniaFact]
    public void Two_editors_and_a_save_share_one_text()
    {
        var id = Create("a.txt", "one");
        var first = Text(id);
        var second = Text(id);
        Assert.Same(first.Model, second.Model);

        first.Editor.Text = "one two";
        Assert.Equal("one two", second.Editor.Text);
        Assert.Equal("one", Read("/a.txt"));
        _world.FlushFiles();
        Assert.Equal("one two", Read("/a.txt"));

        second.Editor.Text = "three";
        first.Dispose();
        Assert.Equal("three", Read("/a.txt"));
        second.Editor.Text = "four";
        second.Dispose();
        Assert.Equal("four", Read("/a.txt"));
        Assert.NotSame(first.Model, Text(id).Model);
    }

    public static TheoryData<byte[]> Stored() =>
    [
        new((byte[])[.. "a\r\nb\r\n"u8]),
        new((byte[])[.. "a\nb\n"u8]),
        new((byte[])[0xEF, 0xBB, 0xBF, .. "a\r\nb"u8]),
        new((byte[])[0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\né")]),
        new((byte[])[0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("a\né")]),
    ];

    [AvaloniaTheory]
    [MemberData(nameof(Stored))]
    public void The_encoding_and_line_endings_are_kept(byte[] stored)
    {
        var editor = Text(Create("a.txt", stored));
        editor.Editor.Document.Insert(0, "x");
        Assert.True(editor.Model.Write());
        editor.Editor.Document.Remove(0, 1);
        Assert.True(editor.Model.Write());
        Assert.Equal(stored, Bytes("/a.txt"));
    }

    [AvaloniaFact]
    public void A_file_that_is_not_text_or_is_too_large_is_not_shown_and_not_changed()
    {
        byte[] latin = [.. "caf"u8, 0xE9];
        var editor = Text(Create("a.txt", latin));
        Assert.Contains("isn't text", editor.Message);
        Assert.True(editor.Editor.IsReadOnly);
        editor.Editor.Text = "typed";
        _world.FlushFiles();
        Assert.Equal(latin, Bytes("/a.txt"));

        _world.FileLimits = _world.FileLimits with { MaxEditorBytes = 10 };
        Assert.Contains("at most", Text(Create("b.txt", "more than ten")).Message);
        var small = Text(Create("c.txt", "small"));
        small.Editor.Text = "now more than ten";
        Assert.False(small.Model.Write());
        Assert.Contains("isn't saved", small.Message);
        Assert.Equal("small", Read("/c.txt"));
    }

    [AvaloniaFact]
    public void A_change_under_unwritten_typing_asks_and_either_answer_works()
    {
        var id = Create("a.txt", "one");
        var editor = Text(id);
        void Script(string text) => _world.ExecuteOrThrow(new WriteFileCommand(id, _world.Contents.Add(Encoding.UTF8.GetBytes(text)), T0));

        Script("quiet");
        Assert.Equal("quiet", editor.Editor.Text);
        Assert.False(editor.AsksAboutConflict);

        editor.Editor.Text = "mine";
        Script("theirs");
        Assert.True(editor.AsksAboutConflict);
        _world.FlushFiles();
        Assert.Equal(("mine", "theirs"), (editor.Editor.Text, Read("/a.txt")));
        Click(editor, "Load the new version");
        Assert.Equal(("theirs", false), (editor.Editor.Text, editor.AsksAboutConflict));

        editor.Editor.Text = "mine";
        Script("theirs again");
        Click(editor, "Keep mine");
        Assert.Equal(("mine", false), (Read("/a.txt"), editor.AsksAboutConflict));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closing_without_an_answer_keeps_both(bool closeWorld)
    {
        var id = Create("a.txt", "one");
        var editor = Text(id);
        editor.Editor.Text = "mine";
        _world.ExecuteOrThrow(new WriteFileCommand(id, _world.Contents.Add("theirs"u8.ToArray()), T0));

        if (closeWorld)
            _world.FlushFiles(closing: true);
        editor.Dispose();

        Assert.Equal(("theirs", "mine"), (Read("/a.txt"), Read("/a (my changes).txt")));
        Assert.Equal(2, _world.Files.Count);
    }

    [AvaloniaFact]
    public void A_read_only_or_deleted_file_cannot_be_typed_in()
    {
        var id = Create("a.txt", "one");
        var editor = Text(id);
        _world.ExecuteOrThrow(new SetFileReadOnlyCommand(id, true, T0));
        Assert.True(editor.Editor.IsReadOnly);
        _world.ExecuteOrThrow(new SetFileReadOnlyCommand(id, false, T0));
        Assert.False(editor.Editor.IsReadOnly);
        _world.ExecuteOrThrow(new DeleteFileCommand(id, T0));
        Assert.True(editor.Editor.IsReadOnly);
    }

    [AvaloniaFact]
    public void Json_is_checked_and_formatted_and_a_secret_is_warned_about()
    {
        var editor = Text(Create("a.json", "{\"b\":1.50,\r\n\"a\":[]"));
        Assert.StartsWith("Line 2", editor.Message);
        Click(editor, "Format");
        Assert.Equal("{\"b\":1.50,\r\n\"a\":[]", Read("/a.json"));
        Assert.False(editor.ShowsSecretWarning);

        editor.Editor.Text = "{\"b\":1.50,\r\n\"password\":\"not-a-real-one\"}";
        Assert.Null(editor.Message);
        Click(editor, "Format");
        Assert.Equal("{\r\n  \"b\": 1.50,\r\n  \"password\": \"not-a-real-one\"\r\n}\r\n", Read("/a.json"));
        editor.Editor.Text = "password=not-a-real-one";
        Assert.True(editor.ShowsSecretWarning);
    }

    [AvaloniaFact]
    public void Markdown_and_html_have_a_preview_and_code_has_none()
    {
        Assert.Equal("# Hi", Text(Create("a.md", "# Hi")).PreviewText);
        var html = Text(Create("a.html", "<h1>Hi</h1><script>alert(1)</script>"));
        Assert.Contains("Hi", html.PreviewText);
        Assert.DoesNotContain("alert", html.PreviewText);
        html.Mode = "edit";
        Assert.Null(html.PreviewText);
        var code = Text(Create("a.ps1", "Get-Date"));
        Assert.Null(code.PreviewText);
        Assert.NotNull(code.Editor.SyntaxHighlighting);
    }

    [AvaloniaFact]
    public void Csv_opens_as_a_table_file_which_edits_and_survives_reading()
    {
        var csv = Text(Create("cities.csv", "name,people\r\nOslo,700000\r\nBergen,290000\r\n"));
        Click(csv, "Open as table");
        Assert.Null(csv.Message);
        Assert.Equal("cities.owtable", _world.Files.Find(Assert.Single(_opened))!.Name);

        using var first = Open(_opened[0]);
        using var second = Open(_opened[0]);
        var grid = Assert.IsType<TableFileEditor>(first.Child).Grid;
        Assert.Equal(DocumentColumnType.Number, grid.Table.Columns[1].Type);
        Assert.False(grid.SetCell(0, 1, "many"));
        Assert.True(grid.SetCell(0, 0, "a \"quoted\"\nline"));
        Assert.True(grid.AddRow());
        Assert.Equal("a \"quoted\"\nline", ((TableFileEditor)second.Child!).Grid.Table.Rows[0][0]);
        Assert.Equal(3, TableFile.Read(Bytes("/cities.owtable"), out _)!.Rows.Count);
        Assert.StartsWith("name,people", Read("/cities.csv"));
    }

    [AvaloniaTheory]
    [InlineData("not json")]
    [InlineData("""{"format":"objectworld.table","version":2,"columns":[],"rows":[]}""")]
    [InlineData("""{"format":"objectworld.table","version":1,"columns":["a:text"],"rows":[["1","2"]]}""")]
    public void A_table_file_that_cannot_be_read_is_not_changed(string text)
    {
        var editor = Assert.IsType<TableFileEditor>(Open(Create("a.owtable", text)).Child);
        Assert.Contains("can't be read", editor.Message);
        Assert.False(editor.Grid.AddColumn());
        Assert.Equal(text, Read("/a.owtable"));
    }

    [AvaloniaFact]
    public async Task A_picture_is_shown_zoomed_and_has_a_thumbnail_and_a_damaged_one_says_so()
    {
        using var bitmap = new SkiaSharp.SKBitmap(300, 100);
        using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var id = Create("a.png", data.ToArray());
        using var view = Open(id);
        var viewer = Assert.IsType<ImageFileViewer>(view.Child);
        await viewer.Loaded;
        Assert.Null(viewer.Message);
        Assert.NotNull(viewer.Picture); // headless bitmaps have no real size
        Click(viewer, "100%");
        Click(viewer, "+");
        Assert.Equal(1.25, viewer.Zoom);

        var thumbnail = await _environment.CreateFileViews().ThumbnailAsync(new FileSnapshotContext(_world.Files.Find(id)!, _world.Contents), 60, TestContext.Current.CancellationToken);
        Assert.IsType<Bitmap>(thumbnail, exactMatch: false);

        using var bad = Open(Create("b.png", "not a picture"));
        await ((ImageFileViewer)bad.Child!).Loaded;
        Assert.Contains("can't be shown", ((ImageFileViewer)bad.Child!).Message);
    }
}
