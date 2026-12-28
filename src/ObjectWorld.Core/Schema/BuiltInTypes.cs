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
    public const string Dropdown = "dropdown";
    public const string AutoComplete = "autocomplete";
    public const string FileBrowser = "filebrowser";
    public const string SourceEditor = "sourceeditor";
    public const string RadioGroup = "radiogroup";
    public const string NumberBox = "numberbox";
    public const string Slider = "slider";
    public const string ProgressBar = "progressbar";
    public const string Image = "image";
    public const string Hyperlink = "hyperlink";
    public const string DatePicker = "datepicker";
    public const string GroupBox = "groupbox";
    public const string StatTile = "stattile";
    public const string List = "list";
    public const string LogView = "logview";
    public const string AlertList = "alertlist";
    public const string StatusLight = "statuslight";
    public const string TextTable = "texttable";
    public const string StateTable = "statetable";
    public const string Document = "document";
    public const string DocumentEditor = "documenteditor";
    public const string Form = "form";
    public const string ScriptRunner = "scriptrunner";
    public const string Tabs = "tabs";
    public const string Window = "window";
    public const string App = "app";
    public const string AppLauncher = "applauncher";
    public const string Variable = "variable";
    public const string Queue = "queue";
}

public static class PropertyKeys
{
    public const string WindowWidth = "windowWidth";
    public const string FilesAccess = "filesAccess";
    public const string Mounts = "mounts";

    /// <summary>The file of the world a control shows, where <c>file</c> already means a reference to a File object.</summary>
    public const string WorldFile = "worldFile";
    public const string WindowHeight = "windowHeight";
    public const string MinWindowWidth = "minWindowWidth";
    public const string MinWindowHeight = "minWindowHeight";
    public const string MaxInstances = "maxInstances";
    public const string SingleInstance = "singleInstance";
    public const string X = "x";
    public const string Y = "y";
    public const string Width = "width";
    public const string Height = "height";
    public const string Text = "text";
    public const string Title = "title";
    public const string Enabled = "enabled";
    public const string Tooltip = "tooltip";
    public const string Color = "color";
    public const string Background = "background";
    public const string FontSize = "fontSize";
    public const string Value = "value";
    public const string Kind = "kind";
    public const string QueueType = "queueType";
    public const string KeepCount = "keepCount";
    public const string KeepDays = "keepDays";
    public const string IntervalMs = "intervalMs";
    public const string Format = "format";
    public const string Running = "running";
    public const string Checked = "checked";
    public const string Style = "style";
    public const string Items = "items";
    public const string Selected = "selected";
    public const string Placeholder = "placeholder";
    public const string Orientation = "orientation";
    public const string Min = "min";
    public const string Max = "max";
    public const string Step = "step";
    public const string Decimals = "decimals";
    public const string ShowValue = "showValue";
    public const string Indeterminate = "indeterminate";
    public const string State = "state";
    public const string Path = "path";
    public const string Stretch = "stretch";
    public const string Url = "url";
    public const string IncludeTime = "includeTime";
    public const string Multiline = "multiline";
    public const string ReadOnly = "readOnly";
    public const string ChangeOn = "changeOn";
    public const string Label = "label";
    public const string Column = "column";
    public const string LabelColumn = "labelColumn";
    public const string Aggregate = "aggregate";
    public const string NumberFormat = "format";
    public const string Scroll = "scroll";
    public const string RunScale = "runScale";
    public const string DesktopSize = "desktopSize";
    public const string Taskbar = "taskbar";
    public const string LibraryId = "libraryId";
    public const string LibraryVersion = "libraryVersion";
    public const string LibraryHash = "libraryHash";
    public const string Dock = "dock";
    public const string Margin = "margin";
    public const string Padding = "padding";
    public const string Icon = "icon";
    public const string IconPath = "iconPath";
    public const string WindowState = "windowState";
    public const string RestoreState = "restoreState";
    public const string CanMove = "canMove";
    public const string CanResize = "canResize";
    public const string CanMinimize = "canMinimize";
    public const string CanMaximize = "canMaximize";
    public const string CanClose = "canClose";
    public const string CloseAction = "closeAction";
    public const string Visible = "visible";
    public const string IconX = "iconX";
    public const string IconY = "iconY";
    public const string MinWidth = "minWidth";
    public const string MinHeight = "minHeight";
    public const string Tab = "tab";
    public const string TabTitles = "tabs";
    public const string SelectedIndex = "selectedIndex";
    public const string ScrollX = "scrollX";
    public const string ScrollY = "scrollY";
}

public static class SlotNames
{
    public const string Click = "Click";
    public const string Changed = "Changed";
    public const string Tick = "Tick";
    public const string SelectionChanged = "SelectionChanged";

    /// <summary>A file was opened in a File browser (Spec 41 §8).</summary>
    public const string FileOpened = "FileOpened";

    /// <summary>On the world: files were added, changed, moved or deleted (Spec 41 §9).</summary>
    public const string FilesChanged = "FilesChanged";

    /// <summary>Ctrl+Enter in a Source editor.</summary>
    public const string Submitted = "Submitted";

    /// <summary>Raised by a Form when a field is left and before Submit; a behavior answers by setting the form's <c>invalid</c> property (Spec 40.20).</summary>
    public const string Validate = "Validate";

    /// <summary>An alert was clicked in an Alerts list; <c>Event.Data</c> is the alert.</summary>
    public const string AlertSelected = "AlertSelected";
    public const string Resized = "Resized";
    public const string StateChanged = "StateChanged";
    public const string Closing = "Closing";
    public const string Started = "Started";
    public const string Closed = "Closed";
    public const string Moved = "Moved";
    public const string Launched = "Launched";
    public const string InstanceClosed = "InstanceClosed";
}

/// <summary>A Queue's <c>queueType</c> (Spec 14 §1).</summary>
public static class QueueTypes
{
    public const string Standard = "standard";
    public const string Message = "message";
    public const string Stream = "stream";
    public static readonly string[] All = [Standard, Message, Stream];
}

/// <summary>A Window's <c>windowState</c> (Spec 10).</summary>
public static class WindowStates
{
    public const string Normal = "normal";
    public const string Minimized = "minimized";
    public const string Maximized = "maximized";
    public static readonly string[] All = [Normal, Minimized, Maximized];
}

/// <summary>What closing a Window does (Spec 10 §4).</summary>
public static class CloseActions
{
    public const string Hide = "hide";
    public const string Delete = "delete";
    public static readonly string[] All = [Hide, Delete];
}

/// <summary>The <c>dock</c> values (Spec 9 §2): placed by x/y, or docked in the container.</summary>
public static class DockModes
{
    public const string None = "none";
    public const string Fill = "fill";
    public const string Left = "left";
    public const string Right = "right";
    public const string Top = "top";
    public const string Bottom = "bottom";
    public const string Center = "center";
    public static readonly string[] All = [None, Fill, Left, Right, Top, Bottom, Center];
}

/// <summary>The world's <c>desktopSize</c> (Spec 8 §3): the designed size, or the canvas viewport's.</summary>
public static class DesktopSizes
{
    public const string Fixed = "fixed";
    public const string Stretch = "stretch";
    public static readonly string[] All = [Fixed, Stretch];
}

