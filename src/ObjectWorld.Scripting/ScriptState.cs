using System.Collections;
using System.Reflection;
using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>
/// The <c>State</c> global (Spec 29): values that survive closing the world. Each object's scripts get their
/// own keys; <see cref="Shared"/> is one space for the whole world. <see cref="Table"/> gives tables.
/// Only trusted worlds may use it, apps' scripts have none of it (the island rule: state doesn't cross), and
/// secrets are refused.
/// </summary>
public sealed class ScriptState
{
    /// <summary>The scope name of the world-wide space.</summary>
    public const string SharedScope = "shared";

    private readonly IWorldState? _state;
    private readonly string _scope;
    private readonly Func<bool> _trusted;
    private readonly Func<string, bool>? _isSecret;

    internal ScriptState(IWorldState? state, string scope, Func<bool> trusted, Func<string, bool>? isSecret = null)
    {
        _state = state;
        _scope = scope;
        _trusted = trusted;
        _isSecret = isSecret;
    }

    /// <summary>State in a place that has none, such as an app: every call says so.</summary>
    public static readonly ScriptState None = new(null, "", () => false);

    /// <summary>The scope of an object's own keys: its ID, so renaming never loses data.</summary>
    public static string ObjectScope(ObjectId id) => "obj:" + id;

    /// <summary>The scope of the workspace's own keys.</summary>
    public const string WorkspaceScope = "workspace";

    private IWorldState Open()
    {
        if (_state is null)
            throw new InvalidOperationException("State is available to the open world's scripts, not to apps (an app's own storage is App.Store).");
        if (!_trusted())
            throw new InvalidOperationException("State is only available to scripts in a trusted world.");
        return _state;
    }

    /// <summary>The world-wide space, where every object reads and writes the same keys.</summary>
    public ScriptState Shared => new(_state, SharedScope, _trusted, _isSecret);

    /// <summary>The saved value, or a null value when nothing is saved (check <see cref="Has"/>).</summary>
    public BusData this[string key]
    {
        get => Open().GetValue(_scope, Key(key)) is { } json ? new BusData(BusValues.FromJson(json)) : new BusData(WorldValue.Null);
        set => Set(key, value);
    }

    public bool Has(string key) => Open().GetValue(_scope, Key(key)) is not null;

    /// <summary>The saved value as <typeparamref name="T"/>, or <paramref name="fallback"/> when nothing is saved.</summary>
    public T Get<T>(string key, T fallback) =>
        Open().GetValue(_scope, Key(key)) is { } json ? JsonSerializer.Deserialize<T>(json) ?? fallback : fallback;

    /// <summary>Saves a copy of <paramref name="value"/>: text, numbers, true/false, lists and records. Handles and secrets are refused.</summary>
    public void Set(string key, object? value)
    {
        var state = Open();
        key = Key(key);
        var world = BusValues.From(value);
        if (_isSecret is not null && ContainsSecret(world))
            throw new WorldException("A secret can't be kept in state. Read it from Secrets when you need it.");
        state.SetValue(_scope, key, BusValues.ToJson(world));
    }

    public bool Remove(string key) => Open().RemoveValue(_scope, Key(key));

    /// <summary>The keys that start with <paramref name="prefix"/>.</summary>
    public IReadOnlyList<string> Keys(string prefix = "") => Open().Keys(_scope, prefix ?? "");

    /// <summary>One of the world's tables, made on the first insert: <c>State.Table("orders").Insert(new { customer = "Ann", total = 12.5 })</c>.</summary>
    public StateTable Table(string name)
    {
        var state = Open();
        Hosting.CheckName(name);
        return new StateTable(state, name, this);
    }

    private static string Key(string key) =>
        string.IsNullOrEmpty(key) ? throw new ArgumentException("A state key can't be empty.") : key;

    private bool ContainsSecret(WorldValue value) => value switch
    {
        StringValue s => s.Value.Length > 0 && _isSecret!(s.Value),
        ListValue l => l.Items.Any(ContainsSecret),
        MapValue m => m.Entries.Values.Any(ContainsSecret),
        _ => false,
    };

    internal bool IsSecret(string text) => _isSecret?.Invoke(text) == true;

    internal void CheckOpen() => Open();

    /// <summary>Plain-identifier check shared with the store, which repeats it.</summary>
    private static class Hosting
    {
        public static void CheckName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 64 || !(char.IsAsciiLetter(name[0]) || name[0] == '_') || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                throw new WorldException($"A table name must be letters, digits and underscores, starting with a letter or underscore, at most 64 long: '{name}'.");
        }
    }
}

/// <summary>A table in the world's state (Spec 29 §3). Rows are records; the columns come from the fields seen so far.</summary>
public sealed class StateTable
{
    private readonly IWorldState _state;
    private readonly ScriptState _owner;

    internal StateTable(IWorldState state, string name, ScriptState owner)
    {
        _state = state;
        Name = name;
        _owner = owner;
    }

    public string Name { get; }

    /// <summary>Adds a row (text, numbers, true/false or null in each field) and returns its <c>id</c>.</summary>
    public long Insert(object row)
    {
        _owner.CheckOpen();
        var fields = Fields(row);
        Check(fields);
        return _state.Insert(Name, fields);
    }

    /// <summary>Sets the fields of every row whose fields equal <paramref name="where"/>; returns how many changed.</summary>
    public int Update(object where, object values)
    {
        _owner.CheckOpen();
        var set = Fields(values);
        Check(set);
        return _state.Update(Name, Fields(where), set);
    }

    /// <summary>Removes every row whose fields equal <paramref name="where"/>; returns how many.</summary>
    public int Delete(object where)
    {
        _owner.CheckOpen();
        return _state.Delete(Name, Fields(where));
    }

    /// <summary>
    /// Rows, optionally filtered and ordered: <c>Query("where total &gt; @min order by total desc limit 10", new { min = 5 })</c>.
    /// The clause may only use where, order by, limit and the named parameters.
    /// </summary>
    public IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string clause = "", object? parameters = null)
    {
        _owner.CheckOpen();
        return _state.Query(Name, clause ?? "", parameters is null ? new Dictionary<string, object?>() : Fields(parameters));
    }

    public long Count()
    {
        _owner.CheckOpen();
        return _state.Count(Name);
    }

    private void Check(Dictionary<string, object?> fields)
    {
        foreach (var value in fields.Values)
        {
            if (value is string s && _owner.IsSecret(s))
                throw new WorldException("A secret can't be kept in state. Read it from Secrets when you need it.");
        }
    }

    /// <summary>A record's fields: a dictionary, or the public properties of any other object (an anonymous one, say).</summary>
    internal static Dictionary<string, object?> Fields(object? record)
    {
        switch (record)
        {
            case null:
                return [];
            case IDictionary<string, object?> map:
                return new Dictionary<string, object?>(map);
            case IReadOnlyDictionary<string, object?> readOnly:
                return readOnly.ToDictionary(p => p.Key, p => p.Value);
            case IDictionary dictionary:
                return dictionary.Keys.Cast<object>().ToDictionary(k => k.ToString()!, k => dictionary[k]);
            default:
                return record.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0)
                    .ToDictionary(p => p.Name, p => p.GetValue(record));
        }
    }
}
