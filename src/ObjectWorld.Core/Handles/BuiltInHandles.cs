using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>Base for objects placed on the desktop or in panels, built-in or from extensions.</summary>
/// <remarks>Construct handles through <c>World.Get&lt;T&gt;</c>; constructors are public for handle registration.</remarks>
public abstract class VisualObject : ObjectHandle
{
    protected VisualObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>While false, the object is greyed out and takes no input.</summary>
    public bool Enabled
    {
        get => GetBool(PropertyKeys.Enabled);
        set => Set(PropertyKeys.Enabled, WorldValue.Of(value));
    }

    /// <summary>Shown when the pointer rests on the object.</summary>
    public string Tooltip
    {
        get => GetString(PropertyKeys.Tooltip);
        set => Set(PropertyKeys.Tooltip, WorldValue.Of(value));
    }

    /// <summary>Distance from the left edge of the desktop or the containing panel, in pixels.</summary>
    public double X
    {
        get => GetDouble(PropertyKeys.X);
        set => Set(PropertyKeys.X, WorldValue.Of(value));
    }

    /// <summary>Distance from the top edge of the desktop or the containing panel, in pixels.</summary>
    public double Y
    {
        get => GetDouble(PropertyKeys.Y);
        set => Set(PropertyKeys.Y, WorldValue.Of(value));
    }

    /// <summary>Width in pixels.</summary>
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

    /// <summary>Height in pixels.</summary>
    public double Height
    {
        get => GetDouble(PropertyKeys.Height);
        set => Set(PropertyKeys.Height, WorldValue.Of(value));
    }

    /// <summary>
    /// "none" (placed by X and Y), or docked in the container: "left", "right", "top", "bottom", "fill"
    /// or "center". Setting "none" keeps the object where it was shown.
    /// </summary>
    [CompletionValues(DockModes.None, DockModes.Fill, DockModes.Left, DockModes.Right, DockModes.Top, DockModes.Bottom, DockModes.Center)]
    public string Dock
    {
        get => GetString(PropertyKeys.Dock);
        set => Set(PropertyKeys.Dock, WorldValue.Of(value));
    }

    /// <summary>Space kept around the object while it is docked, in pixels.</summary>
    public double Margin
    {
        get => GetDouble(PropertyKeys.Margin);
        set => Set(PropertyKeys.Margin, WorldValue.Of(value));
    }

    /// <summary>Where the object is shown, from the left of its container: after docking, else X. Read only.</summary>
    public double ActualX => World.TryGetActualBounds(Id)?.X ?? X;

    /// <summary>Where the object is shown, from the top of its container: after docking, else Y. Read only.</summary>
    public double ActualY => World.TryGetActualBounds(Id)?.Y ?? Y;

    /// <summary>The width the object is shown at: after docking, else Width. Read only.</summary>
    public double ActualWidth => World.TryGetActualBounds(Id)?.Width ?? Width;

    /// <summary>The height the object is shown at: after docking, else Height. Read only.</summary>
    public double ActualHeight => World.TryGetActualBounds(Id)?.Height ?? Height;
}

/// <summary>A visual object that holds others and docks them (Spec 9): it has <see cref="Padding"/>.</summary>
public abstract class ContainerObject : VisualObject
{
    protected ContainerObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The objects inside, in z-order (back to front).</summary>
    public new IReadOnlyList<ObjectHandle> Children => [.. base.Children.Select(World.Get)];

    /// <summary>Space kept inside the edges for docked children, in pixels.</summary>
    public double Padding
    {
        get => GetDouble(PropertyKeys.Padding);
        set => Set(PropertyKeys.Padding, WorldValue.Of(value));
    }
}

public sealed class PanelObject : ContainerObject
{
    public PanelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The title shown at the top.</summary>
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
public sealed class TabsObject : ContainerObject
{
    public TabsObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The page titles, in order.</summary>
    public IReadOnlyList<string> Tabs
    {
        get => BuiltInTypes.ItemTexts(GetProperty(PropertyKeys.TabTitles));
        set => Set(PropertyKeys.TabTitles, WorldValue.List(value.Select(WorldValue.Of)));
    }

    /// <summary>The page shown; the first page is 0. Setting it does not raise SelectionChanged.</summary>
    public long SelectedIndex
    {
        get => GetInt(PropertyKeys.SelectedIndex);
        set => Set(PropertyKeys.SelectedIndex, WorldValue.Of(value));
    }

