using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class WorldValueTests
{
    [Theory]
    [InlineData(42, ValueKind.Int)]
    [InlineData(42L, ValueKind.Int)]
    [InlineData(1.5, ValueKind.Double)]
    [InlineData(1.5f, ValueKind.Double)]
    [InlineData(true, ValueKind.Bool)]
    [InlineData("hi", ValueKind.String)]
    [InlineData(null, ValueKind.Null)]
    public void FromObject_MapsSupportedScalars(object? input, ValueKind expected) =>
        Assert.Equal(expected, WorldValue.FromObject(input).Kind);

    [Fact]
    public void ObjectIdBecomesReference_DistinctFromString()
    {
        var id = ObjectId.New();
        var reference = WorldValue.FromObject(id);
        var text = WorldValue.FromObject(id.ToString());

        Assert.Equal(ValueKind.Reference, reference.Kind);
        Assert.Equal(id, reference.AsReference());
        Assert.NotEqual(reference, text);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFiniteDoubles_AreRejected(double value) =>
        Assert.Throws<WorldValueException>(() => WorldValue.Of(value));

    [Fact]
    public void UnsupportedClrObjects_AreRejected()
    {
        Assert.Throws<WorldValueException>(() => WorldValue.FromObject(new object()));
        Assert.Throws<WorldValueException>(() => WorldValue.FromObject(Guid.NewGuid()));
        Assert.Throws<WorldValueException>(() => WorldValue.FromObject(new DateTime(2026, 1, 1)));
        Assert.Throws<WorldValueException>(() => WorldValue.FromObject(new Dictionary<int, string> { [1] = "x" }));
    }

    [Fact]
    public void Collections_AreDeepCopied()
    {
        var source = new List<object> { 1, "a" };
        var value = (ListValue)WorldValue.FromObject(source);
        source.Add(3);

        Assert.Equal(2, value.Items.Length);
    }

    [Fact]
    public void Collections_UseStructuralEquality()
    {
        var a = WorldValue.FromObject(new Dictionary<string, object> { ["x"] = new[] { 1, 2 }, ["y"] = "z" });
        var b = WorldValue.FromObject(new Dictionary<string, object> { ["y"] = "z", ["x"] = new List<long> { 1, 2 } });

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, WorldValue.FromObject(new Dictionary<string, object> { ["x"] = new[] { 2, 1 }, ["y"] = "z" }));
    }

    [Fact]
    public void NestingBeyondLimit_IsRejected()
    {
        WorldValue value = WorldValue.Of(1L);
        for (var i = 0; i < ValueLimits.MaxDepth; i++)
            value = WorldValue.List(value);

        Assert.Equal(ValueLimits.MaxDepth, value.Depth);
        Assert.Throws<WorldValueException>(() => WorldValue.List(value));
    }

    [Fact]
    public void OversizedValues_AreRejected()
    {
        Assert.Throws<WorldValueException>(() => WorldValue.Of(new string('x', ValueLimits.MaxStringLength + 1)));
        Assert.Throws<WorldValueException>(() => WorldValue.FromObject(Enumerable.Range(0, ValueLimits.MaxCollectionCount + 1)));
        Assert.Throws<WorldValueException>(() => WorldValue.Map([new("", WorldValue.Null)]));
    }

    [Fact]
    public void Accessors_ReportKindMismatch()
    {
        Assert.Equal(3.0, WorldValue.Of(3L).AsDouble());
        Assert.Throws<WorldValueException>(() => WorldValue.Of("3").AsInt());
    }
}
