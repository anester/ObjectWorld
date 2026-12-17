using System.Collections;
using System.Collections.Immutable;
using System.Globalization;

namespace ObjectWorld.Core.Values;

public enum ValueKind
{
    Null,
    Bool,
    Int,
    Double,
    String,
    DateTime,
    Reference,
    List,
    Map,
}

public static class ValueLimits
{
    /// <summary>The most one text value may hold; properties set their own, lower, limits (a document's content may be 2 MB, Spec 34).</summary>
    public const int MaxStringLength = 4 * 1024 * 1024;
    public const int MaxCollectionCount = 10_000;
    public const int MaxDepth = 32;
    public const int MaxMapKeyLength = 256;
}

/// <summary>
/// Closed, tagged, immutable value model. Every value stored in the world is one of these,
/// so mutation always goes through runtime commands and notifications.
/// </summary>
public abstract record WorldValue
{
    private protected WorldValue() { }

    public abstract ValueKind Kind { get; }

    /// <summary>Nesting depth: 0 for scalars, 1 + deepest child for collections.</summary>
    public virtual int Depth => 0;

    public static WorldValue Null => NullValue.Instance;

    public static WorldValue Of(bool value) => value ? BoolValue.True : BoolValue.False;
    public static WorldValue Of(long value) => new IntValue(value);
    public static WorldValue Of(double value) => new DoubleValue(value);
    public static WorldValue Of(string? value) => value is null ? Null : new StringValue(value);
    public static WorldValue Of(DateTimeOffset value) => new DateTimeValue(value);
    public static WorldValue Of(ObjectId value) => new ReferenceValue(value);
    public static WorldValue List(params IEnumerable<WorldValue> items) => new ListValue(items);
    public static WorldValue Map(IEnumerable<KeyValuePair<string, WorldValue>> entries) => new MapValue(entries);

    /// <summary>
    /// Converts a supported CLR value into a world value, deep-copying collections.
    /// Unsupported CLR objects are rejected rather than stored.
    /// </summary>
    public static WorldValue FromObject(object? value) => FromObject(value, 0);

    private static WorldValue FromObject(object? value, int depth)
    {
        if (depth > ValueLimits.MaxDepth)
            throw new WorldValueException($"Value nesting exceeds the limit of {ValueLimits.MaxDepth}.");

        switch (value)
        {
            case null: return Null;
            case WorldValue v: return v;
            case bool b: return Of(b);
            case sbyte or byte or short or ushort or int or uint or long:
                return Of(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            case ulong u:
                return u <= long.MaxValue ? Of((long)u) : throw new WorldValueException("UInt64 value is out of Int64 range.");
            case float f: return Of((double)f);
            case double d: return Of(d);
            case decimal m: return Of((double)m);
            case string s: return Of(s);
            case char c: return Of(c.ToString());
            case DateTimeOffset dto: return Of(dto);
            case DateTime dt:
                if (dt.Kind == DateTimeKind.Unspecified)
                    throw new WorldValueException("DateTime with unspecified kind is ambiguous; use DateTimeOffset or a UTC/local DateTime.");
                return Of(new DateTimeOffset(dt));
            case ObjectId id: return Of(id);
            case Guid:
                throw new WorldValueException("A raw Guid is not a world value; use ObjectId for references or a string for plain text.");
            case IDictionary dictionary:
            {
                var entries = new List<KeyValuePair<string, WorldValue>>(dictionary.Count);
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is not string key)
                        throw new WorldValueException("Map keys must be strings.");
                    entries.Add(new(key, FromObject(entry.Value, depth + 1)));
                }
                return new MapValue(entries);
            }
            case IEnumerable enumerable:
            {
                var items = new List<WorldValue>();
                foreach (var item in enumerable)
                {
                    if (items.Count >= ValueLimits.MaxCollectionCount)
                        throw new WorldValueException($"List exceeds the limit of {ValueLimits.MaxCollectionCount} items.");
                    items.Add(FromObject(item, depth + 1));
                }
                return new ListValue(items);
            }
            default:
                throw new WorldValueException($"Values of CLR type '{value.GetType().FullName}' cannot be stored in the world.");
        }
    }

    public bool IsNull => Kind == ValueKind.Null;

    public bool AsBool() => this is BoolValue b ? b.Value : throw KindMismatch(ValueKind.Bool);
    public long AsInt() => this is IntValue i ? i.Value : throw KindMismatch(ValueKind.Int);

    public double AsDouble() => this switch
    {
        DoubleValue d => d.Value,
        IntValue i => i.Value,
        _ => throw KindMismatch(ValueKind.Double),
    };

    public string AsString() => this is StringValue s ? s.Value : throw KindMismatch(ValueKind.String);
    public string? AsStringOrNull() => this is NullValue ? null : AsString();
    public DateTimeOffset AsDateTime() => this is DateTimeValue t ? t.Value : throw KindMismatch(ValueKind.DateTime);
    public ObjectId AsReference() => this is ReferenceValue r ? r.Target : throw KindMismatch(ValueKind.Reference);

    private WorldValueException KindMismatch(ValueKind expected) =>
        new($"Expected a {expected} value but found {Kind}.");
}

