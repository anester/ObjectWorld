using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>
/// Secrets encrypted with Windows DPAPI for the current user, in one JSON file of name → ciphertext.
/// Only the same Windows user on the same machine can decrypt them. Names are stored in clear so
/// they can be listed; values are never written unencrypted.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    // Ties ciphertext to this application, so other DPAPI users of the same account can't
    // accidentally decrypt it. This is not a security boundary against code running as the user.
    private static readonly byte[] Entropy = "ObjectWorld.Secrets.v1"u8.ToArray();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly Lock _lock = new();
    private readonly SortedDictionary<string, string> _cipher = new(StringComparer.Ordinal);

    public DpapiSecretStore(string path)
    {
        _path = path;
        if (File.Exists(path))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path)) ?? [];
                foreach (var (name, value) in stored.Where(e => SecretNames.IsValid(e.Key)))
                    _cipher[name] = value;
            }
            catch (JsonException ex)
            {
                LoadError = $"Could not read {path}: {ex.Message}";
            }
        }
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObjectWorld", "secrets", "secrets.json");

    public string? LoadError { get; }

    public event Action? Changed;

    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_lock)
                return [.. _cipher.Keys];
        }
    }

    public bool TryGet(string name, [NotNullWhen(true)] out string? value)
    {
        value = null;
        string? cipher;
        lock (_lock)
        {
            if (!_cipher.TryGetValue(name, out cipher))
                return false;
        }
        try
        {
            value = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), Entropy, DataProtectionScope.CurrentUser));
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Wrong user/machine, or a damaged entry: treat as not set rather than failing loudly.
            return false;
        }
    }

    public void Set(string name, string value)
    {
        if (!SecretNames.IsValid(name))
            throw new ArgumentException($"Secret names use letters, digits, '.', '_' and '-' (up to {SecretNames.MaxLength} characters).", nameof(name));
        ArgumentNullException.ThrowIfNull(value);
        var cipher = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.CurrentUser));
        lock (_lock)
        {
            _cipher[name] = cipher;
            Save();
        }
        Changed?.Invoke();
    }

    public bool Remove(string name)
    {
        lock (_lock)
        {
            if (!_cipher.Remove(name))
                return false;
            Save();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Decrypted values, for masking them out of logs and output. Host use only.</summary>
    internal IReadOnlyList<string> RevealAllForRedaction() =>
        [.. Names.Select(n => TryGet(n, out var v) ? v : null).OfType<string>()];

    private void Save()
    {
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(_cipher, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }
}

/// <summary>
/// Replaces known secret values with a mask in any text bound for logs or output. Values shorter than
/// <see cref="MinimumLength"/> are not masked, since short strings would mangle ordinary text.
/// </summary>
public sealed class SecretRedactor
{
    public const int MinimumLength = 4;
    public const string Mask = "••••••";

    private readonly Func<IEnumerable<string>> _values;
    private volatile string[] _cache = [];

    public SecretRedactor(Func<IEnumerable<string>> values, Action<Action>? subscribeToChanges = null)
    {
        _values = values;
        Refresh();
        subscribeToChanges?.Invoke(Refresh);
    }

    [SupportedOSPlatform("windows")]
    public static SecretRedactor For(DpapiSecretStore store)
    {
        var redactor = new SecretRedactor(store.RevealAllForRedaction);
        store.Changed += redactor.Refresh;
        return redactor;
    }

    public void Refresh() =>
        _cache = [.. _values().Where(v => v.Length >= MinimumLength).Distinct().OrderByDescending(v => v.Length)];

    public string Redact(string text)
    {
        foreach (var value in _cache)
        {
            if (text.Contains(value, StringComparison.Ordinal))
                text = text.Replace(value, Mask, StringComparison.Ordinal);
        }
        return text;
    }
}
