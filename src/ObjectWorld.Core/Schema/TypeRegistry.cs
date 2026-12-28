using System.Diagnostics.CodeAnalysis;

namespace ObjectWorld.Core.Schema;

/// <summary>Which extension provides a type, recorded in saved worlds as a requirement.</summary>
public sealed record TypeOwner(string ExtensionId, string Version);

/// <summary>
/// Reads one value for a binding hole <c>{prefix:Object!rest}</c> (Spec 40.3): the object as it is now, and the text after the <c>!</c>.
/// An error in the text should come back as a value (such as <c>#REF!</c>), not an exception, so the binding recovers when it is fixed.
/// </summary>
public delegate Values.WorldValue BindingSourceReader(Runtime.ObjectSnapshot target, string rest);

/// <summary>What a world knows of a file type (Spec 41 §6).</summary>
/// <param name="Owner">The extension providing it; null for a built-in type.</param>
public sealed record FileTypeInfo(string Id, string Name, TypeOwner? Owner);

public sealed class TypeRegistry
{
    private readonly Dictionary<string, FileTypeInfo> _fileTypes = new(StringComparer.Ordinal);

    /// <summary>Adds a file type; also one whose extension is missing, from a saved world. The first one with an ID stays.</summary>
    public void RegisterFileType(string id, string name, TypeOwner? owner) => _fileTypes.TryAdd(id, new FileTypeInfo(id, name, owner));

    /// <summary>The file type ID a file name means; none until the host sets it.</summary>
    public Func<string, string?>? TypeOfFileName { get; set; }

    public FileTypeInfo? FileType(string? id) => id is null ? null : _fileTypes.GetValueOrDefault(id);

    private readonly Dictionary<string, BindingSourceReader> _bindingSources = new(StringComparer.Ordinal);

    /// <summary>Adds a binding source, read-only like <c>{doc:…}</c>: <c>{sheet:Budget!Sheet1!B2}</c>. The prefix is lower case letters and digits and can't be <c>state</c> or <c>doc</c>.</summary>
    public void RegisterBindingSource(string prefix, BindingSourceReader reader)
    {
        if (!Runtime.BindingTemplate.IsSourcePrefix(prefix))
            throw new ArgumentException($"'{prefix}' can't be a binding source prefix.", nameof(prefix));
        if (!_bindingSources.TryAdd(prefix, reader))
            throw new InvalidOperationException($"Binding source '{prefix}' is already registered.");
    }

    public BindingSourceReader? BindingSource(string prefix) => _bindingSources.GetValueOrDefault(prefix);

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
