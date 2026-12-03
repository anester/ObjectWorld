namespace ObjectWorld.Core;

/// <summary>Immutable, persistent identity of a world object. Names are labels; this is identity.</summary>
public readonly record struct ObjectId(Guid Value)
{
    public static ObjectId New() => new(Guid.NewGuid());

    public bool IsEmpty => Value == Guid.Empty;

    public static ObjectId Parse(string text) => new(Guid.Parse(text));

    public override string ToString() => Value.ToString("D");
}