/// <summary>How run mode (Spec 3) fits the desktop to the window.</summary>
public static class RunScales
{
    public const string None = "none";
    public const string Fit = "fit";
    public const string FillWidth = "fill-width";
    public static readonly string[] All = [None, Fit, FillWidth];
}

public static class ScrollModes
{
    public const string None = "none";
    public const string Vertical = "vertical";
    public const string Horizontal = "horizontal";
    public const string Both = "both";
    public static readonly string[] All = [None, Vertical, Horizontal, Both];
}

public static class StatAggregates
{
    public const string First = "first";
    public const string Sum = "sum";
    public const string Count = "count";
    public const string Average = "average";
    public const string Min = "min";
    public const string Max = "max";
    public static readonly string[] All = [First, Sum, Count, Average, Min, Max];
}

public static class NumberFormats
{
    public const string Number = "number";
    public const string Currency = "currency";
    public const string Percent = "percent";
    public static readonly string[] All = [Number, Currency, Percent];
}

/// <summary>How an Autocomplete box matches what is typed (Spec 22 §3).</summary>
public static class AutoCompleteMatches
{
    public const string Contains = "contains";
    public const string StartsWith = "startsWith";
    public static readonly string[] All = [Contains, StartsWith];
}

/// <summary>A Source editor's <c>language</c> (Spec 22 §4).</summary>
public static class SourceLanguages
{
    public const string Text = "text";
    public const string CSharp = "csharp";
    public const string Sql = "sql";
    public const string Json = "json";
    public const string Yaml = "yaml";
    public const string Xml = "xml";
    public const string Html = "html";
    public const string Css = "css";
    public const string JavaScript = "javascript";
    public const string PowerShell = "powershell";
    public const string Python = "python";
    public const string Markdown = "markdown";
    public static readonly string[] All = [Text, CSharp, Sql, Json, Yaml, Xml, Html, Css, JavaScript, PowerShell, Python, Markdown];
}

public static class CheckBoxStyles
{
    public const string CheckBox = "checkbox";
    public const string Switch = "switch";
    public static readonly string[] All = [CheckBox, Switch];
}

public static class Orientations
{
    public const string Vertical = "vertical";
    public const string Horizontal = "horizontal";
    public static readonly string[] All = [Vertical, Horizontal];
}

public static class ProgressStates
{
    public const string Normal = "normal";
    public const string Warning = "warning";
    public const string Error = "error";
    public static readonly string[] All = [Normal, Warning, Error];
}

/// <summary>When a text box raises Changed: on every keystroke (worlds saved before Spec 2) or on commit.</summary>
public static class TextChangeModes
{
    public const string Keystroke = "keystroke";
    public const string Commit = "commit";
    public static readonly string[] All = [Keystroke, Commit];
}

public static class ImageStretches
{
    public const string Uniform = "uniform";
    public const string Fill = "fill";
    public const string None = "none";
    public static readonly string[] All = [Uniform, Fill, None];
}

public static class BuiltInTypes
{
    /// <summary>Most pages a Tabs container may have.</summary>
    public const int MaxTabs = 100;

    /// <summary>Most entries a choice control's <c>items</c> may hold.</summary>
    public const int MaxChoiceItems = 1000;

    /// <summary>Longest text a Source editor holds.</summary>
    public const int MaxSourceLength = 1_000_000;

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

    /// <summary>Category of data views (stat tile, list, and extension grids and charts).</summary>
    public const string DataCategory = "Data";

    /// <summary>Capability of document types (Spec 34): what a document editor's <c>document</c> reference accepts.</summary>
    public const string DocumentCapability = "document";

    /// <summary>Capability of types whose runtime publishes data (see <c>DataSources.Capability</c>).</summary>
    public const string DataSourceCapability = "data-source";

    /// <summary>Capability of types whose runtime is an <c>ILogSource</c>, for a log viewer to follow.</summary>
    public const string LogSourceCapability = "log-source";

    /// <summary>The <c>source</c> reference a data view reads from.</summary>
    /// <summary>The Files extension's File type, referenced by key so the core doesn't depend on it.</summary>
    public const string FileTypeKey = "files.file";

    /// <summary>
    /// The Image's optional <c>file</c> slot (spec 7 §9): when set, the image shows that File's path
    /// and reloads when the File reports a change; otherwise <c>path</c> is used.
    /// </summary>
    public static ReferenceSlotDefinition ImageFileSlot { get; } = new("file")
    {
        Description = "A File object (Files extension) to show instead of path; the image reloads when the file changes.",
        TargetTypes = [FileTypeKey],
    };

    public static ReferenceSlotDefinition DataSourceSlot { get; } = new("source")
    {
        Description = "The data source to show, e.g. a query or request.",
        TargetCapability = DataSourceCapability,
    };

    /// <summary>Category of the built-in clock and counter.</summary>
    public const string LogicCategory = "Logic";

    /// <summary>Category of the App type (Spec 12).</summary>
    public const string AppsCategory = "Apps";

    /// <summary>An App's <c>launchTarget</c>: the container its instance windows open in; empty means the desktop.</summary>
    public static ReferenceSlotDefinition LaunchTargetSlot { get; } = new("launchTarget")
    {
        Description = "Where instance windows open: a panel, group box, tab page or window. Empty opens them on the desktop.",
        TargetTypes = [TypeKeys.Panel, TypeKeys.GroupBox, TypeKeys.Tabs, TypeKeys.Window],
    };

    /// <summary>An App launcher's <c>app</c>.</summary>
    public static ReferenceSlotDefinition LaunchedAppSlot { get; } = new("app")
    {
        Description = "The app a double-click launches.",
        TargetTypes = [TypeKeys.App],
    };

    /// <summary>The folders of the computer a world or an app asks for (Spec 42 §4): names and purposes, never a folder.</summary>
    private static PropertyDefinition MountsProperty() => new(PropertyKeys.Mounts, ValueKind.String, WorldValue.Of(""), validator: v =>
    {
        ObjectWorld.Core.Mounts.MountDeclarations.Parse(v.AsStringOrNull(), out var error);
        return error;
    })
    {
        Description = "Folders of the computer that are asked for by name, read-only: a JSON list with name, purpose, fileTypes and required. Each computer says where they are.",
        DisplayName = "Mounts",
    };