    /// <summary>"none", "vertical", "horizontal" or "both".</summary>
    public string Scroll
    {
        get => GetString(PropertyKeys.Scroll);
        set => Set(PropertyKeys.Scroll, WorldValue.Of(value));
    }

    /// <summary>How far the page is scrolled right; view state, not saved.</summary>
    public double ScrollX => GetDouble(PropertyKeys.ScrollX);
    /// <summary>How far the page is scrolled down; view state, not saved.</summary>
    public double ScrollY => GetDouble(PropertyKeys.ScrollY);

    /// <summary>Scrolls so (x, y) of the content is at the top left, as far as the content allows.</summary>
    public void ScrollTo(double x, double y) =>
        Set(new Dictionary<string, WorldValue> { [PropertyKeys.ScrollX] = WorldValue.Of(Math.Max(0, x)), [PropertyKeys.ScrollY] = WorldValue.Of(Math.Max(0, y)) });
}

/// <summary>A container with a titled border, a lightweight panel for grouping form fields.</summary>
public sealed class GroupBoxObject : ContainerObject
{
    public GroupBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The title shown in the border.</summary>
    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }
}

public sealed class LabelObject : VisualObject
{
    public LabelObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The text shown.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>Text size in points, 1 to 200.</summary>
    public double FontSize
    {
        get => GetDouble(PropertyKeys.FontSize);
        set => Set(PropertyKeys.FontSize, WorldValue.Of(value));
    }

    /// <summary>A colour name or #RRGGBB; empty for the usual one.</summary>
    public string Color
    {
        get => GetString(PropertyKeys.Color);
        set => Set(PropertyKeys.Color, WorldValue.Of(value));
    }

    /// <summary>The colour behind it: a name or #RRGGBB; empty for the usual one.</summary>
    public string Background
    {
        get => GetString(PropertyKeys.Background);
        set => Set(PropertyKeys.Background, WorldValue.Of(value));
    }
}

public sealed class ButtonObject : VisualObject
{
    public ButtonObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The caption.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>A colour name or #RRGGBB; empty for the usual one.</summary>
    public string Color
    {
        get => GetString(PropertyKeys.Color);
        set => Set(PropertyKeys.Color, WorldValue.Of(value));
    }

    /// <summary>The colour behind it: a name or #RRGGBB; empty for the usual one.</summary>
    public string Background
    {
        get => GetString(PropertyKeys.Background);
        set => Set(PropertyKeys.Background, WorldValue.Of(value));
    }
}

public sealed class TextBoxObject : VisualObject
{
    public TextBoxObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The text in the box.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>Grey hint shown while the box is empty.</summary>
    public string Placeholder
    {
        get => GetString(PropertyKeys.Placeholder);
        set => Set(PropertyKeys.Placeholder, WorldValue.Of(value));
    }

    /// <summary>Whether the box takes several lines.</summary>
    public bool Multiline
    {
        get => GetBool(PropertyKeys.Multiline);
        set => Set(PropertyKeys.Multiline, WorldValue.Of(value));
    }

    /// <summary>Whether typing is turned off.</summary>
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

    /// <summary>The caption beside the box.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>Whether the box is ticked. Setting it does not raise Changed.</summary>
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

    /// <summary>Shown while nothing is chosen.</summary>
    public string Placeholder
    {
        get => GetString(PropertyKeys.Placeholder);
        set => Set(PropertyKeys.Placeholder, WorldValue.Of(value));
    }

    /// <summary>With a source: the column that gives the choices; empty uses the first.</summary>
    public string Column
    {
        get => GetString(PropertyKeys.Column);
        set => Set(PropertyKeys.Column, WorldValue.Of(value));
    }

    /// <summary>With a source: the column shown, when it differs from the value.</summary>
    public string LabelColumn
    {
        get => GetString(PropertyKeys.LabelColumn);
        set => Set(PropertyKeys.LabelColumn, WorldValue.Of(value));
    }

    /// <summary>The data source giving the choices, or null when they are <see cref="ChoiceObject.Items"/>.</summary>
    public ObjectId? Source => TryGetReference("source");
}

