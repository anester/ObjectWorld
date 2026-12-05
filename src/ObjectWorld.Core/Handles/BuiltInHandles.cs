using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>Base for objects placed on the desktop or in panels, built-in or from extensions.</summary>
/// <remarks>Construct handles through <c>World.Get&lt;T&gt;</c>; constructors are public for handle registration.</remarks>
public abstract class VisualObject : ObjectHandle
{
    protected VisualObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public double X
    {
        get => GetDouble(PropertyKeys.X);
        set => Set(PropertyKeys.X, WorldValue.Of(value));
    }

    public double Y
    {
        get => GetDouble(PropertyKeys.Y);
        set => Set(PropertyKeys.Y, WorldValue.Of(value));
    }

    public double Width
    {
        get => GetDouble(PropertyKeys.Width);
        set => Set(PropertyKeys.Width, WorldValue.Of(value));
    }

    /// <summary>The page of a Tabs container this object is on (0 = first); unused elsewhere.</summary>
    public long Tab
    {
        get => GetProperty(PropertyKeys.Tab) is IntValue i ? i.Value : 0;
        set => Set(PropertyKeys.Tab, WorldValue.Of(value));
    }

    public double Height
    {
        get => GetDouble(PropertyKeys.Height);
        set => Set(PropertyKeys.Height, WorldValue.Of(value));
    }
}

public sealed class PanelObject : VisualObject
{
    public PanelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }

    /// <summary>"none", "vertical", "horizontal" or "both".</summary>
    public string Scroll
    {
        get => GetString(PropertyKeys.Scroll);
        set => Set(PropertyKeys.Scroll, WorldValue.Of(value));
    }

    /// <summary>How far the panel is scrolled right; view state, not saved.</summary>
    public double ScrollX => GetDouble(PropertyKeys.ScrollX);

    /// <summary>How far the panel is scrolled down; view state, not saved.</summary>
    public double ScrollY => GetDouble(PropertyKeys.ScrollY);

    /// <summary>Scrolls so (x, y) of the content is at the top left, as far as the content allows.</summary>
    public void ScrollTo(double x, double y) =>
        Set(new Dictionary<string, WorldValue> { [PropertyKeys.ScrollX] = WorldValue.Of(Math.Max(0, x)), [PropertyKeys.ScrollY] = WorldValue.Of(Math.Max(0, y)) });
}

/// <summary>
/// Pages of children: each child's <see cref="VisualObject.Tab"/> says which page it is on, and only
/// the selected page shows. A user switching pages in interact mode raises SelectionChanged with the
/// new index; a script setting <see cref="SelectedIndex"/> doesn't.
/// </summary>
public sealed class TabsObject : VisualObject
{
    public TabsObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public IReadOnlyList<string> Tabs
    {
        get => BuiltInTypes.ItemTexts(GetProperty(PropertyKeys.TabTitles));
        set => Set(PropertyKeys.TabTitles, WorldValue.List(value.Select(WorldValue.Of)));
    }

    public long SelectedIndex
    {
        get => GetInt(PropertyKeys.SelectedIndex);
        set => Set(PropertyKeys.SelectedIndex, WorldValue.Of(value));
    }

    public string Scroll
    {
        get => GetString(PropertyKeys.Scroll);
        set => Set(PropertyKeys.Scroll, WorldValue.Of(value));
    }

    public double ScrollX => GetDouble(PropertyKeys.ScrollX);
    public double ScrollY => GetDouble(PropertyKeys.ScrollY);

    public void ScrollTo(double x, double y) =>
        Set(new Dictionary<string, WorldValue> { [PropertyKeys.ScrollX] = WorldValue.Of(Math.Max(0, x)), [PropertyKeys.ScrollY] = WorldValue.Of(Math.Max(0, y)) });
}

/// <summary>A container with a titled border, a lightweight panel for grouping form fields.</summary>
public sealed class GroupBoxObject : VisualObject
{
    public GroupBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }
}

public sealed class LabelObject : VisualObject
{
    public LabelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    public double FontSize
    {
        get => GetDouble(PropertyKeys.FontSize);
        set => Set(PropertyKeys.FontSize, WorldValue.Of(value));
    }
}

public sealed class ButtonObject : VisualObject
{
    public ButtonObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class TextBoxObject : VisualObject
{
    public TextBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    public string Placeholder
    {
        get => GetString(PropertyKeys.Placeholder);
        set => Set(PropertyKeys.Placeholder, WorldValue.Of(value));
    }

    public bool Multiline
    {
        get => GetBool(PropertyKeys.Multiline);
        set => Set(PropertyKeys.Multiline, WorldValue.Of(value));
    }

    public bool ReadOnly
    {
        get => GetBool(PropertyKeys.ReadOnly);
        set => Set(PropertyKeys.ReadOnly, WorldValue.Of(value));
    }

    /// <summary>"commit" (Enter or leaving the box) or "keystroke" (every change, also by scripts).</summary>
    public string ChangeOn
    {
        get => GetString(PropertyKeys.ChangeOn);
        set => Set(PropertyKeys.ChangeOn, WorldValue.Of(value));
    }
}

/// <summary>
/// A check box or switch. Setting <see cref="Checked"/> from a script does not raise Changed;
/// only the user toggling it in interact mode does.
/// </summary>
public sealed class CheckBoxObject : VisualObject
{
    public CheckBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    public bool Checked
    {
        get => GetBool(PropertyKeys.Checked);
        set => Set(PropertyKeys.Checked, WorldValue.Of(value));
    }

