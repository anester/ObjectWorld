using System.Diagnostics.CodeAnalysis;

namespace ObjectWorld.Core.Schema;

public sealed class TypeRegistry
{
    private readonly Dictionary<string, ObjectTypeDefinition> _types = new(StringComparer.Ordinal);

    public void Register(ObjectTypeDefinition type)
    {
        if (!_types.TryAdd(type.Key, type))
            throw new InvalidOperationException($"Object type '{type.Key}' is already registered.");
    }

    public bool TryGet(string key, [NotNullWhen(true)] out ObjectTypeDefinition? type) =>
        _types.TryGetValue(key, out type);

    public ObjectTypeDefinition Get(string key) =>
        TryGet(key, out var type) ? type : throw new KeyNotFoundException($"Unknown object type '{key}'.");

    public IReadOnlyCollection<ObjectTypeDefinition> All => _types.Values;
}