/// <summary>Source text with syntax highlighting. A script setting <see cref="Text"/> raises no event.</summary>
public sealed class SourceEditorObject : VisualObject
{
    public SourceEditorObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The source text.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value ?? ""));
    }

    /// <summary>"text", "csharp", "sql", "json", "yaml", "xml", "html", "css", "javascript", "powershell", "python" or "markdown".</summary>
    public string Language
    {
        get => GetString("language");
        set => Set("language", WorldValue.Of(value));
    }

    /// <summary>Whether the text can only be read and selected.</summary>
    public bool ReadOnly
    {
        get => GetProperty(PropertyKeys.ReadOnly).AsBool();
        set => Set(PropertyKeys.ReadOnly, WorldValue.Of(value));
    }

    /// <summary>What is selected in the editor, or "".</summary>
    public string SelectedText => GetString("selectedText");
}

/// <summary>
/// A text box that suggests as you type. A script setting <see cref="Selected"/> also puts it in the box,
/// and raises no event.
/// </summary>
public sealed class AutoCompleteObject : VisualObject
{
    public AutoCompleteObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>What is in the box.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value ?? ""));
    }

    /// <summary>What was picked, or "" when nothing was.</summary>
    public string Selected
    {
        get => GetString(PropertyKeys.Selected);
        set
        {
            Text = value;
            Set(PropertyKeys.Selected, WorldValue.Of(value ?? ""));
        }
    }

    /// <summary>The suggestions when there is no source.</summary>
    public IReadOnlyList<string> Items
    {
        get => BuiltInTypes.ItemTexts(GetProperty(PropertyKeys.Items));
        set => Set(PropertyKeys.Items, WorldValue.List(value.Select(WorldValue.Of)));
    }

    /// <summary>With a source: the column that gives the suggestions; empty uses the first.</summary>
    public string Column
    {
        get => GetString(PropertyKeys.Column);
        set => Set(PropertyKeys.Column, WorldValue.Of(value));
    }

    /// <summary>Shown while the box is empty.</summary>
    public string Placeholder
    {
        get => GetString(PropertyKeys.Placeholder);
        set => Set(PropertyKeys.Placeholder, WorldValue.Of(value));
    }

    /// <summary>"contains" or "startsWith".</summary>
    public string Match
    {
        get => GetString("match");
        set => Set("match", WorldValue.Of(value));
    }

    /// <summary>Whether text that matches no suggestion may be entered.</summary>
    public bool AllowFreeText
    {
        get => GetProperty("allowFreeText").AsBool();
        set => Set("allowFreeText", WorldValue.Of(value));
    }

    /// <summary>The data source giving the suggestions, or null when they are <see cref="Items"/>.</summary>
    public ObjectId? Source => TryGetReference("source");
}

/// <inheritdoc/>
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

    /// <summary>The current value, between Min and Max.</summary>
    public double Value
    {
        get => GetDouble(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }

    /// <summary>The lowest value.</summary>
    public double Min
    {
        get => GetDouble(PropertyKeys.Min);
        set => Set(PropertyKeys.Min, WorldValue.Of(value));
    }

    /// <summary>The highest value.</summary>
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

    /// <summary>How far the up and down buttons move the value.</summary>
    public double Step
    {
        get => GetDouble(PropertyKeys.Step);
        set => Set(PropertyKeys.Step, WorldValue.Of(value));
    }

    /// <summary>Decimal places typed values are rounded to.</summary>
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

    /// <summary>The value snaps to multiples of this.</summary>
    public double Step
    {
        get => GetDouble(PropertyKeys.Step);
        set => Set(PropertyKeys.Step, WorldValue.Of(value));
    }

    /// <summary>Whether the number is shown beside the slider.</summary>
    public bool ShowValue
    {
        get => GetBool(PropertyKeys.ShowValue);
        set => Set(PropertyKeys.ShowValue, WorldValue.Of(value));
    }
}

public sealed class ProgressBarObject : RangeObject
{
    public ProgressBarObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>Shows activity of unknown length instead of a value.</summary>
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

    /// <summary>Whether a time of day is picked too, in local time.</summary>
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

    /// <summary>The caption under the number.</summary>
    public string Label
    {
        get => GetString(PropertyKeys.Label);
        set => Set(PropertyKeys.Label, WorldValue.Of(value));
    }