    /// <summary>"checkbox" or "switch".</summary>
    public string Style
    {
        get => GetString(PropertyKeys.Style);
        set => Set(PropertyKeys.Style, WorldValue.Of(value));
    }
}

/// <summary>
/// Base for controls that hold a list of text items and one selected item (dropdown, radio group).
/// <see cref="Selected"/> must be one of <see cref="Items"/> or empty; scripts setting it do not raise Changed.
/// </summary>
public abstract class ChoiceObject : VisualObject
{
    protected ChoiceObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The choices. Assigning a new list clears <see cref="Selected"/> if it is no longer among them.</summary>
    public IReadOnlyList<string> Items
    {
        get => BuiltInTypes.ItemTexts(GetProperty(PropertyKeys.Items));
        set => Set(PropertyKeys.Items, WorldValue.List(value.Select(WorldValue.Of)));
    }

    /// <summary>The chosen item, or "" when nothing is chosen.</summary>
    public string Selected
    {
        get => GetString(PropertyKeys.Selected);
        set => Set(PropertyKeys.Selected, WorldValue.Of(value ?? ""));
    }

    /// <summary>Position of <see cref="Selected"/> in <see cref="Items"/>, or -1.</summary>
    public int SelectedIndex
    {
        get => Selected.Length == 0 ? -1 : Items.ToList().IndexOf(Selected);
        set => Selected = value < 0 ? "" : Items[value];
    }
}

public sealed class DropdownObject : ChoiceObject
{
    public DropdownObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Placeholder
    {
        get => GetString(PropertyKeys.Placeholder);
        set => Set(PropertyKeys.Placeholder, WorldValue.Of(value));
    }
}

public sealed class RadioGroupObject : ChoiceObject
{
    public RadioGroupObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>"vertical" or "horizontal".</summary>
    public string Orientation
    {
        get => GetString(PropertyKeys.Orientation);
        set => Set(PropertyKeys.Orientation, WorldValue.Of(value));
    }
}

/// <summary>
/// Base for controls with a number between <see cref="Min"/> and <see cref="Max"/>. Setting
/// <see cref="Value"/> outside the range throws; moving the range past the value clamps it.
/// </summary>
public abstract class RangeObject : VisualObject
{
    protected RangeObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public double Value
    {
        get => GetDouble(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }

    public double Min
    {
        get => GetDouble(PropertyKeys.Min);
        set => Set(PropertyKeys.Min, WorldValue.Of(value));
    }

    public double Max
    {
        get => GetDouble(PropertyKeys.Max);
        set => Set(PropertyKeys.Max, WorldValue.Of(value));
    }

    /// <summary>Sets min and max together, e.g. to move the range above the old max.</summary>
    public void SetRange(double min, double max) =>
        Set(new Dictionary<string, WorldValue> { [PropertyKeys.Min] = WorldValue.Of(min), [PropertyKeys.Max] = WorldValue.Of(max) });
}

/// <summary>A number entry with up/down buttons. Scripts setting <see cref="RangeObject.Value"/> do not raise Changed.</summary>
public sealed class NumberBoxObject : RangeObject
{
    public NumberBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public double Step
    {
        get => GetDouble(PropertyKeys.Step);
        set => Set(PropertyKeys.Step, WorldValue.Of(value));
    }

    public long Decimals
    {
        get => GetInt(PropertyKeys.Decimals);
        set => Set(PropertyKeys.Decimals, WorldValue.Of(value));
    }
}

/// <summary>A slider. Changed fires when the user releases it, not on every step of a drag.</summary>
public sealed class SliderObject : RangeObject
{
    public SliderObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public double Step
    {
        get => GetDouble(PropertyKeys.Step);
        set => Set(PropertyKeys.Step, WorldValue.Of(value));
    }

    public bool ShowValue
    {
        get => GetBool(PropertyKeys.ShowValue);
        set => Set(PropertyKeys.ShowValue, WorldValue.Of(value));
    }
}

public sealed class ProgressBarObject : RangeObject
{
    public ProgressBarObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public bool Indeterminate
    {
        get => GetBool(PropertyKeys.Indeterminate);
        set => Set(PropertyKeys.Indeterminate, WorldValue.Of(value));
    }

