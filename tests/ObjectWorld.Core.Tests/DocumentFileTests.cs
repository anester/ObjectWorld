using System.Text;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

/// <summary>Documents as links to files (Spec 41 §10).</summary>
public class DocumentFileTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private readonly Runtime.WorldRuntime _world = TestWorld.Create();

    private ObjectId Create(string name, string kind, string content, string columns = "") =>
        _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Document, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["kind"] = WorldValue.Of(kind), ["content"] = WorldValue.Of(content), ["columns"] = WorldValue.Of(columns),
        })).ObjectId!.Value;

    private string Get(ObjectId id, string key) => _world.GetSnapshot(id).GetProperty(key).AsString();
    private void Set(ObjectId id, string key, string value) => _world.ExecuteOrThrow(new SetPropertyCommand(id, key, WorldValue.Of(value)));
    private FileEntry FileOf(ObjectId id) => _world.Files.Find(new FileId(id.Value))!;
    private byte[] Bytes(ObjectId id) => _world.Contents.ReadAll(FileOf(id).Content!.Value, int.MaxValue);
    private void WriteFile(ObjectId id, byte[] bytes) => _world.ExecuteOrThrow(new WriteFileCommand(FileOf(id).Id, _world.Contents.Add(bytes), T0));

    /// <summary>Reads the document again from nothing but its file, as opening the world does.</summary>
    private Runtime.ObjectSnapshot FromFile(ObjectId id) =>
        new LinkedFiles(_world.Types, _world.Contents, WorldFileLimits.Default, T0).Load(_world.Files, _world.GetSnapshot(id) with
        {
            Properties = _world.GetSnapshot(id).Properties.SetItem("content", WorldValue.Of("")).SetItem("columns", WorldValue.Of("")).SetItem("kind", WorldValue.Of("text")),
        });

    [Theory]
    [InlineData("text", "txt")]
    [InlineData("markdown", "md")]
    [InlineData("html", "html")]
    [InlineData("xml", "xml")]
    public void Each_text_kind_is_a_file_with_exactly_its_text(string kind, string extension)
    {
        const string text = "one\r\ntwo\nthree \u00e5 \U0001F600\t";
        var id = Create("Notes", kind, text);
        Assert.Equal($"/Documents/Notes.{extension}", _world.Files.PathOf(FileOf(id).Id));
        Assert.Equal(Encoding.UTF8.GetBytes(text), Bytes(id));
        Assert.Equal((kind, text), (FromFile(id).GetProperty("kind").AsString(), FromFile(id).GetProperty("content").AsString()));
    }

    [Fact]
    public void A_table_is_a_table_file_with_its_columns_and_types()
    {
        const string columns = "name:text\nqty:number\nsize:choice:S|M";
        var id = Create("Orders", "table", "\"Widget, big\",2.5,M\n,,\n", columns);
        Assert.Equal("Orders.owtable", FileOf(id).Name);
        var table = TableFile.Read(Bytes(id), out var error)!;
        Assert.Null(error);
        Assert.Equal("Widget, big|2.5|M", string.Join("|", table.Rows[0]));
        Assert.Equal((columns, "\"Widget, big\",2.5,M\n,,\n"), (FromFile(id).GetProperty("columns").AsString(), FromFile(id).GetProperty("content").AsString()));

        table.Rows.Add(["Bolt", "1", "S"]);
        WriteFile(id, TableFile.Write(table));
        Assert.EndsWith("Bolt,1,S\n", Get(id, "content"));
    }

    [Theory]
    [InlineData("", "a,b\nc,d\n")] // the rows before the columns
    [InlineData("a:text\nnonsense", "1,2\n")]
    [InlineData("a:number", "not a number\n")]
    [InlineData("a:text", "1,extra\n")]
    public void A_table_that_is_not_whole_yet_keeps_its_texts(string columns, string content)
    {
        var id = Create("Orders", "table", content, columns);
        Assert.Equal((columns, content), (FromFile(id).GetProperty("columns").AsString(), FromFile(id).GetProperty("content").AsString()));
        Assert.Null(TableFile.Read(Bytes(id), out var error)); // the table editor leaves it alone
        Assert.Contains("don't fit", error);
    }

    [Fact]
    public void A_script_may_set_kind_columns_and_rows_in_any_order()
    {
        var id = Create("Orders", "text", "");
        Set(id, "columns", "a:text");
        Set(id, "content", "x\n");
        Set(id, "kind", "table");
        Assert.Equal("Orders.owtable", FileOf(id).Name);
        Assert.Equal("x", TableFile.Read(Bytes(id), out _)!.Rows[0][0]);

        Set(id, "kind", "markdown");
        Assert.Equal(("Orders.md", "markdown", "x\n"), (FileOf(id).Name, FileOf(id).TypeId, Encoding.UTF8.GetString(Bytes(id))));
        Set(id, "kind", "table"); // the columns were kept meanwhile
        Assert.Equal("a:text", FromFile(id).GetProperty("columns").AsString());
    }

    [Fact]
    public void Renaming_the_file_to_another_type_changes_the_kind()
    {
        var id = Create("Notes", "text", "# hi");
        _world.ExecuteOrThrow(new RenameFileCommand(FileOf(id).Id, "Notes.md", "markdown", T0));
        Assert.Equal(("markdown", "# hi"), (Get(id, "kind"), Get(id, "content")));
        _world.ExecuteOrThrow(new RenameFileCommand(FileOf(id).Id, "data.json", "json", T0));
        Assert.Equal("text", Get(id, "kind"));
        Set(id, "content", "{}");
        Assert.Equal("data.json", FileOf(id).Name);
    }

    [Fact]
    public void An_edit_keeps_the_encoding()
    {
        var id = Create("Notes", "text", "");
        foreach (var format in new[] { TextFormat.Utf8, TextFormat.Utf8Bom, TextFormat.Utf16, TextFormat.Utf16BigEndian })
        {
            WriteFile(id, format.GetBytes("\u00e5 old"));
            Assert.Equal("\u00e5 old", Get(id, "content"));
            Set(id, "content", "\u00e5 new");
            Assert.Equal(format.GetBytes("\u00e5 new"), Bytes(id));
        }
        WriteFile(id, []);
        Set(id, "content", "\uFEFFmark");
        Assert.Equal("\uFEFFmark", FromFile(id).GetProperty("content").AsString());
    }

    [Fact]
    public void A_file_that_is_not_text_or_a_table_is_said_and_left_alone()
    {
        var text = Create("Notes", "text", "x");
        WriteFile(text, [0xFF, 0x00, 0x80]);
        Assert.Contains("isn't text", Get(text, "fileStatus"));
        Assert.False(_world.Execute(new SetPropertyCommand(text, "content", WorldValue.Of("y"))).Succeeded);
        Assert.Equal([0xFF, 0x00, 0x80], Bytes(text));

        var table = Create("Orders", "table", "x\n", "a:text");
        WriteFile(table, "{}"u8.ToArray());
        Assert.NotEqual("", Get(table, "fileStatus"));
        Assert.False(_world.Execute(new SetPropertyCommand(table, "columns", WorldValue.Of("b:text"))).Succeeded);
        Assert.Contains("character 0", _world.Execute(new SetPropertyCommand(Create("Z", "text", ""), "content", WorldValue.Of("a\0"))).Error);
    }

    [Fact]
    public void Read_only_is_the_files_own_mark()
    {
        var id = Create("Notes", "text", "x");
        _world.ExecuteOrThrow(new SetFileReadOnlyCommand(FileOf(id).Id, true, T0));
        Assert.True(_world.GetSnapshot(id).GetProperty("readOnly").AsBool());
        Set(id, "content", "scripts can still write");
        _world.ExecuteOrThrow(new SetPropertyCommand(id, "readOnly", WorldValue.Of(false)));
        Assert.False(FileOf(id).ReadOnly);
    }
}
