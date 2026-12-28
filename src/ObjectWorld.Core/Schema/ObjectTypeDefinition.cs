using System.Collections.Immutable;

namespace ObjectWorld.Core.Schema;

/// <summary>What kinds of children an object type may contain.</summary>
public enum ContainmentKind
{
    None,

    /// <summary>The world root: holds the desktop and nonvisual objects.</summary>
    WorldRoot,

    /// <summary>Desktop and panels: hold visual objects.</summary>
    Visual,
}

/// <summary>
/// Describes a supported object type by stable key. CLR type names are never persisted;
/// <see cref="Key"/> is what appears in world documents.
/// </summary>
public sealed class ObjectTypeDefinition
{
    public ObjectTypeDefinition(
        string key,
        string displayName,
        bool isVisual,
        bool isUserCreatable,
        ContainmentKind containment,
        IEnumerable<PropertyDefinition> properties,
        IEnumerable<string>? behaviorSlots = null,
        string? renderKey = null)
    {
        Key = key;
        DisplayName = displayName;
        IsVisual = isVisual;
        IsUserCreatable = isUserCreatable;
        Containment = containment;
        Properties = properties.ToImmutableSortedDictionary(p => p.Name, p => p, StringComparer.Ordinal);
        BehaviorSlots = [.. behaviorSlots ?? []];
        RenderKey = renderKey ?? (isVisual ? key : null);
    }

    public string Key { get; }
    public string DisplayName { get; }
    public bool IsVisual { get; }
    public bool IsUserCreatable { get; }
    public ContainmentKind Containment { get; }
    public ImmutableSortedDictionary<string, PropertyDefinition> Properties { get; }
    public ImmutableArray<string> BehaviorSlots { get; }
    public string? RenderKey { get; }

    public bool IsContainer => Containment != ContainmentKind.None;

    /// <summary>
    /// Version of this type's property schema, recorded per object in world files. Bump it when
    /// properties are renamed or reinterpreted, and supply <see cref="MigrateProperties"/>.
    /// </summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>
    /// Upgrades a loaded object's properties from an older <see cref="SchemaVersion"/>, in place.
    /// Called with the stored version; properties the current schema lacks are then filled with defaults.
    /// </summary>
    public Action<int, IDictionary<string, Values.WorldValue>>? MigrateProperties { get; init; }

    /// <summary>
    /// A rule across properties, applied when properties are set, after each value passed its own
    /// validator. It gets the object's properties with the new values applied and the keys being set.
    /// It returns an error to reject the change, or null to accept it, and may adjust other properties
    /// in place, e.g. clear a dropdown's selection when its items no longer contain it.
    /// </summary>
    public Func<IDictionary<string, Values.WorldValue>, IReadOnlySet<string>, string?>? NormalizeProperties { get; init; }

    /// <summary>
    /// A reference slot that, while set, switches <see cref="NormalizeProperties"/> off: e.g. a dropdown
    /// with a source takes its choices from the data, not from its <c>items</c>.
    /// </summary>
    public string? NormalizeUnlessReference { get; init; }

    /// <summary>
    /// Makes the behavior slot <c>Changed</c> fire when the object's properties change, with this describing what changed
    /// (e.g. a spreadsheet's sheet and range). It gets the object as the engine last saw it (null when unknown) and as it is now;
    /// null means nothing worth reporting. Events are batched, about one per 100 ms.
    /// </summary>
    public Func<Runtime.ObjectSnapshot?, Runtime.ObjectSnapshot, Values.MapValue?>? DescribeChange { get; init; }

    /// <summary>
    /// Set for a type whose objects are links to a file of the world (Spec 41 §10): some of their properties are the file's contents.
    /// </summary>
    public Files.LinkedFileDefinition? LinkedFile
    {
        get => _linkedFile;
        init
        {
            if (value is not null && (value.Keys.Append(Files.LinkedFileDefinition.FileProperty).FirstOrDefault(k => !Properties.ContainsKey(k)) is { } missing
                || (missing = Properties.TryGetValue(Files.LinkedFileDefinition.StatusProperty, out var status) && !status.Persisted ? null : Files.LinkedFileDefinition.StatusProperty) is not null))
                throw new ArgumentException($"Type '{Key}' links to a file, so it needs the property '{missing}' (a status isn't saved).");
            _linkedFile = value;
        }
    }