    public static IEnumerable<ObjectTypeDefinition> Definitions()
    {
        yield return new(TypeKeys.World, "World", isVisual: false, isUserCreatable: false, ContainmentKind.WorldRoot,
            [
                Text(PropertyKeys.Title, "Untitled world", 200),
                new(PropertyKeys.RunScale, ValueKind.String, WorldValue.Of(RunScales.None), validator: OneOf(RunScales.All))
                {
                    Description = "How run mode fits the desktop to the window: none (actual size, scroll when smaller), fit (scaled to fit, at most 200%) or fill-width (scaled to the window's width, scrolls down).",
                    DisplayName = "Run mode scale",
                },
                new(PropertyKeys.DesktopSize, ValueKind.String, WorldValue.Of(DesktopSizes.Fixed), validator: OneOf(DesktopSizes.All))
                {
                    Description = "fixed: the desktop keeps its designed width and height. stretch: the desktop fills the space it is given, in the editor and in run mode, but never less than its minimum size.",
                    DisplayName = "Desktop size",
                },
                new(PropertyKeys.Taskbar, ValueKind.Bool, WorldValue.Of(false))
                {
                    Description = "Shows a taskbar along the bottom of the desktop in interact and run mode: a button for each open window, a Start menu for the world's apps and a clock. Minimized windows go to it instead of becoming desktop icons.",
                    DisplayName = "Taskbar",
                },
                MountsProperty(),
            ],
            // Raised on an app's own world when an instance of it is about to close (Spec 12 §7).
            [SlotNames.Closing, SlotNames.Started, SlotNames.FilesChanged]);

        yield return new(TypeKeys.Desktop, "Desktop", isVisual: true, isUserCreatable: false, ContainmentKind.Visual,
            [
                Size(PropertyKeys.Width, 1600, "Width in pixels. While the desktop stretches it is used only when desktopSize goes back to fixed.", "Designed width"),
                Size(PropertyKeys.Height, 1000, "Height in pixels. While the desktop stretches it is used only when desktopSize goes back to fixed.", "Designed height"),
                Size(PropertyKeys.MinWidth, 800, "While the desktop stretches: the smallest width it gets; below it the canvas scrolls."),
                Size(PropertyKeys.MinHeight, 600, "While the desktop stretches: the smallest height it gets; below it the canvas scrolls."),
                PaddingProperty(),
            ],
            [SlotNames.Resized]);

        yield return new(TypeKeys.Panel, "Panel", isVisual: true, isUserCreatable: true, ContainmentKind.Visual,
            [.. Geometry(300, 200), Text(PropertyKeys.Title, "Panel", 200), .. ScrollProperties(), PaddingProperty()]) { Category = ControlsCategory, Icon = "Square" };

        yield return new(TypeKeys.GroupBox, "Group box", isVisual: true, isUserCreatable: true, ContainmentKind.Visual,
            [.. Geometry(260, 180), Text(PropertyKeys.Title, "Group", 200), PaddingProperty()]) { Category = ControlsCategory, Icon = "GroupBox" };

        yield return new(TypeKeys.Window, "Window", isVisual: true, isUserCreatable: true, ContainmentKind.Visual,
            [
                .. Geometry(420, 300),
                Text(PropertyKeys.Title, "Window", 200, "The title shown in the title bar and under its desktop icon."),
                Text(PropertyKeys.Icon, "Window", 100, "An icon name from the ribbon's icon set, shown in the title bar and as the desktop icon."),
                new(PropertyKeys.IconPath, ValueKind.String, WorldValue.Of(""), validator: MaxLength(2000))
                {
                    Description = "Optional: a picture to use instead of icon. Relative paths start at the world file's folder.",
                    PathHint = PathHint.File,
                    FileFilter = ImageFileFilter,
                },
                new(PropertyKeys.WindowState, ValueKind.String, WorldValue.Of(WindowStates.Normal), validator: OneOf(WindowStates.All))
                {
                    Description = "normal (at x, y, width and height), minimized (shown as a desktop icon) or maximized (filling its container).",
                    DisplayName = "Window state",
                },
                new(PropertyKeys.RestoreState, ValueKind.String, WorldValue.Of(WindowStates.Normal), validator: OneOf(WindowStates.Normal, WindowStates.Maximized))
                {
                    Description = "The state restoring a minimized window returns to: normal or maximized. Set when it is minimized.",
                    Section = "Advanced",
                },
                Flag(PropertyKeys.CanMove, "The user can drag the title bar to move it."),
                Flag(PropertyKeys.CanResize, "The user can drag its edges to resize it."),
                Flag(PropertyKeys.CanMinimize, "The title bar has a minimize button."),
                Flag(PropertyKeys.CanMaximize, "The title bar has a maximize button."),
                Flag(PropertyKeys.CanClose, "The title bar has a close button."),
                new(PropertyKeys.CloseAction, ValueKind.String, WorldValue.Of(CloseActions.Hide), validator: OneOf(CloseActions.All))
                {
                    Description = "hide sets visible to false (a script can Show() it again); delete deletes the window and its contents, for windows made by scripts or apps.",
                },
                Flag(PropertyKeys.Visible, "Shown. Closing a window with closeAction hide sets this to false."),
                Size(PropertyKeys.MinWidth, 120, "The smallest width the user can drag it to."),
                Size(PropertyKeys.MinHeight, 80, "The smallest height the user can drag it to."),
                new(PropertyKeys.IconX, ValueKind.Double, WorldValue.Null, allowNull: true, validator: Range(-MaxCoordinate, MaxCoordinate))
                {
                    Description = "Where its desktop icon sits when minimized; empty places it in the next free slot along the container's left edge.",
                    Section = "Layout",
                },
                new(PropertyKeys.IconY, ValueKind.Double, WorldValue.Null, allowNull: true, validator: Range(-MaxCoordinate, MaxCoordinate))
                {
                    Description = "Where its desktop icon sits when minimized; empty places it automatically.",
                    Section = "Layout",
                },
                .. ScrollProperties(),
                PaddingProperty(),
            ],
            [SlotNames.StateChanged, SlotNames.Closing, SlotNames.Closed, SlotNames.Moved, SlotNames.Resized]) { Category = ControlsCategory, Icon = "Window" };

        yield return new(TypeKeys.App, "App", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                Text(PropertyKeys.Title, "App", 200, "The app's name: the launcher's label and the instance window's title."),
                Text(PropertyKeys.Icon, "Apps", 100, "An icon name from the ribbon's icon set, for the launcher and the instance window."),
                new(PropertyKeys.IconPath, ValueKind.String, WorldValue.Of(""), validator: MaxLength(2000))
                {
                    Description = "Optional: a picture to use instead of icon. Relative paths start at the world file's folder.",
                    PathHint = PathHint.File,
                    FileFilter = ImageFileFilter,
                },
                new(PropertyKeys.FilesAccess, ValueKind.String, WorldValue.Of(Files.FileAccessLevels.Full), validator: OneOf(Files.FileAccessLevels.All))
                {
                    Description = "What the app may do with the world's files: full, read or none. It applies to open apps at once. The app's own files aren't affected.",
                    DisplayName = "World files",
                },
                MountsProperty(),
                Size(PropertyKeys.WindowWidth, 640, "The instance window's width when it opens; the app is designed at this size."),
                Size(PropertyKeys.WindowHeight, 480, "The instance window's height when it opens."),
                Size(PropertyKeys.MinWindowWidth, 200, "The smallest width the user can resize the instance window to."),
                Size(PropertyKeys.MinWindowHeight, 150, "The smallest height the user can resize the instance window to."),
                new(PropertyKeys.MaxInstances, ValueKind.Int, WorldValue.Of(8L), validator: Range(1, 16))
                {
                    Description = "How many copies may run at once, 1 to 16.",
                },
                new(PropertyKeys.SingleInstance, ValueKind.Bool, WorldValue.Of(false))
                {
                    Description = "Launching again brings the running copy to the front instead of opening another.",
                },
                // Spec 16: where this copy came from. Set by Save to library, Insert and Update; not meant for editing.
                new(PropertyKeys.LibraryId, ValueKind.String, WorldValue.Of(""), validator: MaxLength(40))
                {
                    Description = "The app's identity in the app library (Spec 16); empty until it is saved to or inserted from the library.",
                    DisplayName = "Library ID", Section = "Library",
                },
                new(PropertyKeys.LibraryVersion, ValueKind.Int, WorldValue.Of(0L), validator: Range(0, 1_000_000))
                {
                    Description = "The library version this copy was saved as or inserted from.",
                    DisplayName = "Library version", Section = "Library",
                },
                new(PropertyKeys.LibraryHash, ValueKind.String, WorldValue.Of(""), validator: MaxLength(100))
                {
                    Description = "A fingerprint of the app's contents at that version, to tell whether this copy was edited since.",
                    DisplayName = "Library fingerprint", Section = "Library",
                },
            ],
            [SlotNames.Launched, SlotNames.InstanceClosed]) { Category = AppsCategory, Icon = "Apps", ReferenceSlots = [LaunchTargetSlot] };

