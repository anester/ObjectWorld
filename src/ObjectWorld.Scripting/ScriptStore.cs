using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>
/// <c>App.Store</c> (Spec 14 §4): a small set of named values that survives closing the app and the
/// world. One store per app, shared by its instances; the world's own scripts get one of their own.
/// Values are text, numbers, true/false, lists and records, at most 1 MB in all.
/// </summary>
public sealed class ScriptStore
{
    /// <summary>The most a store holds, counting keys and values.</summary>
    public const int MaxBytes = 1024 * 1024;

    private readonly IBusStore _store;
    private readonly string _scope;

    public ScriptStore(IBusStore store, string scope)
    {
        _store = store;
        _scope = scope;
    }

    /// <summary>The store's scope for an app: its object ID, so renaming never loses data.</summary>
    public static string AppScope(ObjectId app) => "app:" + app;

    public const string WorldScope = "world";

    /// <summary>The saved value, or a null value when nothing is saved (check <see cref="Has"/>).</summary>
    public BusData this[string key]
    {
        get => _store.GetValue(_scope, Key(key)) is { } json ? new BusData(BusValues.FromJson(json)) : new BusData(WorldValue.Null);
        set => Set(key, value);
    }

    public bool Has(string key) => _store.GetValue(_scope, Key(key)) is not null;

    /// <summary>The saved value as <typeparamref name="T"/>, or <paramref name="fallback"/> when nothing is saved.</summary>
    public T Get<T>(string key, T fallback) =>
        _store.GetValue(_scope, Key(key)) is { } json ? JsonSerializer.Deserialize<T>(json) ?? fallback : fallback;

    /// <summary>Saves a copy of <paramref name="value"/>. Handles and objects can't be stored.</summary>
    public void Set(string key, object? value)
    {
        key = Key(key);
        var json = BusValues.ToJson(BusValues.From(value));
        var old = _store.GetValue(_scope, key);
        var size = _store.ValueSize(_scope) - (old is null ? 0 : key.Length + old.Length) + key.Length + json.Length;
        if (size > MaxBytes)
            throw new WorldException($"A store can hold at most {MaxBytes / (1024 * 1024)} MB; saving '{key}' would pass that.");
        _store.SetValue(_scope, key, json);
    }

    public bool Remove(string key) => _store.RemoveValue(_scope, Key(key));

    public IReadOnlyList<string> Keys => _store.Keys(_scope);

    private static string Key(string key) =>
        string.IsNullOrEmpty(key) ? throw new ArgumentException("A store key can't be empty.") : key;
}
