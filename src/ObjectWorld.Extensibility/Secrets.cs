using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensibility;

/// <summary>
/// Named secrets (connection strings, API keys) stored per user outside world files. World objects
/// store only a secret's <em>name</em>; runtimes resolve the value when they need it
/// (extensibility spec §7.4). Values must never be logged, displayed or written to a world.
/// </summary>
public interface ISecretStore
{
    IReadOnlyList<string> Names { get; }

    bool TryGet(string name, [NotNullWhen(true)] out string? value);

    /// <exception cref="ArgumentException">The name is invalid.</exception>
    void Set(string name, string value);

    bool Remove(string name);

    /// <summary>Raised after a secret is added, changed or removed.</summary>
    event Action? Changed;
}

public static partial class SecretNames
{
    public const int MaxLength = 100;

    /// <summary>Letters, digits, '.', '_' and '-'; must start with a letter or digit.</summary>
    public static bool IsValid(string? name) => name is { Length: > 0 and <= MaxLength } && Pattern().IsMatch(name);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex Pattern();
}

public static class SecretStoreExtensions
{
    /// <summary>Resolves a secret or throws an explanation suitable for showing the user (it never contains the value).</summary>
    public static string GetRequired(this ISecretStore store, string? name, string usedFor)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException($"No secret is selected for {usedFor}. Choose one in the inspector.");
        return store.TryGet(name, out var value)
            ? value
            : throw new InvalidOperationException($"Secret '{name}' (used for {usedFor}) is not set on this computer. Add it under Tools → Secrets.");
    }
}
