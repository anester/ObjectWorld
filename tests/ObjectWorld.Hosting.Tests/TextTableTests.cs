using ObjectWorld.Core.Values;

namespace ObjectWorld.Hosting.Tests;

public class TextTableTests
{
    [Fact]
    public void Csv_BecomesTypedColumns()
    {
        var table = TextTableRuntime.Parse("name,restarts,cpu,at,note\nshop,2,0.5,2026-01-05T10:00:00Z,\"a, \"\"b\"\"\"\r\n\nmail,,2,,x\n", DateTimeOffset.UnixEpoch)!;

        Assert.Equal(["name", "restarts", "cpu", "at", "note"], table.Columns.Select(c => c.Name));
        Assert.Equal([ValueKind.String, ValueKind.Int, ValueKind.Double, ValueKind.DateTime, ValueKind.String], table.Columns.Select(c => c.Kind));
        Assert.Equal(2, table.RowCount);
        Assert.Equal("a, \"b\"", table.GetValue(0, 4).AsString());
        Assert.True(table.GetValue(1, 1).IsNull);
        Assert.Null(TextTableRuntime.Parse("  \n", DateTimeOffset.UnixEpoch));
    }
}
