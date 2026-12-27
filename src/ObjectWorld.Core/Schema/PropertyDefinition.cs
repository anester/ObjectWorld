using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Schema;

/// <summary>What a String property's path points at, for the inspector's Browse… button.</summary>
public enum PathHint
{
    None,
    File,
    Folder,
}

/// <summary>Schema for one built-in property: its kind, default and validation rule.</summary>
public sealed class PropertyDefinition
{
    private readonly Func<WorldValue, string?>? _validator;

    /// <param name="persisted">
    /// False for runtime-only state (e.g. a last-run status): not saved, reset to the default on load,
    /// and changing it does not mark the world as having unsaved changes.
    /// </param>
    public PropertyDefinition(
        string name,
        ValueKind kind,
        WorldValue defaultValue,
        bool allowNull = false,
        Func<WorldValue, string?>? validator = null,
        bool persisted = true)
    {
        Name = name;
        Kind = kind;
        AllowNull = allowNull;
        Persisted = persisted;
        _validator = validator;

        var error = Validate(defaultValue, out var coerced);
        if (error is not null)
            throw new ArgumentException($"Default for property '{name}' is invalid: {error}", nameof(defaultValue));
        DefaultValue = coerced;
    }

    public string Name { get; }
    public ValueKind Kind { get; }
    public WorldValue DefaultValue { get; }
    public bool AllowNull { get; }
    public bool Persisted { get; }

    /// <summary>Help text shown in the inspector.</summary>
    public string? Description { get; init; }

    /// <summary>The inspector's label; by default derived from <see cref="Name"/> (see <see cref="Label"/>).</summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// The inspector section this property appears in, e.g. "Data". By default the inspector decides:
    /// geometry goes to Layout, runtime-only state to Status, everything else to Content.
    /// </summary>
    public string? Section { get; init; }

    /// <summary><see cref="DisplayName"/>, or a readable form of the key: <c>connectionString</c> → "Connection string".</summary>
    public string Label => DisplayName ?? Humanize(Name);