    private readonly Files.LinkedFileDefinition? _linkedFile;

    /// <summary>One or two sentences on what the type is for, shown in the help reference.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// The explorer tab the type's objects are listed in (Spec 39): <c>data</c>, <c>documents</c>, <c>logic</c> or <c>apps</c>.
    /// Null or unknown means the Other tab, except for built-in types the explorer knows and connection and query types it finds by their ribbon group.
    /// </summary>
    public string? ExplorerTab { get; set; }

    /// <summary>Palette grouping, e.g. "Data" or "Controls". Null for the default group.</summary>
    public string? Category { get; init; }

    /// <summary>
    /// Name of an icon from the shell's set (e.g. "Table", "Database"), shown in the ribbon, explorer and
    /// inspector. When absent or unknown, the shell picks one by the type's group.
    /// </summary>
    public string? Icon { get; init; }

    /// <summary>References this type expects, shown as pickers in the inspector. Names must be unique.</summary>
    public ImmutableArray<ReferenceSlotDefinition> ReferenceSlots
    {
        get => _referenceSlots;
        init
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in value)
            {
                if (string.IsNullOrWhiteSpace(slot.Name))
                    throw new ArgumentException($"Type '{Key}' declares a reference slot without a name.");
                if (!names.Add(slot.Name))
                    throw new ArgumentException($"Type '{Key}' declares reference slot '{slot.Name}' twice.");
            }
            _referenceSlots = value.IsDefault ? [] : value;
        }
    }

    private readonly ImmutableArray<ReferenceSlotDefinition> _referenceSlots = [];

    /// <summary>
    /// The runtime companion is created as soon as the object exists, not only when something first
    /// asks for it: for objects that work on their own, such as watching something (SDK 1.8).
    /// </summary>
    public bool StartsWithWorld { get; init; }

    /// <summary>
    /// A world (or app) holds at most one object of this type (SDK 1.8).
    /// </summary>
    public bool OnePerWorld { get; init; }

    /// <summary>
    /// The window's title names this object (SDK 1.8): its <c>title</c> property, else its
    /// <c>context</c> or name, with a band in its <c>color</c> property under the toolbar.
    /// </summary>
    public bool NamesWindow { get; init; }

    /// <summary>
    /// Free-form roles other types can look for in <see cref="ReferenceSlotDefinition.TargetCapability"/>,
    /// e.g. <c>data-source</c> for anything a grid can show.
    /// </summary>
    public ImmutableArray<string> Capabilities
    {
        get => _capabilities;
        init => _capabilities = value.IsDefault ? [] : value;
    }

    private readonly ImmutableArray<string> _capabilities = [];

    public ReferenceSlotDefinition? FindReferenceSlot(string name) =>
        _referenceSlots.FirstOrDefault(s => s.Name == name);

    /// <summary>
    /// True for a stand-in created on load for a type key this build does not know. Its data is
    /// preserved and saved back unchanged, but it has no schema: properties cannot be edited and no
    /// behaviors run.
    /// </summary>
    public bool IsPlaceholder { get; private init; }

    public static ObjectTypeDefinition Placeholder(string key, bool isVisual) =>
        new(key, $"{key} (unknown type)", isVisual, isUserCreatable: false, ContainmentKind.None, [])
        {
            IsPlaceholder = true,
        };

    public bool HasSlot(string slot) => BehaviorSlots.Contains(slot);

    public bool Accepts(ObjectTypeDefinition child) => child.IsUserCreatable && Containment switch
    {
        ContainmentKind.WorldRoot => !child.IsVisual,
        ContainmentKind.Visual => child.IsVisual,
        _ => false,
    };

    public override string ToString() => Key;
}