    /// <summary>The source column to summarize; empty uses the first numeric one.</summary>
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

    /// <summary>Decimal places shown.</summary>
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

    /// <summary>The data source summarized, or null.</summary>
    public ObjectId? Source => TryGetReference("source");

    /// <summary>A colour name or #RRGGBB; empty for the usual one.</summary>
    public string Color
    {
        get => GetString(PropertyKeys.Color);
        set => Set(PropertyKeys.Color, WorldValue.Of(value));
    }

    /// <summary>The colour behind it: a name or #RRGGBB; empty for the usual one.</summary>
    public string Background
    {
        get => GetString(PropertyKeys.Background);
        set => Set(PropertyKeys.Background, WorldValue.Of(value));
    }
}

/// <summary>Shows a folder of the world's files (Spec 41 §8). Opening a file raises FileOpened, picking one SelectionChanged.</summary>
public sealed class FileBrowserObject : VisualObject
{
    public FileBrowserObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The folder it starts in and never leaves, like <c>/Reports</c>.</summary>
    public string Folder
    {
        get => GetString("folder");
        set => Set("folder", WorldValue.Of(value));
    }

    /// <summary><c>list</c> or <c>icons</c>.</summary>
    public string View
    {
        get => GetString("view");
        set => Set("view", WorldValue.Of(value));
    }

    /// <summary>Whether people can change files here.</summary>
    public bool AllowEdit
    {
        get => GetProperty("allowEdit").AsBool();
        set => Set("allowEdit", WorldValue.Of(value));
    }

    /// <summary>The file extensions shown, like <c>txt, md</c>; empty for all.</summary>
    public string FileTypes
    {
        get => GetString("fileTypes");
        set => Set("fileTypes", WorldValue.Of(value));
    }

    /// <summary>The path of the file picked, or empty.</summary>
    public string Selected => GetString(PropertyKeys.Selected);
}

/// <summary>A one-column list of its <c>source</c>'s values; the user's pick raises SelectionChanged.</summary>
public sealed class ListObject : VisualObject
{
    public ListObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The source column shown; empty uses the first.</summary>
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

    /// <summary>The data source listed, or null.</summary>
    public ObjectId? Source => TryGetReference("source");
}

/// <summary>A local image file. Relative paths resolve against the world file's folder.</summary>
/// <summary>
/// A log viewer. It shows the log of its <c>source</c>, or without one the lines appended to it,
/// keeping the last 10,000. Appended lines are not saved with the world.
/// </summary>
/// <summary>A list of the current alerts; scripts raise them with <c>Alerts.Raise</c>.</summary>
public sealed class AlertListObject : VisualObject
{
    public AlertListObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The heading above the list; empty for none.</summary>
    public string Title
    {
        get => GetString("title");
        set => Set("title", Values.WorldValue.Of(value));
    }
}

/// <summary>A data source holding its own rows as CSV text.</summary>
public sealed class TextTableObject : ObjectHandle
{
    public TextTableObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>A header line, then one line per row, comma-separated.</summary>
    public string Csv
    {
        get => GetString("csv");
        set => Set("csv", WorldValue.Of(value));
    }
}

/// <summary>A data source showing one of the world's state tables (Spec 32 §2). Read only: write through <c>State.Table</c>.</summary>
public sealed class StateTableObject : ObjectHandle
{
    public StateTableObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The state table's name.</summary>
    public string Table
    {
        get => GetString("table");
        set => Set("table", WorldValue.Of(value));
    }

    /// <summary>Which rows, e.g. <c>total &gt; @min</c>; values go in <see cref="SetParameter"/>.</summary>
    public string Where
    {
        get => GetString("where");
        set => Set("where", WorldValue.Of(value));
    }

    /// <summary>Columns to sort by, each optionally followed by asc or desc.</summary>
    public string OrderBy
    {
        get => GetString("orderBy");
        set => Set("orderBy", WorldValue.Of(value));
    }

    /// <summary>The most rows to show.</summary>
    public long Limit
    {
        get => GetProperty("limit").AsInt();
        set => Set("limit", WorldValue.Of(value));
    }