public sealed record NullValue : WorldValue
{
    public static readonly NullValue Instance = new();
    private NullValue() { }
    public override ValueKind Kind => ValueKind.Null;
    public override string ToString() => "null";
}

public sealed record BoolValue : WorldValue
{
    public static readonly BoolValue True = new(true);
    public static readonly BoolValue False = new(false);
    private BoolValue(bool value) => Value = value;
    public bool Value { get; }
    public override ValueKind Kind => ValueKind.Bool;
    public override string ToString() => Value ? "true" : "false";
}

public sealed record IntValue(long Value) : WorldValue
{
    public override ValueKind Kind => ValueKind.Int;
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

public sealed record DoubleValue : WorldValue
{
    public DoubleValue(double value)
    {
        if (!double.IsFinite(value))
            throw new WorldValueException("Double values must be finite (no NaN or infinity).");
        Value = value;
    }

    public double Value { get; }
    public override ValueKind Kind => ValueKind.Double;
    public override string ToString() => Value.ToString("R", CultureInfo.InvariantCulture);
}

public sealed record StringValue : WorldValue
{
    public StringValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > ValueLimits.MaxStringLength)
            throw new WorldValueException($"String exceeds the limit of {ValueLimits.MaxStringLength} characters.");
        Value = value;
    }

    public string Value { get; }
    public override ValueKind Kind => ValueKind.String;
    public override string ToString() => Value;
}

public sealed record DateTimeValue(DateTimeOffset Value) : WorldValue
{
    public override ValueKind Kind => ValueKind.DateTime;
    public override string ToString() => Value.ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>A reference to another world object, distinct from plain strings or IDs-as-text.</summary>
public sealed record ReferenceValue : WorldValue
{
    public ReferenceValue(ObjectId target)
    {
        if (target.IsEmpty)
            throw new WorldValueException("A reference cannot target the empty ObjectId.");
        Target = target;
    }

    public ObjectId Target { get; }
    public override ValueKind Kind => ValueKind.Reference;
    public override string ToString() => $"@{Target}";
}

public sealed record ListValue : WorldValue
{
    private readonly int _depth;

    public ListValue(IEnumerable<WorldValue> items)
    {
        Items = [.. items];
        if (Items.Length > ValueLimits.MaxCollectionCount)
            throw new WorldValueException($"List exceeds the limit of {ValueLimits.MaxCollectionCount} items.");
        foreach (var item in Items)
            ArgumentNullException.ThrowIfNull(item, nameof(items));
        _depth = 1 + (Items.IsEmpty ? 0 : Items.Max(i => i.Depth));
        if (_depth > ValueLimits.MaxDepth)
            throw new WorldValueException($"Value nesting exceeds the limit of {ValueLimits.MaxDepth}.");
    }

    public ImmutableArray<WorldValue> Items { get; }
    public override ValueKind Kind => ValueKind.List;
    public override int Depth => _depth;

    public bool Equals(ListValue? other) =>
        other is not null && Items.SequenceEqual(other.Items);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in Items)
            hash.Add(item);
        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(", ", Items)}]";
}

public sealed record MapValue : WorldValue
{
    private readonly int _depth;

    public MapValue(IEnumerable<KeyValuePair<string, WorldValue>> entries)
    {
        var builder = ImmutableSortedDictionary.CreateBuilder<string, WorldValue>(StringComparer.Ordinal);
        foreach (var (key, value) in entries)
        {
            if (string.IsNullOrEmpty(key) || key.Length > ValueLimits.MaxMapKeyLength)
                throw new WorldValueException($"Map keys must be 1-{ValueLimits.MaxMapKeyLength} characters.");
            ArgumentNullException.ThrowIfNull(value, nameof(entries));
            if (!builder.TryAdd(key, value))
                throw new WorldValueException($"Duplicate map key '{key}'.");
            if (builder.Count > ValueLimits.MaxCollectionCount)
                throw new WorldValueException($"Map exceeds the limit of {ValueLimits.MaxCollectionCount} entries.");
        }
        Entries = builder.ToImmutable();
        _depth = 1 + (Entries.IsEmpty ? 0 : Entries.Values.Max(v => v.Depth));
        if (_depth > ValueLimits.MaxDepth)
            throw new WorldValueException($"Value nesting exceeds the limit of {ValueLimits.MaxDepth}.");
    }

    public ImmutableSortedDictionary<string, WorldValue> Entries { get; }
    public override ValueKind Kind => ValueKind.Map;
    public override int Depth => _depth;

    public bool Equals(MapValue? other) =>
        other is not null && Entries.Count == other.Entries.Count &&
        Entries.All(e => other.Entries.TryGetValue(e.Key, out var v) && e.Value.Equals(v));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var (key, value) in Entries)
        {
            hash.Add(key);
            hash.Add(value);
        }
        return hash.ToHashCode();
    }

    public override string ToString() => $"{{{string.Join(", ", Entries.Select(e => $"{e.Key}: {e.Value}"))}}}";
}
