using System.Text;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

/// <summary>Spec 41.14: a workbook in one of the world's files.</summary>
public class SheetFileTests
{
    private sealed class FakeFile(string name, byte[] contents) : IFileContext
    {
        public byte[] Contents { get; private set; } = contents;
        public List<(string Name, string Type, byte[] Contents)> Made { get; } = [];
        public string? Refuse { get; set; }
        public string Name => name;
        public string? TypeId => null;
        public long Size => Contents.Length;
        public bool IsReadOnly { get; set; }
        public Stream OpenRead() => new MemoryStream(Contents, writable: false);

        public bool Save(byte[] contents, out string? error)
        {
            error = Refuse;
            if (error is null) Change(contents);
            return error is null;
        }

        public void Change(byte[] contents)
        {
            Contents = contents;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public string? CreateBeside(string name, string typeId, byte[] contents)
        {
            if (Refuse is null) Made.Add((name, typeId, contents));
            return Refuse;
        }

        public event EventHandler? Changed;
    }

    private static readonly CellAddress A1 = new(1, 1);

    private static byte[] Book(string value)
    {
        var book = Workbook.CreateEmpty();
        book.Sheets[0].Set(A1, new Cell { Value = CellValue.Of(value) });
        return SheetFiles.ToBytes(WorkbookSerializer.Write(book));
    }

    private static string First(byte[] contents) =>
        SheetGridControl.DisplayText(WorkbookSerializer.Read(Encoding.UTF8.GetString(contents)).Sheets[0].Get(A1)!.Value);

    [Fact]
    public void A_file_is_edited_saved_and_followed()
    {
        var file = new FakeFile("Budget.owsheet", Book("Tea"));
        using var view = new SheetFileView(file);
        Assert.Equal("Tea", view.Pane.FormulaBarText);

        Assert.True(view.Pane.CommitFormulaBar("Biscuits \u65e5"));
        Assert.Equal("Biscuits \u65e5", First(file.Contents));

        file.Change(Book("From elsewhere"));
        Assert.True(view.Pane.GoTo("A1"));
        Assert.Equal("From elsewhere", view.Pane.FormulaBarText);

        file.Refuse = "The world is full.";
        view.Pane.CommitFormulaBar("lost?");
        Assert.Equal("Not saved: The world is full.", view.Pane.MessageText);
        Assert.Equal("From elsewhere", First(file.Contents));
        file.Refuse = null;
        Assert.True(view.Pane.CommitFormulaBar("saved"));
        Assert.Equal("", view.Pane.MessageText);
        Assert.Contains("lost?", System.Text.Encoding.UTF8.GetString(file.Contents)); // the refused edit was still in the grid, so it is saved now
    }

    [Fact]
    public void A_read_only_file_is_only_shown()
    {
        var file = new FakeFile("Budget.owsheet", Book("Tea")) { IsReadOnly = true };
        using var view = new SheetFileView(file);
        Assert.True(view.Pane.GridControl.ReadOnly);
        view.Pane.CommitFormulaBar("Coffee");
        Assert.Equal("Tea", First(file.Contents));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("{\"format\":\"objectworld-workbook\",\"version\":99}")]
    public void A_file_that_is_no_workbook_is_said_and_left_alone(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var file = new FakeFile("Budget.owsheet", bytes);
        using var view = new SheetFileView(file);
        Assert.Contains("can't be shown", view.Pane.MessageText);
        view.Pane.CommitFormulaBar("x");
        Assert.Equal(bytes, file.Contents);
    }

    [Fact]
    public void Bytes_that_are_not_utf8_are_never_written_over()
    {
        byte[] bytes = [0x7B, 0xFF, 0xFE, 0x7D];
        var file = new FakeFile("Budget.owsheet", bytes);
        using var view = new SheetFileView(file);
        Assert.Contains("UTF-8", view.Pane.MessageText);
        view.Pane.CommitFormulaBar("x");
        Assert.Equal(bytes, file.Contents);
        Assert.Throws<WorldFileException>(() => SheetFiles.Link.Read(new FileEntry(new FileId(Guid.NewGuid()), null, "a.owsheet", null), bytes));
    }

    [Fact]
    public void The_property_and_the_file_have_the_same_text()
    {
        const string text = "{ \"kept\": \"exactly \u00e9\" }\r\n";
        var bytes = SheetFiles.Link.Write(new Dictionary<string, WorldValue> { ["workbook"] = WorldValue.Of(text) }, null);
        var entry = new FileEntry(new FileId(Guid.NewGuid()), null, "a.owsheet", null);
        Assert.Equal(text, SheetFiles.Link.Read(entry, bytes)["workbook"].AsString());
        Assert.Throws<WorldFileException>(() => SheetFiles.Link.Read(entry with { Name = "a.txt" }, bytes));
        Assert.Single(WorkbookSerializer.Read(Encoding.UTF8.GetString(SheetFiles.Template())).Sheets);
    }

    [Fact]
    public void An_xlsx_is_imported_beside_itself_and_stays()
    {
        var bytes = Xlsx.Write(WorkbookSerializer.Read(Encoding.UTF8.GetString(Book("Tea"))));
        var file = new FakeFile("Budget.xlsx", bytes);
        var view = new XlsxFileView(file);
        Assert.True(view.Import());
        var made = Assert.Single(file.Made);
        Assert.Equal(("Budget.owsheet", SheetFiles.TypeId), (made.Name, made.Type));
        Assert.Equal("Tea", First(made.Contents));
        Assert.Equal(bytes, file.Contents);
        Assert.Contains("1 cells", view.ResultText);

        file.Refuse = "No room.";
        Assert.False(view.Import());
        Assert.Equal("No room.", view.ResultText);
        var bad = new XlsxFileView(new FakeFile("Bad.xlsx", [1, 2, 3]));
        Assert.False(bad.Import());
        Assert.Contains("Can't import", bad.ResultText);
    }
}