    /// <summary>Sets the value of <c>@name</c> in <see cref="Where"/>.</summary>
    public void SetParameter(string name, object? value)
    {
        var entries = GetProperty("parameters") is MapValue map ? map.Entries : System.Collections.Immutable.ImmutableSortedDictionary<string, WorldValue>.Empty;
        Set("parameters", WorldValue.Map(entries.SetItem(name, WorldValue.FromObject(value))));
    }
}

/// <summary>A document in the world (Spec 34): text, markdown, HTML, XML or a table. What it shows is in one of the world's files.</summary>
public sealed class DocumentObject : ObjectHandle
{
    public DocumentObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>text, markdown, html, xml or table.</summary>
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    /// <summary>The text; for a table, its rows as CSV.</summary>
    public string Content
    {
        get => GetString("content");
        set => Set("content", WorldValue.Of(value));
    }

    /// <summary>A table's column lines, <c>name:type</c>.</summary>
    public string Columns
    {
        get => GetString("columns");
        set => Set("columns", WorldValue.Of(value));
    }

    /// <summary>Stops edits by people in an editor, not by scripts.</summary>
    public bool ReadOnly
    {
        get => GetBool(PropertyKeys.ReadOnly);
        set => Set(PropertyKeys.ReadOnly, WorldValue.Of(value));
    }

    /// <summary>Why its file can't be shown, e.g. because it was deleted; empty when all is well.</summary>
    public string FileStatus => GetString(Files.LinkedFileDefinition.StatusProperty);
}

/// <summary>A control that edits one document, with a preview for markdown and HTML and a grid for tables.</summary>
public sealed class DocumentEditorObject : VisualObject
{
    public DocumentEditorObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>edit, split or preview.</summary>
    public string Mode
    {
        get => GetString("mode");
        set => Set("mode", WorldValue.Of(value));
    }

    /// <summary>The document shown, or null.</summary>
    public ObjectId? Document => TryGetReference("document");
}

/// <summary>
/// A form built from a list of fields (Spec 35). Submit checks the values, writes them to the target table document
/// and raises Submitted; a Submitted behavior can answer by setting <see cref="Message"/> or <see cref="Error"/>.
/// </summary>
public sealed class FormObject : VisualObject
{
    public FormObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The fields as JSON (see the Form help topic).</summary>
    public string Fields
    {
        get => GetString("fields");
        set => Set("fields", WorldValue.Of(value ?? "[]"));
    }

    /// <summary>append or update.</summary>
    public string Mode
    {
        get => GetString("mode");
        set => Set("mode", WorldValue.Of(value));
    }

    /// <summary>The column that finds the row to update.</summary>
    public string Key
    {
        get => GetString("key");
        set => Set("key", WorldValue.Of(value ?? ""));
    }

    /// <summary>In update mode, adds a row when none has the key.</summary>
    public bool Upsert
    {
        get => GetProperty("upsert").AsBool();
        set => Set("upsert", WorldValue.Of(value));
    }

    /// <summary>What is typed now, by field name (secret fields are not included).</summary>
    public MapValue Values => GetProperty("values") as MapValue ?? (MapValue)WorldValue.Map([]);

    /// <summary>Shown under the form; a Submitted behavior sets it to answer.</summary>
    public string Message
    {
        get => GetString("message");
        set => Set("message", WorldValue.Of(value ?? ""));
    }

    /// <summary>A Submitted behavior sets this to refuse: it shows as an error and the values stay.</summary>
    public string Error
    {
        get => GetString("error");
        set => Set("error", WorldValue.Of(value ?? ""));
    }

    /// <summary>The table document Submit writes to, or null.</summary>
    public ObjectId? Target => TryGetReference("target");
    /// <summary>The grid whose selected row the form edits, or null.</summary>
    public ObjectId? RowSource => TryGetReference("rowSource");
}

/// <summary>A round light in a colour with a text beside it.</summary>
public sealed class StatusLightObject : VisualObject
{
    public StatusLightObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The text beside the light.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>The light's colour: a name such as green or red, or #RRGGBB.</summary>
    public string Color
    {
        get => GetString(PropertyKeys.Color);
        set => Set(PropertyKeys.Color, WorldValue.Of(value));
    }
}

public sealed class LogViewObject : VisualObject
{
    public LogViewObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>Adds lines to the viewer's own log.</summary>
    public void Append(string text) => World.GetRuntime<ILogSource>(Id).Log.Append(text);

