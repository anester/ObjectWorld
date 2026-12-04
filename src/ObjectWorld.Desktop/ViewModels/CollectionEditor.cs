using System.Collections.ObjectModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// Edit buffer for a List or Map property: one <see cref="CollectionEntry"/> per item, each with its own
/// value kind so e.g. a SQL parameter can be a number rather than text. Changes apply together with
/// <see cref="PropertyRow.CommitValue"/>; nested lists, maps and references are kept but not editable.
/// </summary>
public sealed class CollectionEditor : ObservableObject
{
    private WorldValue _value;
    private bool _loaded;

    public CollectionEditor(bool isMap)
    {
        IsMap = isMap;
        _value = isMap ? WorldValue.Map([]) : WorldValue.List();
        Entries.CollectionChanged += (_, e) =>
        {
            foreach (CollectionEntry entry in e.NewItems ?? Array.Empty<CollectionEntry>())
                entry.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsDirty));
            OnPropertyChanged(nameof(IsDirty));
        };
    }

    public bool IsMap { get; }
    public ObservableCollection<CollectionEntry> Entries { get; } = [];

    /// <summary>True while the entries differ from the property's value (or cannot be parsed).</summary>
    public bool IsDirty => TryBuild(out var built) is not null || !built.Equals(_value);

    internal void Refresh(WorldValue value)
    {
        var wasDirty = _loaded && IsDirty;
        _value = value;
        _loaded = true;
        if (!wasDirty)
            Load();
        OnPropertyChanged(nameof(IsDirty));
    }

    public CollectionEntry Add()
    {
        var entry = new CollectionEntry(IsMap ? NextKey() : null, CollectionEntryKind.Text, "");
        Entries.Add(entry);
        return entry;
    }

    public void Remove(CollectionEntry entry) => Entries.Remove(entry);

    /// <summary>Discards edits and shows the property's value.</summary>
    public void Revert() => Load();

    /// <summary>Builds the new value, or returns an error naming the entry at fault.</summary>
    public string? TryBuild(out WorldValue value)
    {
        value = WorldValue.Null;
        var items = new List<WorldValue>(Entries.Count);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            var label = IsMap ? $"'{entry.Key}'" : $"item {i + 1}";
            if (IsMap)
            {
                if (string.IsNullOrWhiteSpace(entry.Key))
                    return $"Entry {i + 1} needs a name.";
                if (!keys.Add(entry.Key))
                    return $"Name '{entry.Key}' is used twice.";
            }
            if (entry.TryGetValue(out var item) is { } error)
                return $"{label}: {error}";
            items.Add(item);
        }

        try
        {
            value = IsMap
                ? WorldValue.Map(Entries.Select((e, i) => new KeyValuePair<string, WorldValue>(e.Key!, items[i])))
                : WorldValue.List(items);
            return null;
        }
        catch (WorldValueException ex)
        {
            return ex.Message;
        }
    }

    private void Load()
    {
        Entries.Clear();
        switch (_value)
        {
            case MapValue map:
                foreach (var (key, item) in map.Entries)
                    Entries.Add(CollectionEntry.From(key, item));
                break;
            case ListValue list:
                foreach (var item in list.Items)
                    Entries.Add(CollectionEntry.From(null, item));
                break;
        }
    }

    private string NextKey()
    {
        for (var n = 1; ; n++)
        {
            var key = n == 1 ? "name" : $"name{n}";
            if (!Entries.Any(e => e.Key == key))
                return key;
        }
    }
}

public enum CollectionEntryKind
{
    Text,
    Integer,
    Number,
    Boolean,
    DateTime,
    Null,

    /// <summary>A nested list, map or reference: shown, kept on apply, not editable here.</summary>
    Other,
}

public sealed class CollectionEntry : ObservableObject
{
    private string? _key;
    private CollectionEntryKind _kind;
    private string _text;

    private CollectionEntry(string? key, CollectionEntryKind kind, string text, WorldValue? kept)
    {
        _key = key;
        _kind = kind;
        _text = text;
        Kept = kept;
    }

    public CollectionEntry(string? key, CollectionEntryKind kind, string text)
        : this(key, kind is CollectionEntryKind.Other ? throw new ArgumentException("Use From for nested values.", nameof(kind)) : kind, text, null)
    {
    }

    /// <summary>The kinds a user can pick for an entry.</summary>
    public static IReadOnlyList<CollectionEntryKind> EditableKinds { get; } =
        [CollectionEntryKind.Text, CollectionEntryKind.Integer, CollectionEntryKind.Number, CollectionEntryKind.Boolean, CollectionEntryKind.DateTime, CollectionEntryKind.Null];

    /// <summary>The original value of an <see cref="CollectionEntryKind.Other"/> entry.</summary>
    public WorldValue? Kept { get; }

    public bool IsEditable => _kind != CollectionEntryKind.Other;

    public string? Key
    {
        get => _key;
        set => SetField(ref _key, value);
    }

    public CollectionEntryKind Kind
    {
        get => _kind;
        set
        {
            if (value == CollectionEntryKind.Other || !IsEditable)
                return;
            SetField(ref _kind, value);
        }
    }

    public string Text
    {
        get => _text;
        set => SetField(ref _text, value ?? "");
    }

    internal static CollectionEntry From(string? key, WorldValue value) => value switch
    {
        StringValue s => new(key, CollectionEntryKind.Text, s.Value, null),
        IntValue => new(key, CollectionEntryKind.Integer, ValueText.Format(value), null),
        DoubleValue => new(key, CollectionEntryKind.Number, ValueText.Format(value), null),
        BoolValue => new(key, CollectionEntryKind.Boolean, ValueText.Format(value), null),
        DateTimeValue => new(key, CollectionEntryKind.DateTime, ValueText.Format(value), null),
        NullValue => new(key, CollectionEntryKind.Null, "", null),
        _ => new(key, CollectionEntryKind.Other, value.ToString() ?? "", value),
    };

    /// <returns>An error message, or null when the entry's text parses as its kind.</returns>
    public string? TryGetValue(out WorldValue value)
    {
        value = WorldValue.Null;
        switch (_kind)
        {
            case CollectionEntryKind.Null:
                return null;
            case CollectionEntryKind.Other:
                value = Kept!;
                return null;
            default:
                return ValueText.TryParse(_text, _kind switch
                {
                    CollectionEntryKind.Integer => ValueKind.Int,
                    CollectionEntryKind.Number => ValueKind.Double,
                    CollectionEntryKind.Boolean => ValueKind.Bool,
                    CollectionEntryKind.DateTime => ValueKind.DateTime,
                    _ => ValueKind.String,
                }, out value);
        }
    }
}
