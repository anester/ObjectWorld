using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>Secrets kept only in memory: for tests and for sessions with no persistent store.</summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _values = new(StringComparer.Ordinal);

    public event Action? Changed;

    public IReadOnlyList<string> Names => [.. _values.Keys.Order(StringComparer.Ordinal)];

    public bool TryGet(string name, [NotNullWhen(true)] out string? value) => _values.TryGetValue(name, out value);

    public void Set(string name, string value)
    {
        if (!SecretNames.IsValid(name))
            throw new ArgumentException("Invalid secret name.", nameof(name));
        _values[name] = value;
        Changed?.Invoke();
    }

    public bool Remove(string name)
    {
        var removed = _values.TryRemove(name, out _);
        if (removed)
            Changed?.Invoke();
        return removed;
    }

    /// <summary>Redactor over this store's values.</summary>
    public SecretRedactor CreateRedactor()
    {
        var redactor = new SecretRedactor(() => _values.Values);
        Changed += redactor.Refresh;
        return redactor;
    }
}