    /// <summary>Empties the viewer's own log.</summary>
    public void Clear() => World.GetRuntime<ILogSource>(Id).Log.Clear();

    /// <summary>The kept lines of the viewer's own log.</summary>
    public IReadOnlyList<string> Lines => World.GetRuntime<ILogSource>(Id).Log.Read().Lines;

    /// <summary>Keep the newest line in view.</summary>
    public bool Follow
    {
        get => GetBool("follow");
        set => Set("follow", WorldValue.Of(value));
    }

    /// <summary>While paused, new lines are kept but not shown.</summary>
    public bool Paused
    {
        get => GetBool("paused");
        set => Set("paused", WorldValue.Of(value));
    }

    /// <summary>Wrap long lines.</summary>
    public bool Wrap
    {
        get => GetBool("wrap");
        set => Set("wrap", WorldValue.Of(value));
    }

    /// <summary>Show only lines containing this.</summary>
    public string Search
    {
        get => GetString("search");
        set => Set("search", WorldValue.Of(value));
    }

    /// <summary>Mark lines containing this.</summary>
    public string Highlight
    {
        get => GetString("highlight");
        set => Set("highlight", WorldValue.Of(value));
    }
}

public sealed class ImageObject : VisualObject
{
    public ImageObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The image file; a relative path starts at the world file's folder.</summary>
    public string Path
    {
        get => GetString(PropertyKeys.Path);
        set => Set(PropertyKeys.Path, WorldValue.Of(value));
    }

    /// <summary>A picture in the world's files, shown instead of <see cref="Path"/>: <c>file:</c> and its ID, or <c>world-file:</c> in an app.</summary>
    public string WorldFile
    {
        get => GetString(PropertyKeys.WorldFile);
        set => Set(PropertyKeys.WorldFile, WorldValue.Of(value));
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

    /// <summary>The text shown.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }

    /// <summary>Where the link goes; only http and https links open.</summary>
    public string Url
    {
        get => GetString(PropertyKeys.Url);
        set => Set(PropertyKeys.Url, WorldValue.Of(value));
    }
}

public sealed class NoteObject : VisualObject
{
    public NoteObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The note's text.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Text);
        set => Set(PropertyKeys.Text, WorldValue.Of(value));
    }
}

public sealed class ClockObject : VisualObject
{
    public ClockObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>Milliseconds between ticks.</summary>
    public long IntervalMs
    {
        get => GetInt(PropertyKeys.IntervalMs);
        set => Set(PropertyKeys.IntervalMs, WorldValue.Of(value));
    }

    /// <summary>.NET time format of the time shown, e.g. HH:mm:ss.</summary>
    public string Format
    {
        get => GetString(PropertyKeys.Format);
        set => Set(PropertyKeys.Format, WorldValue.Of(value));
    }

    /// <summary>Whether the clock ticks.</summary>
    public bool Running
    {
        get => GetBool(PropertyKeys.Running);
        set => Set(PropertyKeys.Running, WorldValue.Of(value));
    }
}

/// <summary>
/// A world-level value (Spec 13 §4): <c>Vars["CurrentUser"].Value = "Ann";</c>. Its Changed behavior
/// runs when the value changes.
/// </summary>
public sealed class VariableObject : ObjectHandle
{
    public VariableObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>What the value is: "text", "number", "truefalse" or "json".</summary>
    [CompletionValues("text", "number", "truefalse", "json")]
    public string Kind
    {
        get => GetString(PropertyKeys.Kind);
        set => Set(PropertyKeys.Kind, WorldValue.Of(value));
    }

    /// <summary>
    /// The value: a string, a double or a bool, depending on <see cref="Kind"/>; for JSON, dictionaries
    /// and lists. Assigning an object to a JSON variable stores it as JSON.
    /// </summary>
    public object? Value
    {
        get => VariableValues.Read(Kind, Text);
        set => Text = VariableValues.Write(Kind, value);
    }

