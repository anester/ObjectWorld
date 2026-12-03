using System.Diagnostics.CodeAnalysis;

namespace ObjectWorld.Core.Schema;

/// <summary>Which extension provides a type, recorded in saved worlds as a requirement.</summary>
public sealed record TypeOwner(string ExtensionId, string Version);

public sealed class TypeRegistry
{
    private readonly Dictionary<string, ObjectTypeDefinition> _types = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TypeOwner> _owners = new(StringComparer.Ordinal);

    /// <param name="owner">The extension providing the type; null for built-in types.</param>
    public void Register(ObjectTypeDefinition type, TypeOwner? owner = null)
    {
        if (!_types.TryAdd(type.Key, type))
            throw new InvalidOperationException($"Object type '{type.Key}' is already registered.");
        if (owner is not null)
            _owners[type.Key] = owner;
    }

    /// <summary>Swaps a type for an inert placeholder, e.g. when a world was saved by a newer version of its extension.</summary>
    public void ReplaceWithPlaceholder(string key)
    {
        var existing = Get(key);
        _types[key] = ObjectTypeDefinition.Placeholder(key, existing.IsVisual);
    }

    public bool TryGet(string key, [NotNullWhen(true)] out ObjectTypeDefinition? type) =>
        _types.TryGetValue(key, out type);

    public ObjectTypeDefinition Get(string key) =>
        TryGet(key, out var type) ? type : throw new KeyNotFoundException($"Unknown object type '{key}'.");

    public TypeOwner? OwnerOf(string key) => _owners.GetValueOrDefault(key);

    public IReadOnlyCollection<ObjectTypeDefinition> All => _types.Values;
}