        yield return new(TypeKeys.AppLauncher, "App launcher", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(80, 90)],
            []) { Category = AppsCategory, Icon = "Apps", ReferenceSlots = [LaunchedAppSlot] };

        yield return new(TypeKeys.Tabs, "Tabs", isVisual: true, isUserCreatable: true, ContainmentKind.Visual,
            [
                .. Geometry(360, 240),
                new(PropertyKeys.TabTitles, ValueKind.List, WorldValue.List(WorldValue.Of("Page 1"), WorldValue.Of("Page 2")),
                    validator: v => ((ListValue)v).Items is var items && items.Length == 0 ? "must have at least one page."
                        : items.Length > MaxTabs ? $"must have at most {MaxTabs} pages."
                        : items.Any(i => i is not StringValue) ? "every title must be text."
                        : items.Any(i => i.AsString().Length > 200) ? "titles must be at most 200 characters."
                        : null)
                {
                    Description = "The page titles, in order. Each child's tab property says which page it is on.",
                    DisplayName = "Tabs",
                },
                new(PropertyKeys.SelectedIndex, ValueKind.Int, WorldValue.Of(0L), validator: Range(0, MaxTabs - 1))
                {
                    Description = "The page shown, starting at 0. New objects go on this page. In design mode, change it here to work on another page.",
                },
                .. ScrollProperties(),
                PaddingProperty(),
            ],
            [SlotNames.SelectionChanged]) { Category = ControlsCategory, Icon = "Tabs", NormalizeProperties = SelectedPageExists };

        yield return new(TypeKeys.Label, "Label", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(120, 24), Text(PropertyKeys.Text, "Label"), new(PropertyKeys.FontSize, ValueKind.Double, WorldValue.Of(14.0), validator: Range(1, 200)) { Description = "Text size in points, 1 to 200." },
                Colour(PropertyKeys.Color, "", "Text colour. " + ColourHelp), Colour(PropertyKeys.Background, "", "Colour behind the text. " + ColourHelp)]) { Category = ControlsCategory, Icon = "TextT" };

        yield return new(TypeKeys.Button, "Button", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(100, 32), Text(PropertyKeys.Text, "Button"),
                Colour(PropertyKeys.Color, "", "Text colour. " + ColourHelp), Colour(PropertyKeys.Background, "", "Button colour. " + ColourHelp)],
            [SlotNames.Click]) { Category = ControlsCategory, Icon = "Button" };

        yield return new(TypeKeys.StatusLight, "Status light", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(140, 28), Text(PropertyKeys.Text, "Status"), new(PropertyKeys.Color, ValueKind.String, WorldValue.Of("gray"), validator: MaxLength(30)) { Description = "The light's colour: green, orange, red, gray, another name or #RRGGBB." }],
            [SlotNames.Click]) { Category = ControlsCategory, Icon = "Circle" };

        yield return new(TypeKeys.TextBox, "Text box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 32),
                Text(PropertyKeys.Text, ""),
                Text(PropertyKeys.Placeholder, "", 200, "Shown in grey while the box is empty."),
                new(PropertyKeys.Multiline, ValueKind.Bool, WorldValue.Of(false)) { Description = "Enter starts a new line and long text wraps." },
                new(PropertyKeys.ReadOnly, ValueKind.Bool, WorldValue.Of(false)) { Description = "The text can be selected and copied but not edited." },
                new(PropertyKeys.ChangeOn, ValueKind.String, WorldValue.Of(TextChangeModes.Commit), validator: OneOf(TextChangeModes.All))
                {
                    Description = "commit: Changed fires when you press Enter (single line) or leave the box. keystroke: on every change, also by scripts; kept for worlds made before this option existed.",
                },
            ],
            [SlotNames.Changed])
        {
            Category = ControlsCategory,
            Icon = "TextField",
            SchemaVersion = 2,
            MigrateProperties = (version, properties) =>
            {
                if (version < 2) // version 1 raised Changed on every keystroke
                    properties[PropertyKeys.ChangeOn] = WorldValue.Of(TextChangeModes.Keystroke);
            },
        };

        yield return new(TypeKeys.SourceEditor, "Source editor", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(420, 260),
                Text(PropertyKeys.Text, "", MaxSourceLength, "The source text."),
                new("language", ValueKind.String, WorldValue.Of(SourceLanguages.Text), validator: OneOf(SourceLanguages.All))
                {
                    Description = "How it is highlighted: text, csharp, sql, json, yaml, xml, html, css, javascript, powershell, python or markdown.",
                },
                new(PropertyKeys.ReadOnly, ValueKind.Bool, WorldValue.Of(false)) { Description = "The text can be selected and copied but not edited." },
                new("lineNumbers", ValueKind.Bool, WorldValue.Of(true)) { Description = "Shows line numbers." },
                new("wordWrap", ValueKind.Bool, WorldValue.Of(false)) { Description = "Wraps long lines instead of scrolling sideways." },
                new("selectedText", ValueKind.String, WorldValue.Of(""), validator: MaxLength(MaxSourceLength), persisted: false) { Description = "What is selected in the editor." },
            ],
            [SlotNames.Changed, SlotNames.Submitted]) { Category = ControlsCategory, Icon = "Code" };

        yield return new(TypeKeys.Note, "Note", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [.. Geometry(200, 150), Text(PropertyKeys.Text, "")]) { Category = ControlsCategory, Icon = "Note" };

        yield return new(TypeKeys.CheckBox, "Check box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 28),
                Text(PropertyKeys.Text, "Check box", 1000),
                new(PropertyKeys.Checked, ValueKind.Bool, WorldValue.Of(false)) { Description = "Whether the box is ticked (or the switch is on). Scripts setting it don't raise Changed." },
                new(PropertyKeys.Style, ValueKind.String, WorldValue.Of(CheckBoxStyles.CheckBox), validator: OneOf(CheckBoxStyles.All))
                {
                    Description = "checkbox (a box with a tick) or switch (a sliding on/off toggle).",
                },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "CheckboxChecked" };

        yield return new(TypeKeys.Dropdown, "Dropdown", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(180, 32),
                ChoiceItems(),
                Text(PropertyKeys.Selected, "", 1000, "The chosen item, or empty. Without a source it must be one of the items; with one it is a value from column."),
                Text(PropertyKeys.Placeholder, "Choose…", 200, "Shown while nothing is selected."),
                Text(PropertyKeys.Column, "", 200, "With a source: the column that gives the choices. Empty uses the first column."),
                Text(PropertyKeys.LabelColumn, "", 200, "With a source: the column shown for each choice, when it differs from the value."),
            ],
            [SlotNames.Changed])
        {
            Category = ControlsCategory,
            Icon = "ChevronDown",
            NormalizeProperties = SelectedMustBeAnItem,
            NormalizeUnlessReference = DataSourceSlot.Name,
            ReferenceSlots = [DataSourceSlot],
        };

        yield return new(TypeKeys.AutoComplete, "Autocomplete box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 32),
                ChoiceItems(),
                Text(PropertyKeys.Column, "", 200, "With a source: the column that gives the suggestions. Empty uses the first column."),
                Text(PropertyKeys.Text, "", 1000, "What is in the box; it changes as you type."),
                Text(PropertyKeys.Selected, "", 1000, "What was picked, or entered with Enter."),
                Text(PropertyKeys.Placeholder, "Search…", 200, "Shown while the box is empty."),
                new("match", ValueKind.String, WorldValue.Of(AutoCompleteMatches.Contains), validator: OneOf(AutoCompleteMatches.All))
                {
                    Description = "contains: suggest what has the typed text anywhere in it. startsWith: only what begins with it. Case doesn't matter.",
                },
                new("allowFreeText", ValueKind.Bool, WorldValue.Of(true))
                {
                    Description = "Any text may be entered. Off: leaving the box with no matching suggestion puts the last choice back.",
                },
            ],
            [SlotNames.Changed, SlotNames.SelectionChanged]) { Category = ControlsCategory, Icon = "Search", ReferenceSlots = [DataSourceSlot] };

        yield return new(TypeKeys.RadioGroup, "Radio group", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 90),
                ChoiceItems(),
                Text(PropertyKeys.Selected, "", 1000, "The chosen item, or empty. Must be one of the items."),
                new(PropertyKeys.Orientation, ValueKind.String, WorldValue.Of(Orientations.Vertical), validator: OneOf(Orientations.All))
                {
                    Description = "vertical (one item per line) or horizontal (side by side).",
                },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "RadioButton", NormalizeProperties = SelectedMustBeAnItem };

        yield return new(TypeKeys.NumberBox, "Number box", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(140, 32),
                .. NumericRange(0, -1_000_000_000, 1_000_000_000),
                new(PropertyKeys.Step, ValueKind.Double, WorldValue.Of(1.0), validator: Positive) { Description = "How much the up and down buttons change the value." },
                new(PropertyKeys.Decimals, ValueKind.Int, WorldValue.Of(0L), validator: Range(0, 10)) { Description = "Digits shown after the decimal point; typed values are rounded to it." },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "NumberSymbol", NormalizeProperties = ValueWithinRange };

        yield return new(TypeKeys.Slider, "Slider", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 32),
                .. NumericRange(0, 0, 100),
                new(PropertyKeys.Step, ValueKind.Double, WorldValue.Of(1.0), validator: Positive) { Description = "The slider snaps to multiples of this above min." },
                new(PropertyKeys.ShowValue, ValueKind.Bool, WorldValue.Of(true)) { Description = "Shows the value next to the slider." },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "Slider", NormalizeProperties = ValueWithinRange };

        yield return new(TypeKeys.ProgressBar, "Progress bar", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 20),
                .. NumericRange(0, 0, 100),
                new(PropertyKeys.Indeterminate, ValueKind.Bool, WorldValue.Of(false)) { Description = "Shows ongoing work of unknown length instead of the value." },
                new(PropertyKeys.State, ValueKind.String, WorldValue.Of(ProgressStates.Normal), validator: OneOf(ProgressStates.All))
                {
                    Description = "normal, warning or error; picks the fill color.",
                },
            ]) { Category = ControlsCategory, Icon = "Progress", NormalizeProperties = ValueWithinRange };

        yield return new(TypeKeys.DatePicker, "Date picker", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 32),
                new(PropertyKeys.Value, ValueKind.DateTime, WorldValue.Null, allowNull: true)
                {
                    Description = "The chosen date (and time), stored as UTC, or empty. Without includeTime the user picks a date, stored at 00:00 UTC.",
                },
                new(PropertyKeys.IncludeTime, ValueKind.Bool, WorldValue.Of(false)) { Description = "Also lets the user pick a time of day, shown in local time." },
            ],
            [SlotNames.Changed]) { Category = ControlsCategory, Icon = "Calendar" };

        yield return new(TypeKeys.StatTile, "Stat tile", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(180, 96),
                Colour(PropertyKeys.Color, "", "Colour of the number. " + ColourHelp),
                Colour(PropertyKeys.Background, "", "Colour of the tile. " + ColourHelp),
                Text(PropertyKeys.Label, "Total", 200, "Shown above the number."),
                Text(PropertyKeys.Column, "", 200, "The column to summarize. Empty uses the first numeric column (any column for first and count)."),
                new(PropertyKeys.Aggregate, ValueKind.String, WorldValue.Of(StatAggregates.Sum), validator: OneOf(StatAggregates.All))
                {
                    Description = "first (the first row's value), sum, count (rows), average, min or max.",
                },
                new(PropertyKeys.NumberFormat, ValueKind.String, WorldValue.Of(NumberFormats.Number), validator: OneOf(NumberFormats.All))
                {
                    Description = "number, currency (your computer's currency) or percent (0.25 shows as 25%). Large numbers are shortened: 12.9K, 3.4M.",
                },
                new(PropertyKeys.Decimals, ValueKind.Int, WorldValue.Of(0L), validator: Range(0, 6)) { Description = "Digits after the decimal point." },
                new(PropertyKeys.Value, ValueKind.Double, WorldValue.Of(0.0)) { Description = "The number shown when no source is set; scripts can set it." },
            ],
            [SlotNames.Click]) { Category = DataCategory, Icon = "StatTile", ReferenceSlots = [DataSourceSlot] };

        yield return new(TypeKeys.List, "List", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(200, 200),
                Text(PropertyKeys.Column, "", 200, "The column to list. Empty uses the first column."),
                Text(PropertyKeys.Selected, "", 1000, "The selected value as text, or empty."),
            ],
            [SlotNames.SelectionChanged]) { Category = DataCategory, Icon = "TextBulletList", ReferenceSlots = [DataSourceSlot] };

        yield return new(TypeKeys.FileBrowser, "File browser", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(420, 260),
                Text("folder", "/", 1000, "The folder of the world's files it starts in, like /Reports. Nothing above it can be reached."),
                new("view", ValueKind.String, WorldValue.Of("list"), validator: OneOf("list", "icons")) { Description = "A list with details, or icons." },
                new("allowEdit", ValueKind.Bool, WorldValue.Of(false)) { DisplayName = "Allow edit", Description = "Lets people make, rename, move, import, change and delete files." },
                Text("fileTypes", "", 500, "File extensions to show, like txt, md. Empty shows every file."),
                new(PropertyKeys.Selected, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The path of the file picked, or empty." },
            ],
            [SlotNames.SelectionChanged, SlotNames.FileOpened]) { Category = DataCategory, Icon = "FolderOpen" };

        yield return new(TypeKeys.ScriptRunner, "Script runner", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(320, 240),
                new("folder", ValueKind.String, WorldValue.Of(""), validator: MaxLength(1000)) { Description = "The full path of a folder of PowerShell scripts. They run only in a trusted world, after asking." },
            ]) { Category = DataCategory, Icon = "Code" };

        yield return new(TypeKeys.LogView, "Log viewer", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(480, 260),
                new("follow", ValueKind.Bool, WorldValue.Of(true)) { Description = "Keep the newest line in view." },
                new("wrap", ValueKind.Bool, WorldValue.Of(false)) { Description = "Wrap long lines instead of scrolling sideways." },
                new("levelColors", ValueKind.Bool, WorldValue.Of(true)) { DisplayName = "Colour by level", Description = "Errors in red, warnings in orange, debug lines in grey." },
                Text("search", "", 500, "Show only lines containing this."),
                Text("highlight", "", 500, "Mark lines containing this."),
                new("paused", ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "While paused, new lines are kept but not shown." },
            ])
        {
            Category = DataCategory,
            Icon = "TextBulletList",
            ReferenceSlots = [new("source") { Description = "The log to follow, e.g. a pod's. Without one, scripts append lines.", TargetCapability = LogSourceCapability }],
        };

        yield return new(TypeKeys.TextTable, "Text table", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [new("csv", ValueKind.String, WorldValue.Of(""), validator: MaxLength(200_000)) { Multiline = true, Description = "A header line, then one line per row, comma-separated." }])
        {
            Category = DataCategory,
            Icon = "TextBulletList",
            Capabilities = [DataSourceCapability],
        };

        yield return new(TypeKeys.StateTable, "State table", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                Text("table", "", 64, "The name of one of the world's state tables (State.Table(\"name\")), letters, digits and underscores."),
                Text("where", "", 500, "Which rows, e.g. total > @min. Values go in parameters as @name; no quotes, semicolons or comments."),
                new("parameters", ValueKind.Map, WorldValue.Map([])) { Description = "Values for @name in where." },
                Text("orderBy", "", 200, "Column names, each optionally followed by asc or desc, e.g. total desc, id."),
                new("limit", ValueKind.Int, WorldValue.Of(1000L), validator: v => v.AsInt() is >= 1 and <= 100_000 ? null : "must be between 1 and 100000.") { Description = "The most rows to show." },
            ])
        {
            Category = DataCategory,
            Icon = "Database",
            Capabilities = [DataSourceCapability],
        };

        yield return new(TypeKeys.Document, "Document", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new("kind", ValueKind.String, WorldValue.Of(Documents.DocumentKinds.Text), validator: OneOf(Documents.DocumentKinds.All))
                {
                    Description = "text, markdown, html, xml or table.",
                },
                new("content", ValueKind.String, WorldValue.Of(""), validator: v => v.AsString().Length > Documents.DocumentLimits.MaxDocumentChars ? Documents.DocumentLimits.DocumentTooLarge(v.AsString().Length) : null)
                {
                    Multiline = true,
                    Description = "The text of a text, markdown, html or xml document; for a table, its rows as CSV (no header). At most 2 MB; keep secrets in the Secrets store, not here.",
                },
                new("columns", ValueKind.String, WorldValue.Of(""), validator: MaxLength(20_000))
                {
                    Multiline = true,
                    Description = "A table's columns, one per line: name:text, name:number, name:bool, name:date or name:choice:a|b|c.",
                },
                new(PropertyKeys.ReadOnly, ValueKind.Bool, WorldValue.Of(false)) { Description = "Stops edits by people in an editor; scripts can still write. It is the file's own read-only mark." },
                new(Files.LinkedFileDefinition.FileProperty, ValueKind.String, WorldValue.Of(""))
                {
                    WorldFile = true,
                    WorldFileTypes = Documents.DocumentFiles.FileTypes,
                    Description = "The file of the world (Files pane) this document shows and edits. A new document gets one in /Documents.",
                },
                new(Files.LinkedFileDefinition.StatusProperty, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "Why the file can't be shown, e.g. because it was deleted; empty when all is well." },
            ])
        {
            // Version 2: the contents are in a file (Spec 41 §10). Loading leaves them here; the library then makes the files.
            SchemaVersion = 2,
            MigrateProperties = (_, _) => { },
            LinkedFile = Documents.DocumentFiles.Link,
            Category = DataCategory,
            Icon = "Note",
            Capabilities = [DocumentCapability, DataSourceCapability],
        };

        yield return new(TypeKeys.DocumentEditor, "Document editor", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(480, 320),
                new("mode", ValueKind.String, WorldValue.Of("split"), validator: OneOf("edit", "split", "preview"))
                {
                    Description = "edit (the source only), split (source and preview side by side) or preview. Tables always show the grid.",
                },
                new("wordWrap", ValueKind.Bool, WorldValue.Of(true)) { Description = "Wraps long lines instead of scrolling sideways." },
                new(Files.LinkedFileDefinition.FileProperty, ValueKind.String, WorldValue.Of(""))
                {
                    WorldFile = true,
                    WorldFileTypes = Documents.DocumentFiles.FileTypes,
                    Description = "A file to edit directly, without a Document object. Used when no document is set.",
                },
            ])
        {
            Category = ControlsCategory,
            Icon = "Note",
            ReferenceSlots = [new("document") { Description = "The document to edit.", TargetCapability = DocumentCapability }],
        };

        yield return new(TypeKeys.Form, "Form", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(360, 300),
                new("fields", ValueKind.String, WorldValue.Of("[]"), validator: MaxLength(MaxSourceLength))
                {
                    Description = "The fields, as JSON: a list of {name, label, type (text, number, bool, date, choice, note), required, default, help, pattern, maxLength, multiline, secret, min, max, step, choices}.",
                },
                new("mode", ValueKind.String, WorldValue.Of("append"), validator: OneOf("append", "update"))
                {
                    Description = "With a target table: append adds a row; update changes the row whose key column equals the form's key field.",
                },
                Text("key", "", 100, "The column (and field) that finds the row to update."),
                new("upsert", ValueKind.Bool, WorldValue.Of(false)) { Description = "In update mode, add a row when none has the key." },
                new("resetAfterSubmit", ValueKind.Bool, WorldValue.Of(true)) { Description = "Clears the form after a successful submit." },
                new("labelsAbove", ValueKind.Bool, WorldValue.Of(true)) { Description = "Puts labels above the fields instead of beside them." },
                Text("submitText", "Submit", 60, "The Submit button's text."),
                Text("resetText", "Reset", 60, "The Reset button's text."),
                new("showReset", ValueKind.Bool, WorldValue.Of(true)) { Description = "Shows the Reset button." },
                new("values", ValueKind.Map, WorldValue.Map([]), persisted: false) { Description = "What is typed now, by field name (secret fields are left out). Bindings read it as {Form.values.name}." },
                new("message", ValueKind.String, WorldValue.Of(""), validator: MaxLength(MaxTextLength), persisted: false)
                    { Description = "Shown under the form, e.g. Saved. A Submitted behavior sets it to answer." },
                new("error", ValueKind.String, WorldValue.Of(""), validator: MaxLength(MaxTextLength), persisted: false)
                    { Description = "A Submitted behavior sets this to refuse: the message shows as an error and the values stay." },
                new("invalid", ValueKind.String, WorldValue.Of(""), validator: MaxLength(MaxTextLength), persisted: false)
                    { Description = "A Validate behavior sets this to a message to refuse Submit (shown as an error), and to empty when the values are fine. Validate is raised when a field is left and when Submit is pressed, with the field and all values." },
            ],
            [SlotNames.Submitted, SlotNames.Validate])
        {
            Category = ControlsCategory,
            Icon = "Note",
            ReferenceSlots =
            [
                new("target") { Description = "A table document the values are written to on Submit.", TargetCapability = DocumentCapability },
                new("rowSource") { Description = "A grid (or anything with a selected row): selecting a row loads it, and Submit updates it." },
            ],
        };

        yield return new(TypeKeys.AlertList, "Alerts list", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(360, 220),
                Text("title", "Alerts", 200, "Heading above the list; empty for none."),
            ],
            [SlotNames.AlertSelected]) { Category = DataCategory, Icon = "Warning" };

        yield return new(TypeKeys.Image, "Image", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 120),
                new(PropertyKeys.Path, ValueKind.String, WorldValue.Of(""), validator: MaxLength(2000))
                {
                    Description = "A local image file (PNG, JPEG, BMP, GIF). Relative paths start at the world file's folder.",
                    PathHint = PathHint.File,
                    FileFilter = ImageFileFilter,
                },
                new(PropertyKeys.WorldFile, ValueKind.String, WorldValue.Of(""))
                {
                    WorldFile = true,
                    WorldFileTypes = ["image"],
                    Description = "A picture in the world's files (Files pane), shown instead of path. It travels with the world.",
                },
                new(PropertyKeys.Stretch, ValueKind.String, WorldValue.Of(ImageStretches.Uniform), validator: OneOf(ImageStretches.All))
                {
                    Description = "uniform (fit, keep proportions), fill (fill the box, stretching) or none (actual size).",
                },
            ],
            [SlotNames.Click])
        {
            Category = ControlsCategory,
            Icon = "Image",
            ReferenceSlots = [ImageFileSlot],
        };

        yield return new(TypeKeys.Hyperlink, "Hyperlink", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 24),
                Text(PropertyKeys.Text, "Link", 1000),
                Text(PropertyKeys.Url, "https://example.com", 2000, "Opened in the default browser in interact mode. Only http and https links open."),
            ],
            [SlotNames.Click]) { Category = ControlsCategory, Icon = "Link" };

        yield return new(TypeKeys.Clock, "Clock", isVisual: true, isUserCreatable: true, ContainmentKind.None,
            [
                .. Geometry(160, 32),
                new(PropertyKeys.IntervalMs, ValueKind.Int, WorldValue.Of(1000L), validator: Range(100, 3_600_000)) { Description = "Milliseconds between ticks, 100 to 3,600,000." },
                Text(PropertyKeys.Format, "HH:mm:ss", 100, ".NET time format of the time shown, e.g. HH:mm:ss."),
                new(PropertyKeys.Running, ValueKind.Bool, WorldValue.Of(true)) { Description = "Whether the clock ticks. Safe mode pauses every clock." },
            ],
            [SlotNames.Tick]) { Category = LogicCategory, Icon = "Clock" };

        yield return new(TypeKeys.Counter, "Counter", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [new(PropertyKeys.Value, ValueKind.Int, WorldValue.Of(0L)) { Description = "The whole number the counter holds." }]) { Category = LogicCategory, Icon = "NumberSymbol" };

        yield return new(TypeKeys.Variable, "Variable", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new(PropertyKeys.Kind, ValueKind.String, WorldValue.Of(VariableKinds.Text), validator: OneOf(VariableKinds.All))
                {
                    Description = "What the value is: text, a number, true/false, or JSON for lists and records. Changing it resets a value that doesn't fit.",
                },
                new(PropertyKeys.Value, ValueKind.String, WorldValue.Of(""))
                {
                    Description = "The value, written as text: Ann, 12.5, true, or JSON such as [\"a\",\"b\"].",
                    Multiline = true,
                },
            ],
            [SlotNames.Changed]) { Category = LogicCategory, Icon = "Code", NormalizeProperties = ValueMustFitKind };

        yield return new(TypeKeys.Queue, "Queue", isVisual: false, isUserCreatable: true, ContainmentKind.None,
            [
                new(PropertyKeys.QueueType, ValueKind.String, WorldValue.Of(QueueTypes.Standard), validator: OneOf(QueueTypes.All))
                {
                    Description = "standard: each message goes to one subscriber and waits if there is none. message: every current subscriber gets it, and it is gone if there is none. stream: every subscriber, from the offset it asks for, kept for a while.",
                    DisplayName = "Type",
                },
                new(PropertyKeys.KeepCount, ValueKind.Int, WorldValue.Of(1000L), validator: Range(1, 100_000))
                {
                    Description = "Stream only: how many of the newest messages are kept.",
                },
                new(PropertyKeys.KeepDays, ValueKind.Int, WorldValue.Of(7L), validator: Range(1, 3650))
                {
                    Description = "Stream only: how many days a message is kept.",
                },
            ]) { Category = LogicCategory, Icon = "ArrowUp" };
    }

    /// <summary>
    /// A Variable's <c>value</c> must fit its <c>kind</c>. Setting one that doesn't is rejected; changing
    /// the kind so that the old value doesn't fit resets it.
    /// </summary>
    private static string? ValueMustFitKind(IDictionary<string, WorldValue> properties, IReadOnlySet<string> setting)
    {
        var kind = properties[PropertyKeys.Kind].AsString();
        if (VariableValues.Check(kind, properties[PropertyKeys.Value].AsString()) is not { } problem)
            return null;
        if (setting.Contains(PropertyKeys.Value))
            return problem;
        properties[PropertyKeys.Value] = WorldValue.Of(VariableValues.DefaultFor(kind));
        return null;
    }

    /// <summary>The text items of a dropdown or radio group, as a list of strings.</summary>
    public static IReadOnlyList<string> ItemTexts(WorldValue items) =>
        items is ListValue list ? [.. list.Items.Select(i => i.AsString())] : [];

    private static PropertyDefinition ChoiceItems() =>
        new(PropertyKeys.Items, ValueKind.List,
            WorldValue.List(WorldValue.Of("Option 1"), WorldValue.Of("Option 2"), WorldValue.Of("Option 3")),
            validator: v => ((ListValue)v).Items is var items && items.Length > MaxChoiceItems ? $"must have at most {MaxChoiceItems} items."
                : items.Any(i => i is not StringValue) ? "every item must be text."
                : items.Any(i => i.AsString().Length > 1000) ? "items must be at most 1000 characters."
                : null)
        {
            Description = "The choices, in order. Each is a text value.",
        };

    /// <summary>
    /// A choice control's <c>selected</c> must be one of its <c>items</c> or empty. Setting it to anything
    /// else is rejected; changing the items so that it dangles clears it (and raises no Changed).
    /// </summary>
    private static string? SelectedMustBeAnItem(IDictionary<string, WorldValue> properties, IReadOnlySet<string> setting)
    {
        var selected = properties[PropertyKeys.Selected].AsString();
        if (selected.Length == 0 || ItemTexts(properties[PropertyKeys.Items]).Contains(selected))
            return null;
        if (setting.Contains(PropertyKeys.Selected))
            return $"selected must be one of the items or empty, not '{selected}'.";
        properties[PropertyKeys.Selected] = WorldValue.Of("");
        return null;
    }

    private const double MaxNumber = 1e15;

    private static readonly Func<WorldValue, string?> Positive =
        v => v.AsDouble() is > 0 and <= MaxNumber ? null : $"must be above 0 and at most {MaxNumber}.";

    private static PropertyDefinition[] NumericRange(double value, double min, double max) =>
    [
        new(PropertyKeys.Value, ValueKind.Double, WorldValue.Of(value), validator: Range(-MaxNumber, MaxNumber)) { Description = "The current value, between min and max." },
        new(PropertyKeys.Min, ValueKind.Double, WorldValue.Of(min), validator: Range(-MaxNumber, MaxNumber)) { Description = "The lowest value." },
        new(PropertyKeys.Max, ValueKind.Double, WorldValue.Of(max), validator: Range(-MaxNumber, MaxNumber)) { Description = "The highest value." },
    ];

    /// <summary>
    /// A number control's <c>value</c> must be within <c>min</c>..<c>max</c>. Setting it outside is rejected;
    /// moving <c>min</c> or <c>max</c> past it clamps it. <c>min</c> may not be above <c>max</c>.
    /// </summary>
    /// <summary>
    /// A container's <c>scroll</c> setting, plus its scroll position as runtime-only state: scripts can
    /// read and set it, but it isn't saved and doesn't count as an edit.
    /// </summary>
    public static IEnumerable<PropertyDefinition> ScrollProperties() =>
    [
        new(PropertyKeys.Scroll, ValueKind.String, WorldValue.Of(ScrollModes.None), validator: OneOf(ScrollModes.All))
        {
            Description = "none clips children at the edges; vertical, horizontal or both show scroll bars when children extend past them.",
        },
        new(PropertyKeys.ScrollX, ValueKind.Double, WorldValue.Of(0.0), validator: Range(0, MaxCoordinate), persisted: false) { Description = "How far the content is scrolled right." },
        new(PropertyKeys.ScrollY, ValueKind.Double, WorldValue.Of(0.0), validator: Range(0, MaxCoordinate), persisted: false) { Description = "How far the content is scrolled down." },
    ];

    private static string? SelectedPageExists(IDictionary<string, WorldValue> properties, IReadOnlySet<string> setting)
    {
        var count = ((ListValue)properties[PropertyKeys.TabTitles]).Items.Length;
        var selected = properties[PropertyKeys.SelectedIndex].AsInt();
        if (selected < count)
            return null;
        if (setting.Contains(PropertyKeys.SelectedIndex))
            return $"selectedIndex must be below the number of pages ({count}), not {selected}.";
        properties[PropertyKeys.SelectedIndex] = WorldValue.Of((long)count - 1);
        return null;
    }

    private static string? ValueWithinRange(IDictionary<string, WorldValue> properties, IReadOnlySet<string> setting)
    {
        var (value, min, max) = (properties[PropertyKeys.Value].AsDouble(), properties[PropertyKeys.Min].AsDouble(), properties[PropertyKeys.Max].AsDouble());
        if (min > max)
            return $"min ({min}) must not be above max ({max}).";
        if (value >= min && value <= max)
            return null;
        if (setting.Contains(PropertyKeys.Value))
            return $"value must be between {min} and {max}, not {value}.";
        properties[PropertyKeys.Value] = WorldValue.Of(Math.Clamp(value, min, max));
        return null;
    }

    /// <summary>The geometry every visual type must declare (x, y, width, height), with the built-in validation.</summary>
    public static PropertyDefinition[] GeometryProperties(double defaultWidth, double defaultHeight) => Geometry(defaultWidth, defaultHeight);

    /// <summary>True when a type declares the geometry the canvas needs to place and resize it.</summary>
    public static bool HasGeometry(ObjectTypeDefinition type) =>
        new[] { PropertyKeys.X, PropertyKeys.Y, PropertyKeys.Width, PropertyKeys.Height }
            .All(k => type.Properties.TryGetValue(k, out var p) && p.Kind == ValueKind.Double);

    private static PropertyDefinition[] Geometry(double width, double height) =>
    [
        new(PropertyKeys.X, ValueKind.Double, WorldValue.Of(0.0), validator: Range(-MaxCoordinate, MaxCoordinate))
        {
            Description = "Distance from the left edge of the desktop or the containing panel, in pixels.",
        },
        new(PropertyKeys.Y, ValueKind.Double, WorldValue.Of(0.0), validator: Range(-MaxCoordinate, MaxCoordinate))
        {
            Description = "Distance from the top edge of the desktop or the containing panel, in pixels.",
        },
        Size(PropertyKeys.Width, width),
        Size(PropertyKeys.Height, height),
        new(PropertyKeys.Tab, ValueKind.Int, WorldValue.Of(0L), validator: Range(0, MaxTabs - 1))
        {
            Description = "The page of the Tabs container this object is on; the first page is 0. Only used inside Tabs.",
            Section = "Layout",
        },
        new(PropertyKeys.Dock, ValueKind.String, WorldValue.Of(DockModes.None), validator: OneOf(DockModes.All))
        {
            Description = "none places the object by x and y. left, right, top or bottom docks it to that edge of what is left of its container; fill takes all the space left; center centers it. Docked objects are laid out in child order.",
            Section = "Layout",
        },
        new(PropertyKeys.Margin, ValueKind.Double, WorldValue.Of(0.0), validator: Range(0, MaxPadding))
        {
            Description = "Space kept around the object while it is docked, in pixels.",
            Section = "Layout",
        },
        new(PropertyKeys.Enabled, ValueKind.Bool, WorldValue.Of(true))
        {
            Description = "While false, the object is greyed out and takes no input.",
            Section = "Appearance",
        },
        new(PropertyKeys.Tooltip, ValueKind.String, WorldValue.Of(""), validator: MaxLength(1000))
        {
            Description = "Shown when the pointer rests on the object.",
            Section = "Appearance",
        },
    ];

    private static PropertyDefinition Colour(string key, string initial, string description) =>
        new(key, ValueKind.String, WorldValue.Of(initial), validator: MaxLength(30)) { Description = description, Section = "Appearance" };

    private const string ColourHelp = "A colour name such as red or green, or #RRGGBB. Empty or unknown keeps the usual one.";

    /// <summary>Most padding or margin, in pixels.</summary>
    public const double MaxPadding = 1000;

    /// <summary>
    /// A container's <c>padding</c> (Spec 9 §2): space kept inside its edges for docked children.
    /// Extension container types add it to their properties to get the same.
    /// </summary>
    public static PropertyDefinition PaddingProperty() =>
        new(PropertyKeys.Padding, ValueKind.Double, WorldValue.Of(0.0), validator: Range(0, MaxPadding))
        {
            Description = "Space kept inside the edges for docked children, in pixels. Objects placed by x and y ignore it.",
            Section = "Layout",
        };

    private static PropertyDefinition Size(string name, double value, string? description = null, string? displayName = null) =>
        new(name, ValueKind.Double, WorldValue.Of(value), validator: Range(0, MaxSize))
        {
            Description = description ?? (name == PropertyKeys.Width ? "Width in pixels." : "Height in pixels."),
            DisplayName = displayName,
        };

    /// <summary>The file dialog filter for image paths.</summary>
    public const string ImageFileFilter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp";

    private static PropertyDefinition Flag(string name, string description) =>
        new(name, ValueKind.Bool, WorldValue.Of(true)) { Description = description };

    private static PropertyDefinition Text(string name, string value, int maxLength = MaxTextLength, string? description = null) =>
        new(name, ValueKind.String, WorldValue.Of(value), validator: MaxLength(maxLength))
        {
            Description = description ?? name switch
            {
                PropertyKeys.Title => "The title shown at the top.",
                _ => "The text shown.",
            },
        };
}
