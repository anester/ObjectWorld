using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Forms;

namespace ObjectWorld.Core.Tests;

/// <summary>Spec 35: the field rules and the table write.</summary>
public class FormFieldTests
{
    [Fact]
    public void Fields_RoundTripThroughJson()
    {
        FormField[] fields = [new() { Name = "a", Required = true, MaxLength = 5 }, new() { Name = "n", Type = "number", Min = "1", Max = "3" }];
        var back = FormFields.Parse(FormFields.Write(fields), out var error);
        Assert.Null(error);
        Assert.Equal(fields, back);
    }

    [Theory]
    [InlineData("""[{"name":"1x"}]""")]
    [InlineData("""[{"name":"a"},{"name":"a"}]""")]
    [InlineData("""[{"name":"a","type":"colour"}]""")]
    [InlineData("""[{"name":"a","type":"choice"}]""")]
    [InlineData("not json")]
    public void BadFields_AreRefusedWithAReason(string json)
    {
        Assert.Empty(FormFields.Parse(json, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Rules_NameTheLimit()
    {
        var n = new FormField { Name = "n", Type = "number", Min = "1", Max = "10", Step = 2 };
        Assert.Equal("n: enter a number between 1 and 10.", n.Check("11"));
        Assert.Contains("steps of 2", n.Check("2"));
        Assert.Null(n.Check("3"));
        Assert.Null(n.Check(""));
        Assert.Equal("Id is required.", new FormField { Name = "i", Label = "Id", Required = true }.Check(""));
        var t = new FormField { Name = "code", Pattern = "[A-Z]{3}" };
        Assert.Null(t.Check("ABC"));
        Assert.Contains("doesn't match", t.Check("ABCD"));
        Assert.Contains("isn't a valid regular expression", new FormField { Name = "x", Pattern = "(" }.Check("a"));
        Assert.Contains("one of a, b", new FormField { Name = "c", Type = "choice", Choices = "a|b" }.Check("z"));
    }

    private static DocumentTable Table() => DocumentTable.Parse("name:text\nqty:number", "a,1\n", out _);

    private static readonly FormField[] Two = [new() { Name = "name" }, new() { Name = "qty", Type = "number" }];

    [Fact]
    public void Submit_AppendsUpdatesAndUpserts_AndLeavesTheTableAloneOnAProblem()
    {
        var table = Table();
        Assert.Null(FormFields.Submit(table, Two, new Dictionary<string, string?> { ["name"] = "b", ["qty"] = "2" }, "append", "", null, false));
        Assert.Equal(2, table.Rows.Count);

        Assert.Null(FormFields.Submit(table, Two, new Dictionary<string, string?> { ["name"] = "a", ["qty"] = "9" }, "update", "name", "a", false));
        Assert.Equal("9", table.Rows[0][1]);

        Assert.Contains("No row has name = z", FormFields.Submit(table, Two, new Dictionary<string, string?> { ["name"] = "z" }, "update", "name", "z", false));
        Assert.Equal(2, table.Rows.Count);
        Assert.Null(FormFields.Submit(table, Two, new Dictionary<string, string?> { ["name"] = "z" }, "update", "name", "z", true));
        Assert.Equal(3, table.Rows.Count);

        Assert.Contains("isn't a number", FormFields.Submit(table, Two, new Dictionary<string, string?> { ["name"] = "q", ["qty"] = "many" }, "append", "", null, false));
        Assert.Equal(3, table.Rows.Count);
    }

    [Fact]
    public void ExtraFields_AreRefused_ButNotesAndSecretsAreNotWritten()
    {
        var table = Table();
        FormField[] fields = [.. Two, new() { Name = "pin", Secret = true }, new() { Name = "intro", Type = "note" }];
        Assert.Empty(FormFields.NotInTable(fields, table));
        Assert.Equal(["extra"], FormFields.NotInTable([.. Two, new FormField { Name = "extra" }], table));
        Assert.Null(FormFields.Submit(table, fields, new Dictionary<string, string?> { ["name"] = "b", ["pin"] = "1234" }, "append", "", null, false));
        Assert.DoesNotContain("1234", table.ContentText());
    }
}