    private static readonly Dictionary<string, string> KnownWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["id"] = "ID", ["url"] = "URL", ["sql"] = "SQL", ["json"] = "JSON", ["http"] = "HTTP", ["ttl"] = "TTL",
        ["ms"] = "(ms)", ["sec"] = "(s)",
    };

    /// <summary>Splits a camelCase key into words, capitalizes the first and spells known abbreviations properly.</summary>
    public static string Humanize(string key)
    {
        var words = new List<string>();
        var start = 0;
        for (var i = 1; i <= key.Length; i++)
        {
            if (i == key.Length || (char.IsUpper(key[i]) && !char.IsUpper(key[i - 1])) || key[i] is '_' or '-' or '.')
            {
                var word = key[start..i].Trim('_', '-', '.');
                if (word.Length > 0)
                    words.Add(word);
                start = i;
            }
        }
        for (var w = 0; w < words.Count; w++)
        {
            words[w] = KnownWords.TryGetValue(words[w], out var known) ? known
                : w == 0 ? char.ToUpperInvariant(words[w][0]) + words[w][1..].ToLowerInvariant()
                : words[w].ToLowerInvariant();
        }
        return words.Count == 0 ? key : string.Join(' ', words);
    }

    /// <summary>
    /// The value is the <em>name</em> of a secret in the user's secret store, never the secret itself.
    /// Must be a String property. The inspector shows a picker of secret names.
    /// </summary>
    public bool Secret
    {
        get => _secret;
        init => _secret = value && Kind == ValueKind.String
            ? true
            : value ? throw new ArgumentException($"Secret property '{Name}' must be a String.") : false;
    }

    private readonly bool _secret;

    /// <summary>Long text such as SQL or a request body: the inspector shows a multi-line editor. String only.</summary>
    public bool Multiline
    {
        get => _multiline;
        init => _multiline = value && Kind == ValueKind.String
            ? true
            : value ? throw new ArgumentException($"Multiline property '{Name}' must be a String.") : false;
    }

    private readonly bool _multiline;

    /// <summary>
    /// A path to a file or folder on this machine: the inspector offers a Browse… button. String only.
    /// </summary>
    public PathHint PathHint
    {
        get => _pathHint;
        init => _pathHint = value == PathHint.None || Kind == ValueKind.String
            ? value
            : throw new ArgumentException($"Path property '{Name}' must be a String.");
    }

    private readonly PathHint _pathHint;

    /// <summary>
    /// For <see cref="PathHint.File"/>: the file dialog's filter as name|patterns pairs, e.g.
    /// <c>Images|*.png;*.jpg</c> or <c>CSV|*.csv|JSON|*.json</c>.
    /// </summary>
    public string? FileFilter { get; init; }

    /// <summary>
    /// Holds one of the world's files as a reference (<see cref="Files.FileReference"/>), or "" for none; String only. The
    /// inspector shows the file's path with a Choose… button. A reference to a missing file is kept.
    /// </summary>
    public bool WorldFile
    {
        get => _worldFile;
        init => _worldFile = value && Kind == ValueKind.String
            ? true
            : value ? throw new ArgumentException($"World file property '{Name}' must be a String.") : false;
    }

    private readonly bool _worldFile;

    /// <summary>For <see cref="WorldFile"/>: the file type IDs that can be chosen; empty for any.</summary>
    public IReadOnlyList<string> WorldFileTypes { get; init; } = [];

    /// <summary>
    /// Validates a candidate value, coercing Int to Double where the schema expects Double and date-times to UTC.
    /// Returns an error message, or null when the value is acceptable.
    /// </summary>
    public string? Validate(WorldValue value, out WorldValue coerced)
    {
        coerced = value;
        if (value.IsNull)
            return AllowNull ? null : $"'{Name}' does not accept null.";

        if (Kind == ValueKind.Double && value is IntValue i)
            coerced = WorldValue.Of((double)i.Value);
        else if (value is DateTimeValue t && t.Value.Offset != TimeSpan.Zero)
            coerced = WorldValue.Of(t.Value.ToUniversalTime()); // every stored date-time is UTC
        else if (value.Kind != Kind)
            return $"'{Name}' expects a {Kind} value but got {value.Kind}.";

        if (WorldFile && coerced.AsString() is { Length: > 0 } text && !Files.FileReference.TryParse(text, out _))
            return $"'{Name}' expects a file of the world.";

        return _validator?.Invoke(coerced);
    }

    /// <summary>
    /// The rule of a validator made by <see cref="Range"/>, <see cref="OneOf"/> or <see cref="MaxLength"/>
    /// in words, e.g. "one of: none, fit", for the help reference. Null for any other validator.
    /// </summary>
    public string? Rule => _validator is not null && Rules.TryGetValue(_validator, out var rule) ? rule : null;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Func<WorldValue, string?>, string> Rules = [];

    private static Func<WorldValue, string?> Described(Func<WorldValue, string?> validator, string rule)
    {
        Rules.AddOrUpdate(validator, rule);
        return validator;
    }

    public static Func<WorldValue, string?> Range(double min, double max) =>
        Described(v => v.AsDouble() is var d && (d < min || d > max) ? $"must be between {min} and {max}." : null, $"{min} to {max}");

    /// <summary>The value must be one of <paramref name="allowed"/> (case-insensitive), e.g. a style or mode.</summary>
    public static Func<WorldValue, string?> OneOf(params string[] allowed) =>
        Described(v => allowed.Contains(v.AsString(), StringComparer.OrdinalIgnoreCase) ? null : $"use one of: {string.Join(", ", allowed)}.", $"one of: {string.Join(", ", allowed)}");

    public static Func<WorldValue, string?> MaxLength(int max) =>
        Described(v => v.AsString().Length > max ? $"must be at most {max} characters." : null, $"at most {max} characters");
}
