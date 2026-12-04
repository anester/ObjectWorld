using ObjectWorld.Core.Values;
using static ObjectWorld.Core.Schema.PropertyDefinition;

namespace ObjectWorld.Core.Schema;

public static class TypeKeys
{
    public const string World = "world";
    public const string Desktop = "desktop";
    public const string Panel = "panel";
    public const string Label = "label";
    public const string Button = "button";
    public const string TextBox = "textbox";
    public const string Counter = "counter";
    public const string Note = "note";
    public const string Clock = "clock";
    public const string CheckBox = "checkbox";
}

public static class PropertyKeys
{
    public const string X = "x";
    public const string Y = "y";
    public const string Width = "width";
    public const string Height = "height";
    public const string Text = "text";
    public const string Title = "title";
    public const string FontSize = "fontSize";
    public const string Value = "value";
    public const string IntervalMs = "intervalMs";
    public const string Format = "format";
    public const string Running = "running";
    public const string Checked = "checked";
    public const string Style = "style";
}

public static class SlotNames
{
    public const string Click = "Click";
    public const string Changed = "Changed";
    public const string Tick = "Tick";
}

public static class CheckBoxStyles
{
    public const string CheckBox = "checkbox";
    public const string Switch = "switch";
    public static readonly string[] All = [CheckBox, Switch];
}

public static class BuiltInTypes
{
    private const double MaxCoordinate = 1_000_000;
    private const double MaxSize = 100_000;
    private const int MaxTextLength = 100_000;

    public static TypeRegistry CreateRegistry()
    {
        var registry = new TypeRegistry();
        foreach (var type in Definitions())
            registry.Register(type);
        return registry;
    }

    /// <summary>Category of the built-in controls (panel, label, button, text box, note).</summary>
    public const string ControlsCategory = "Controls";

    /// <summary>Category of the built-in clock and counter.</summary>
    public const string LogicCategory = "Logic";

    public static IEnumerable<ObjectTypeDefinition> Definitions()
    {
        yield return new(TypeKeys.World, "World", isVisual: false, isUserCreatable: false, ContainmentKind.WorldRoot,
            [Text(PropertyKeys.Title, "Untitled world", 200)]);

        yield return new(TypeKeys.Desktop, "Desktop", isVisual: true, isUserCreatable: false, ContainmentKind.Visual,
            [Size(PropertyKeys.Width, 1600), Size(PropertyKeys.Height, 1000)]);

        yield return new(TypeKeys.Panel, "Panel", isVisual: true, isUserCreatable: true, ContainmentKind.Visual,
            [.. Geometry(300, 200), Text(PropertyKeys.Title, "Panel", 200)]) { Category = ControlsCategory, Icon = "Square" };

        yield return new(TypeKeys.Label, "Label", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(120, 24), Text(PropertyKeys.Text, "Label"), new(PropertyKeys.FontSize, ValueKind.Double, WorldValue.Of(14.0), validator: Range(1, 200))]) { Category = ControlsCategory, Icon = "TextT" };

        yield return new(TypeKeys.Button, "Button", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(100, 32), Text(PropertyKeys.Text, "Button")],
            [SlotNames.Click]) { Category = ControlsCategory, Icon = "Button" };

        yield return new(TypeKeys.TextBox, "Text box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(200, 32), Text(PropertyKeys.Text, "")],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "TextField" };

        yield return new(TypeKeys.Note, "Note", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(200, 150), Text(PropertyKeys.Text, "")]) { Category = ControlsCategory, Icon = "Note" };

        yield return new(TypeKeys.CheckBox, "Check box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 28),
                Text(PropertyKeys.Text, "Check box", 1000),
                new(PropertyKeys.Checked, ValueKind.Bool, WorldValue.Of(false)),
                new(PropertyKeys.Style, ValueKind.String, WorldValue.Of(CheckBoxStyles.CheckBox), validator: OneOf(CheckBoxStyles.All))
                {
                    Description = "checkbox (a box with a tick) or switch (a sliding on/off toggle).",
                },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "CheckboxChecked" };

        yield return new(TypeKeys.Clock, "Clock", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 32),
                new(PropertyKeys.IntervalMs, ValueKind.Int, WorldValue.Of(1000L), validator: Range(100, 3_600_000)),
                Text(PropertyKeys.Format, "HH:mm:ss", 100),
                new(PropertyKeys.Running, ValueKind.Bool, WorldValue.Of(true)),
            ],
            [SlotNames.Tick]) { Category = LogicCategory, Icon = "Clock" };

        yield return new(TypeKeys.Counter, "Counter", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [new(PropertyKeys.Value, ValueKind.Int, WorldValue.Of(0L))]) { Category = LogicCategory, Icon = "NumberSymbol" };
    }

    /// <summary>The geometry every visual type must declare (x, y, width, height), with the built-in validation.</summary>
    public static PropertyDefinition[] GeometryProperties(double defaultWidth, double defaultHeight) => Geometry(defaultWidth, defaultHeight);

    /// <summary>True when a type declares the geometry the canvas needs to place and resize it.</summary>
    public static bool HasGeometry(ObjectTypeDefinition type) =>
        new[] { PropertyKeys.X, PropertyKeys.Y, PropertyKeys.Width, PropertyKeys.Height }
            .All(k => type.Properties.TryGetValue(k, out var p) && p.Kind == ValueKind.Double);

    private static PropertyDefinition[] Geometry(double width, double height) =>
    [
        new(PropertyKeys.X, ValueKind.Double, WorldValue.Of(0.0), validator: Range(-MaxCoordinate, MaxCoordinate)),
        new(PropertyKeys.Y, ValueKind.Double, WorldValue.Of(0.0), validator: Range(-MaxCoordinate, MaxCoordinate)),
        Size(PropertyKeys.Width, width),
        Size(PropertyKeys.Height, height),
    ];

    private static PropertyDefinition Size(string name, double value) =>
        new(name, ValueKind.Double, WorldValue.Of(value), validator: Range(0, MaxSize));

    private static PropertyDefinition Text(string name, string value, int maxLength = MaxTextLength) =>
        new(name, ValueKind.String, WorldValue.Of(value), validator: MaxLength(maxLength));
}
