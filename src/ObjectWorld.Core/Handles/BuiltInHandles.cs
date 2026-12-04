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
}