    /// <summary>"normal", "warning" or "error".</summary>
    public string State
    {
        get => GetString(PropertyKeys.State);
        set => Set(PropertyKeys.State, WorldValue.Of(value));
    }
}

/// <summary>A date, or a date and time with <see cref="IncludeTime"/>. The value is stored in UTC.</summary>
public sealed class DatePickerObject : VisualObject
{
    public DatePickerObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The chosen moment in UTC, or null when nothing is chosen.</summary>
    public DateTimeOffset? Value
    {
        get => GetProperty(PropertyKeys.Value) is DateTimeValue t ? t.Value : null;
        set => Set(PropertyKeys.Value, value is { } v ? WorldValue.Of(v.ToUniversalTime()) : WorldValue.Null);
    }

    public bool IncludeTime
    {
        get => GetBool(PropertyKeys.IncludeTime);
        set => Set(PropertyKeys.IncludeTime, WorldValue.Of(value));
    }
}

/// <summary>One big number: a summary of a column of its <c>source</c>, or <see cref="Value"/> without one.</summary>
public sealed class StatTileObject : VisualObject
{
    public StatTileObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Label
    {
        get => GetString(PropertyKeys.Label);
        set => Set(PropertyKeys.Label, WorldValue.Of(value));
    }

    public string Column
    {
        get => GetString(PropertyKeys.Column);
        set => Set(PropertyKeys.Column, WorldValue.Of(value));
    }

    /// <summary>"first", "sum", "count", "average", "min" or "max".</summary>
    public string Aggregate
    {
        get => GetString(PropertyKeys.Aggregate);
        set => Set(PropertyKeys.Aggregate, WorldValue.Of(value));
    }

    /// <summary>"number", "currency" or "percent".</summary>
    public string Format
    {
        get => GetString(PropertyKeys.NumberFormat);
        set => Set(PropertyKeys.NumberFormat, WorldValue.Of(value));
    }

    public long Decimals
    {
        get => GetInt(PropertyKeys.Decimals);
        set => Set(PropertyKeys.Decimals, WorldValue.Of(value));
    }

    /// <summary>The number shown when no source is set.</summary>
    public double Value
    {
        get => GetDouble(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }

    public ObjectId? Source => TryGetReference("source");
}

/// <summary>A one-column list of its <c>source</c>'s values; the user's pick raises SelectionChanged.</summary>
public sealed class ListObject : VisualObject
{
    public ListObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Column
    {
        get => GetString(PropertyKeys.Column);
        set => Set(PropertyKeys.Column, WorldValue.Of(value));
    }

    /// <summary>The selected value as text, or empty. Setting it from a script doesn't raise SelectionChanged.</summary>
    public string Selected
    {
        get => GetString(PropertyKeys.Selected);
        set => Set(PropertyKeys.Selected, WorldValue.Of(value));
    }

    public ObjectId? Source => TryGetReference("source");
}

/// <summary>A local image file. Relative paths resolve against the world file's folder.</summary>
public sealed class ImageObject : VisualObject
{
    public ImageObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Path
    {
        get => GetString(PropertyKeys.Path);
        set => Set(PropertyKeys.Path, WorldValue.Of(value));
    }

    /// <summary>"uniform", "fill" or "none".</summary>
    public string Stretch
    {
        get => GetString(PropertyKeys.Stretch);
        set => Set(PropertyKeys.Stretch, WorldValue.Of(value));
    }
}

/// <summary>A link. Clicking it in interact mode raises Click and opens http(s) URLs in the browser.</summary>
public sealed class HyperlinkObject : VisualObject
{
    public HyperlinkObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    public string Url
    {
        get => GetString(PropertyKeys.Url);
        set => Set(PropertyKeys.Url, WorldValue.Of(value));
    }
}

public sealed class NoteObject : VisualObject
{
    public NoteObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class ClockObject : VisualObject
{
    public ClockObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public long IntervalMs
    {
        get => GetInt(PropertyKeys.IntervalMs);
        set => Set(PropertyKeys.IntervalMs, WorldValue.Of(value));
    }

    public string Format
    {
        get => GetString(PropertyKeys.Format);
        set => Set(PropertyKeys.Format, WorldValue.Of(value));
    }

    public bool Running
    {
        get => GetBool(PropertyKeys.Running);
        set => Set(PropertyKeys.Running, WorldValue.Of(value));
    }
}

/// <summary>Nonvisual integer counter.</summary>
public sealed class CounterObject : ObjectHandle
{
    public CounterObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public long Value
    {
        get => GetInt(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }
}

public sealed class DesktopObject : ObjectHandle
{
    public DesktopObject(WorldRuntime world, ObjectId id) : base(world, id) { }
}

public sealed class WorldObject : ObjectHandle
{
    public WorldObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }

    /// <summary>How run mode fits the desktop to the window: "none", "fit" or "fill-width".</summary>
    public string RunScale
    {
        get => GetString(PropertyKeys.RunScale);
        set => Set(PropertyKeys.RunScale, WorldValue.Of(value));
    }
}