    /// <summary>The value as it is stored and shown in the inspector; for JSON, the JSON itself.</summary>
    public string Text
    {
        get => GetString(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }

    /// <summary>The value of a number variable, e.g. <c>Vars["Total"].Number += 5;</c>.</summary>
    public double Number
    {
        get => Value is double number ? number : throw new WorldException($"This variable holds {Kind}, not a number.");
        set => Value = value;
    }

    /// <summary>The value of a true/false variable.</summary>
    public bool IsTrue
    {
        get => Value is bool flag ? flag : throw new WorldException($"This variable holds {Kind}, not true or false.");
        set => Value = value;
    }

    /// <summary>The JSON value read as a type of your own, e.g. <c>Vars["Names"].As&lt;List&lt;string&gt;&gt;()</c>.</summary>
    public T? As<T>() => System.Text.Json.JsonSerializer.Deserialize<T>(Kind == VariableKinds.Json ? Text : System.Text.Json.JsonSerializer.Serialize(Value));
}

/// <summary>A named queue of the message bus (Spec 14). Apps use the host world's queues by name.</summary>
public sealed class QueueObject : ObjectHandle
{
    public QueueObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>"standard", "message" or "stream".</summary>
    [CompletionValues("standard", "message", "stream")]
    public string Type
    {
        get => GetString(PropertyKeys.QueueType);
        set => Set(PropertyKeys.QueueType, WorldValue.Of(value));
    }

    /// <summary>Stream only: how many of the newest messages are kept.</summary>
    public long KeepCount
    {
        get => GetInt(PropertyKeys.KeepCount);
        set => Set(PropertyKeys.KeepCount, WorldValue.Of(value));
    }

    /// <summary>Stream only: how many days a message is kept.</summary>
    public long KeepDays
    {
        get => GetInt(PropertyKeys.KeepDays);
        set => Set(PropertyKeys.KeepDays, WorldValue.Of(value));
    }
}

/// <summary>Nonvisual integer counter.</summary>
public sealed class CounterObject : ObjectHandle
{
    public CounterObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The whole number the counter holds.</summary>
    public long Value
    {
        get => GetInt(PropertyKeys.Value);
        set => Set(PropertyKeys.Value, WorldValue.Of(value));
    }
}

/// <summary>Where an object is on screen within its container, after docking (Spec 9 §4).</summary>
public sealed record ActualBounds(double X, double Y, double Width, double Height);

/// <summary>The desktop's laid-out size (Spec 8 §3).</summary>
public sealed record DesktopActualSize(double Width, double Height);

public sealed class DesktopObject : ObjectHandle
{
    public DesktopObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The designed width, used while the world's desktopSize is "fixed".</summary>
    public double Width
    {
        get => GetDouble(PropertyKeys.Width);
        set => Set(PropertyKeys.Width, WorldValue.Of(value));
    }

    /// <summary>The designed height, used while the world's desktopSize is "fixed".</summary>
    public double Height
    {
        get => GetDouble(PropertyKeys.Height);
        set => Set(PropertyKeys.Height, WorldValue.Of(value));
    }

    /// <summary>Space kept inside the desktop's edges for docked objects, in pixels.</summary>
    public double Padding
    {
        get => GetDouble(PropertyKeys.Padding);
        set => Set(PropertyKeys.Padding, WorldValue.Of(value));
    }

    /// <summary>While the desktop stretches: the smallest width it gets.</summary>
    public double MinWidth
    {
        get => GetDouble(PropertyKeys.MinWidth);
        set => Set(PropertyKeys.MinWidth, WorldValue.Of(value));
    }

    /// <summary>While the desktop stretches: the smallest height it gets.</summary>
    public double MinHeight
    {
        get => GetDouble(PropertyKeys.MinHeight);
        set => Set(PropertyKeys.MinHeight, WorldValue.Of(value));
    }

    /// <summary>The width the desktop has on screen: the viewport's while it stretches, else the designed width.</summary>
    public double ActualWidth => World.DesktopActualSize?.Width ?? Width;

    /// <summary>The height the desktop has on screen: the viewport's while it stretches, else the designed height.</summary>
    public double ActualHeight => World.DesktopActualSize?.Height ?? Height;
}

public sealed class WorldObject : ObjectHandle
{
    public WorldObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The world's name, shown in the title bar and the library.</summary>
    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }

    /// <summary>"fixed" (the designed size) or "stretch" (the desktop fills the canvas).</summary>
    [CompletionValues(DesktopSizes.Fixed, DesktopSizes.Stretch)]
    public string DesktopSize
    {
        get => GetString(PropertyKeys.DesktopSize);
        set => Set(PropertyKeys.DesktopSize, WorldValue.Of(value));
    }

