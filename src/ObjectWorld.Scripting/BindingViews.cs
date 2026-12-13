using System.Dynamic;
using System.Globalization;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Scripting;

/// <summary>Something a binding reads isn't there yet, e.g. a query that hasn't run: keep the last value.</summary>
internal sealed class BindingPendingException : Exception;

/// <summary>A binding can't read what it names.</summary>
internal sealed class BindingException(string message) : Exception(message);

/// <summary>
/// What an object's name means inside a binding: a read-only view of one snapshot of it, plus the
/// result of a data source. Members are property keys, or a data source's column names.
/// </summary>
internal sealed class BindingObject(ObjectSnapshot snapshot, bool isDataSource, DataResult? result) : DynamicObject
{
    private string Name => snapshot.Name ?? snapshot.TypeKey;

    /// <summary>The value of a member as a world value.</summary>
    public WorldValue Read(string member)
    {
        if (result is not null && Column(member) is { } column)
            return WorldValue.List(Cells(column, ValueLimits.MaxCollectionCount));
        if (snapshot.Properties.TryGetValue(member, out var value))
            return value;
        foreach (var (key, property) in snapshot.Properties)
        {
            if (string.Equals(key, member, StringComparison.OrdinalIgnoreCase))
                return property;
        }
        if (isDataSource)
        {
            if (result is null)
                throw new BindingPendingException();
            if (member is "rowCount" or "count")
                return WorldValue.Of((long)result.RowCount);
            throw new BindingException($"{Name} has no property or column '{member}'.");
        }
        return member == "name" ? WorldValue.Of(snapshot.Name) : throw new BindingException($"{Name} has no property '{member}'.");
    }

    private int? Column(string name)
    {
        for (var i = 0; i < result!.Columns.Count; i++)
        {
            if (result.Columns[i].Name == name)
                return i;
        }
        return null;
    }

    private IEnumerable<WorldValue> Cells(int column, int max) =>
        Enumerable.Range(0, Math.Min(result!.RowCount, max)).Select(r => result.GetValue(r, column));

    public override bool TryGetMember(GetMemberBinder binder, out object? value)
    {
        value = BindingValues.ToClr(Read(binder.Name));
        return true;
    }

    /// <summary><c>sum</c>, <c>average</c>, <c>min</c>, <c>max</c> and <c>first</c> of a column, and <c>count()</c>.</summary>
    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? value)
    {
        value = null;
        if (!isDataSource)
            return false;
        if (result is null)
            throw new BindingPendingException();
        if (binder.Name == "count" && args is { Length: 0 })
        {
            value = (long)result.RowCount;
            return true;
        }
        if (binder.Name is not ("sum" or "average" or "min" or "max" or "first") || args is not [string name])
            return false;
        var column = Column(name) ?? throw new BindingException($"{Name} has no column '{name}'.");
        if (binder.Name == "first")
        {
            value = result.RowCount == 0 ? null : BindingValues.ToClr(result.GetValue(0, column));
            return true;
        }
        var numbers = Cells(column, result.RowCount).Where(c => c is IntValue or DoubleValue).Select(c => c.AsDouble()).ToList();
        value = binder.Name == "sum" ? numbers.Sum()
            : numbers.Count == 0 ? null
            : binder.Name == "average" ? numbers.Average()
            : binder.Name == "min" ? numbers.Min()
            : numbers.Max();
        return true;
    }

    public override bool TrySetMember(SetMemberBinder binder, object? value) =>
        throw new BindingException("A binding can only read.");
}

/// <summary>A map value inside a binding, e.g. a grid's selected <c>row</c>.</summary>
internal sealed class BindingMap(MapValue map) : DynamicObject
{
    public MapValue Value => map;

    public WorldValue Read(string key)
    {
        if (map.Entries.TryGetValue(key, out var value))
            return value;
        foreach (var (name, entry) in map.Entries)
        {
            if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return WorldValue.Null;
    }

    public override bool TryGetMember(GetMemberBinder binder, out object? value)
    {
        value = BindingValues.ToClr(Read(binder.Name));
        return true;
    }

    public override bool TryGetIndex(GetIndexBinder binder, object[] indexes, out object? value)
    {
        value = indexes is [string key] ? BindingValues.ToClr(Read(key)) : null;
        return indexes is [string];
    }

    public override string ToString() => map.ToString();
}

internal static class BindingValues
{
    public static object? ToClr(WorldValue value) => value switch
    {
        BoolValue b => b.Value,
        IntValue i => i.Value,
        DoubleValue d => d.Value,
        StringValue s => s.Value,
        DateTimeValue t => t.Value,
        ReferenceValue r => r.Target,
        ListValue l => l.Items.Select(ToClr).ToList(),
        MapValue m => new BindingMap(m),
        _ => null,
    };

    public static WorldValue FromClr(object? value) => value switch
    {
        BindingMap map => map.Value,
        BindingObject => throw new BindingException("Name a property of the object."),
        System.Collections.IEnumerable list when value is not string and not System.Collections.IDictionary =>
            WorldValue.List(list.Cast<object?>().Take(ValueLimits.MaxCollectionCount).Select(FromClr)),
        _ => WorldValue.FromObject(value),
    };

    /// <summary>A value as text, the way a template writes it.</summary>
    public static string Text(WorldValue value) => value switch
    {
        NullValue => "",
        DateTimeValue t => t.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        ListValue l => string.Join(", ", l.Items.Select(Text)),
        _ => value.ToString() ?? "",
    };
}
