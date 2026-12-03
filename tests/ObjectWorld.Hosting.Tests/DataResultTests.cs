using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Hosting.Tests;

public class DataResultTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private static DataResult Orders(int rows, int maxRows = 100)
    {
        var builder = new DataResultBuilder([new("id", ValueKind.Null), new("customer", ValueKind.Null), new("total", ValueKind.Null)], maxRows);
        for (var i = 1; i <= rows; i++)
            builder.AddRow(WorldValue.Of((long)i), WorldValue.Of($"C{i}"), i % 3 == 0 ? WorldValue.Null : WorldValue.Of(i * 10.5));
        return builder.Build(At);
    }

    [Fact]
    public void Builder_InfersColumnKinds_IgnoringNulls()
    {
        var result = Orders(5);

        Assert.Equal([ValueKind.Int, ValueKind.String, ValueKind.Double], result.Columns.Select(c => c.Kind));
        Assert.Equal(5, result.RowCount);
        Assert.Equal("C2", result.GetValue(1, "customer").AsString());
        Assert.True(result.GetValue(2, 2).IsNull);
        Assert.False(result.Truncated);
        Assert.Equal(At, result.ProducedAt);
    }

    [Fact]
    public void MixedKinds_ReportNullKind()
    {
        var builder = new DataResultBuilder([new("v", ValueKind.Null)]);
        builder.AddRow(WorldValue.Of(1L));
        builder.AddRow(WorldValue.Of("one"));
        Assert.Equal(ValueKind.Null, builder.Build(At).Columns[0].Kind);
    }

    [Fact]
    public void IntsAndDoubles_MakeADoubleColumn()
    {
        var builder = new DataResultBuilder([new("total", ValueKind.Null)]);
        builder.AddRow(WorldValue.Of(30.5));
        builder.AddRow(WorldValue.Of(99L)); // e.g. JSON "99" for 99.0
        builder.AddRow(WorldValue.Null);
        Assert.Equal(ValueKind.Double, builder.Build(At).Columns[0].Kind);
    }

    [Fact]
    public void RowCap_TruncatesAndFlags()
    {
        var result = Orders(rows: 10, maxRows: 4);

        Assert.Equal(4, result.RowCount);
        Assert.True(result.Truncated);
        Assert.EndsWith("(truncated)", result.ToString());
    }

    [Fact]
    public void FromRows_UnionsColumnsInFirstSeenOrder()
    {
        var result = DataResult.FromRows(
        [
            new Dictionary<string, WorldValue> { ["name"] = WorldValue.Of("a"), ["age"] = WorldValue.Of(3L) },
            new Dictionary<string, WorldValue> { ["name"] = WorldValue.Of("b"), ["city"] = WorldValue.Of("Oslo") },
        ], At);

        Assert.Equal(["name", "age", "city"], result.Columns.Select(c => c.Name));
        Assert.True(result.GetValue(1, "age").IsNull);
        Assert.True(result.GetValue(0, "city").IsNull);
    }

    [Fact]
    public void ToWorldValue_ProducesRowMaps_Bounded()
    {
        var value = (ListValue)Orders(5).ToWorldValue(maxRows: 2);

        Assert.Equal(2, value.Items.Length);
        Assert.Equal(WorldValue.Of("C1"), ((MapValue)value.Items[0]).Entries["customer"]);
    }

    [Fact]
    public void InvalidUse_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => new DataResultBuilder([new("a", ValueKind.Null), new("a", ValueKind.Null)]));
        var builder = new DataResultBuilder([new("a", ValueKind.Null)]);
        Assert.Throws<ArgumentException>(() => builder.AddRow(WorldValue.Of(1L), WorldValue.Of(2L)));
        var result = Orders(2);
        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetValue(5, 0));
        Assert.Throws<KeyNotFoundException>(() => result.GetValue(0, "nope"));
    }

    [Fact]
    public void Empty_IsEmpty()
    {
        Assert.Equal(0, DataResult.Empty.RowCount);
        Assert.Empty(DataResult.Empty.Columns);
    }
}