    /// <summary>Shows the taskbar along the bottom of the desktop (Spec 15).</summary>
    public bool Taskbar
    {
        get => GetBool(PropertyKeys.Taskbar);
        set => Set(PropertyKeys.Taskbar, WorldValue.Of(value));
    }

    /// <summary>How run mode fits the desktop to the window: "none", "fit" or "fill-width".</summary>
    [CompletionValues(RunScales.None, RunScales.Fit, RunScales.FillWidth)]
    public string RunScale
    {
        get => GetString(PropertyKeys.RunScale);
        set => Set(PropertyKeys.RunScale, WorldValue.Of(value));
    }
}

/// <summary>
/// A window (Spec 10): a container with a title bar that the user can move, resize, minimize to a
/// desktop icon, maximize and close in interact and run mode.
/// </summary>
public sealed class WindowObject : ContainerObject
{
    public WindowObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The title shown in the title bar and under its desktop icon.</summary>
    public string Title
    {
        get => GetString(PropertyKeys.Title);
        set => Set(PropertyKeys.Title, WorldValue.Of(value));
    }

    /// <summary>"normal", "minimized" or "maximized".</summary>
    [CompletionValues(WindowStates.Normal, WindowStates.Minimized, WindowStates.Maximized)]
    public string WindowState
    {
        get => GetString(PropertyKeys.WindowState);
        set
        {
            if (value == WindowStates.Minimized)
                Minimize();
            else
                Set(PropertyKeys.WindowState, WorldValue.Of(value));
        }
    }

    /// <summary>Shown (not closed with closeAction "hide").</summary>
    public bool Visible
    {
        get => GetBool(PropertyKeys.Visible);
        set => Set(PropertyKeys.Visible, WorldValue.Of(value));
    }

    /// <summary>Hides the window and shows its desktop icon; restoring returns to the current state.</summary>
    public void Minimize()
    {
        var state = WindowState;
        if (state == WindowStates.Minimized)
            return;
        Set(new Dictionary<string, WorldValue>
        {
            [PropertyKeys.RestoreState] = WorldValue.Of(state),
            [PropertyKeys.WindowState] = WorldValue.Of(WindowStates.Minimized),
        });
    }

    /// <summary>Fills the container's client area; the stored bounds are kept for <see cref="Restore"/>.</summary>
    public void Maximize() => Set(PropertyKeys.WindowState, WorldValue.Of(WindowStates.Maximized));

    /// <summary>A minimized window returns to the state it had before; a maximized one to its stored bounds.</summary>
    public void Restore() => Set(PropertyKeys.WindowState, WorldValue.Of(
        WindowState == WindowStates.Minimized ? GetString(PropertyKeys.RestoreState) : WindowStates.Normal));

    /// <summary>
    /// Closes the window as its closeAction says: hides it, or deletes it with its contents. Unlike the
    /// user's close button, a script's Close doesn't raise Closing.
    /// </summary>
    public void Close()
    {
        if (GetString(PropertyKeys.CloseAction) == CloseActions.Delete)
            World.InvokeOrThrow(new Commands.DeleteCommand(Id, Subtree: true));
        else
            Visible = false;
    }

    /// <summary>Shows a closed (hidden) window again, and brings it to the front.</summary>
    public void Show()
    {
        Visible = true;
        BringToFront();
    }

    /// <summary>Moves the window to the top of its container's z-order.</summary>
    public void BringToFront()
    {
        if (ParentId is not { } parent)
            return;
        var siblings = World.GetSnapshot(parent).Children;
        if (siblings.Length > 0 && siblings[^1] != Id)
            World.InvokeOrThrow(new Commands.ReparentCommand(Id, parent, siblings.Length - 1));
    }

    /// <summary>The active window of its container: the frontmost one that is shown and not minimized.</summary>
    public bool IsActive => ParentId is { } parent && World.GetSnapshot(parent).Children.Reverse()
        .Select(World.GetSnapshot)
        .FirstOrDefault(o => o.TypeKey == TypeKeys.Window && o.GetProperty(PropertyKeys.Visible).AsBool() &&
            o.GetProperty(PropertyKeys.WindowState).AsString() != WindowStates.Minimized)?.Id == Id;
}
