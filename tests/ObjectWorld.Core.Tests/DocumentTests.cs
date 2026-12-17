using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

/// <summary>Spec 34 §1 and §3: documents, their limits, and table documents.</summary>
public class DocumentTests
{
    private readonly Runtime.WorldRuntime _world = TestWorld.Create();

    private ObjectId Create(string name = "Notes") => _world.Execute(new CreateObjectCommand(TypeKeys.Document, name)).ObjectId!.Value;

    private CommandResult Set(ObjectId id, string key, string value) => _world.Execute(new SetPropertyCommand(id, key, WorldValue.Of(value)));

    [Fact]
    public void ContentOfEveryKind_RoundTripsExactly_IncludingLineEndings()
    {
        var doc = Create();
        const string text = "line one\r\nline two\nunicode: ÅÄÖ ✓ \t tab\n";
        foreach (var kind in DocumentKinds.All)
        {
            Assert.True(Set(doc, "kind", kind).Succeeded);
            Assert.True(Set(doc, "content", text).Succeeded);
            Assert.Equal(text, _world.GetSnapshot(doc).GetProperty("content").AsString());
        }
        Assert.False(Set(doc, "kind", "spreadsheet").Succeeded);
    }

    [Fact]
    public void ADocumentOver2MB_IsRefused_AndLeavesTheOldContent()
    {
        var doc = Create();
        Set(doc, "content", "keep me");

        var result = Set(doc, "content", new string('x', DocumentLimits.MaxDocumentChars + 1));

        Assert.False(result.Succeeded);
        Assert.Equal("keep me", _world.GetSnapshot(doc).GetProperty("content").AsString());
        Assert.True(Set(doc, "content", new string('x', DocumentLimits.MaxDocumentChars)).Succeeded); // exactly the limit fits
    }

    [Fact]
    public void AllTheDocumentsOfAWorld_AreCappedTogether()
    {
        var chunk = new string('y', DocumentLimits.MaxDocumentChars);
        var docs = Enumerable.Range(0, 10).Select(i => Create("D" + i)).ToList();
        foreach (var doc in docs)
            Assert.True(Set(doc, "content", chunk).Succeeded); // 10 x 2 MB = 20 MB

        var eleventh = Create("D10");
        var refused = Set(eleventh, "content", "one more");

        Assert.False(refused.Succeeded);
        Assert.Contains("20 MB", refused.Error);
        Assert.Equal("", _world.GetSnapshot(eleventh).GetProperty("content").AsString());
        // Shrinking is always allowed.
        Assert.True(Set(docs[0], "content", "short").Succeeded);
        Assert.True(Set(eleventh, "content", "one more").Succeeded);
    }

    [Fact]
    public void Csv_RoundTrips_CommasQuotesNewlinesAndUnicode()
    {
        var rows = new List<IReadOnlyList<string?>>
        {
            new string?[] { "a, b", "say \"hi\"", "two\nlines" },
            new string?[] { "ÅÄÖ ✓", null, " padded " },
            new string?[] { "", "", "" },
        };

        var text = Csv.Write(rows);
        var back = Csv.Parse(text);

        Assert.DoesNotContain('\r', text);
        Assert.Equal(["a, b", "say \"hi\"", "two\nlines"], back[0]);
        Assert.Equal(["ÅÄÖ ✓", "", " padded "], back[1]);
        Assert.Equal(["", "", ""], back[2]);
        Assert.Equal(3, back.Count);
        Assert.Equal(2, Csv.Parse("a,b\r\nc,d\r\n").Count); // CRLF in, whatever the checkout does
        Assert.Single(Csv.Parse(Csv.Write([new string?[] { null }]))); // a lone empty cell isn't a blank line
    }

    [Fact]
    public void Table_TypesAreChecked_AndRowsRoundTripThroughTheProperties()
    {
        var table = DocumentTable.Create(
        [
            new("name", DocumentColumnType.Text, DocumentColumn.NoChoices),
            new("qty", DocumentColumnType.Number, DocumentColumn.NoChoices),
            new("done", DocumentColumnType.Bool, DocumentColumn.NoChoices),
            new("due", DocumentColumnType.Date, DocumentColumn.NoChoices),
            new("size", DocumentColumnType.Choice, ["S", "M", "L"]),
        ]);

        Assert.Null(table.Add(new Dictionary<string, object?> { ["name"] = "Widget, large", ["qty"] = 2.5, ["done"] = true, ["due"] = new DateOnly(2026, 1, 31), ["size"] = "M" }));
        Assert.Contains("isn't a number", table.Add(new Dictionary<string, object?> { ["qty"] = "lots" }));
        Assert.Contains("true or false", table.Add(new Dictionary<string, object?> { ["done"] = "yes" }));
        Assert.Contains("isn't a date", table.Add(new Dictionary<string, object?> { ["due"] = "31/01/2026" }));
        Assert.Contains("one of", table.Add(new Dictionary<string, object?> { ["size"] = "XL" }));
        Assert.Contains("no column", table.Add(new Dictionary<string, object?> { ["nothing"] = 1 }));
        Assert.Single(table.Rows);

        var doc = Create("Orders");
        Set(doc, "kind", "table");
        Assert.True(Set(doc, "columns", table.ColumnsText()).Succeeded);
        Assert.True(Set(doc, "content", table.ContentText()).Succeeded);

        var back = DocumentTable.Parse(_world.GetSnapshot(doc).GetProperty("columns").AsString(), _world.GetSnapshot(doc).GetProperty("content").AsString(), out var error);
        Assert.Null(error);
        Assert.Equal(table.Columns, back.Columns, (a, b) => a.Name == b.Name && a.Type == b.Type && a.Choices.SequenceEqual(b.Choices));
        Assert.Equal("Widget, large|2.5|true|2026-01-31|M", string.Join("|", back.Rows[0]));
        Assert.Null(back.Validate());
        Assert.Equal([0], back.Find(new Dictionary<string, object?> { ["size"] = "M" }));
    }

    [Fact]
    public void Table_Limits_AndNames()
    {
        var wide = DocumentTable.Create(Enumerable.Range(0, DocumentLimits.MaxColumns + 1).Select(i => new DocumentColumn("c" + i, DocumentColumnType.Text, DocumentColumn.NoChoices)));
        Assert.Contains("at most 100 columns", wide.Validate());
        var twice = DocumentTable.Create([new("a", DocumentColumnType.Text, DocumentColumn.NoChoices), new("A", DocumentColumnType.Number, DocumentColumn.NoChoices)]);
        Assert.Contains("two columns", twice.Validate());
        var bad = DocumentTable.Create([new("a:b", DocumentColumnType.Text, DocumentColumn.NoChoices)]);
        Assert.NotNull(bad.Validate());

        var tall = DocumentTable.Create([new("a", DocumentColumnType.Text, DocumentColumn.NoChoices)]);
        for (var i = 0; i < DocumentLimits.MaxRows; i++)
            tall.Rows.Add(["x"]);
        Assert.Null(tall.Validate());
        Assert.Contains("50000", tall.Add(new Dictionary<string, object?> { ["a"] = "one more" }));
    }
}
