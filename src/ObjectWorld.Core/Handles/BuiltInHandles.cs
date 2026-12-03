using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>Base for objects placed on the desktop or in panels.</summary>
public abstract class VisualObject : ObjectHandle
{
    private protected VisualObject(WorldRuntime world, ObjectId id) : base(world, id) { }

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
    internal PanelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }
}

public sealed class LabelObject : VisualObject
{
    internal LabelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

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
    internal ButtonObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class TextBoxObject : VisualObject
{
    internal TextBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class NoteObject : VisualObject
{
    internal NoteObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class ClockObject : VisualObject
{
    internal ClockObject(WorldRuntime world, ObjectId id) : base(world, id) { }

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
    internal CounterObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public long Value
    {
        get => GetInt(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }
}

public sealed class DesktopObject : ObjectHandle
{
    internal DesktopObject(WorldRuntime world, ObjectId id) : base(world, id) { }
}

public sealed class WorldObject : ObjectHandle
{
    internal WorldObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }
}
