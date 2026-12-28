using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>The built-in object types and handles, registered through the same API as any extension.</summary>
public sealed class BuiltInTypesExtension : IObjectWorldExtension
{
    public const string Id = "objectworld.builtin";

    public static ExtensionSource Source => new(Id, new BuiltInTypesExtension(), IsBuiltIn: true);

    public void Register(IExtensionBuilder builder)
    {
        foreach (var type in BuiltInFileTypes.All)
            builder.AddFileType(type);
        var types = BuiltInTypes.Definitions().ToDictionary(t => t.Key);
        builder.AddType(types[TypeKeys.World]).WithHandle((w, id) => new WorldObject(w, id));
        builder.AddType(types[TypeKeys.Desktop]).WithHandle((w, id) => new DesktopObject(w, id));
        builder.AddType(types[TypeKeys.Panel]).WithHandle((w, id) => new PanelObject(w, id));
        builder.AddType(types[TypeKeys.Label]).WithHandle((w, id) => new LabelObject(w, id));
        builder.AddType(types[TypeKeys.Button]).WithHandle((w, id) => new ButtonObject(w, id));
        builder.AddType(types[TypeKeys.TextBox]).WithHandle((w, id) => new TextBoxObject(w, id));
        builder.AddType(types[TypeKeys.Note]).WithHandle((w, id) => new NoteObject(w, id));
        builder.AddType(types[TypeKeys.Clock]).WithHandle((w, id) => new ClockObject(w, id));
        builder.AddType(types[TypeKeys.CheckBox]).WithHandle((w, id) => new CheckBoxObject(w, id));
        builder.AddType(types[TypeKeys.Dropdown]).WithHandle((w, id) => new DropdownObject(w, id));
        builder.AddType(types[TypeKeys.RadioGroup]).WithHandle((w, id) => new RadioGroupObject(w, id));
        builder.AddType(types[TypeKeys.NumberBox]).WithHandle((w, id) => new NumberBoxObject(w, id));
        builder.AddType(types[TypeKeys.Slider]).WithHandle((w, id) => new SliderObject(w, id));
        builder.AddType(types[TypeKeys.ProgressBar]).WithHandle((w, id) => new ProgressBarObject(w, id));
        builder.AddType(types[TypeKeys.Tabs]).WithHandle((w, id) => new TabsObject(w, id));
        builder.AddType(types[TypeKeys.GroupBox]).WithHandle((w, id) => new GroupBoxObject(w, id));
        builder.AddType(types[TypeKeys.Window]).WithHandle((w, id) => new WindowObject(w, id));
        builder.AddType(types[TypeKeys.App]).WithHandle((w, id) => new AppObject(w, id));
        builder.AddType(types[TypeKeys.AppLauncher]).WithHandle((w, id) => new AppLauncherObject(w, id));
        builder.AddType(types[TypeKeys.DatePicker]).WithHandle((w, id) => new DatePickerObject(w, id));
        builder.AddType(types[TypeKeys.StatTile]).WithHandle((w, id) => new StatTileObject(w, id));
        builder.AddType(types[TypeKeys.List]).WithHandle((w, id) => new ListObject(w, id));
        builder.AddType(types[TypeKeys.TextTable]).WithHandle((w, id) => new TextTableObject(w, id)).WithRuntime(context => new TextTableRuntime(context));
        builder.AddType(types[TypeKeys.StateTable]).WithHandle((w, id) => new StateTableObject(w, id)).WithRuntime(context => new StateTableRuntime(context));
        builder.AddType(types[TypeKeys.Document]).WithHandle((w, id) => new DocumentObject(w, id)).WithRuntime(context => new DocumentRuntime(context));
        builder.AddType(types[TypeKeys.DocumentEditor]).WithHandle((w, id) => new DocumentEditorObject(w, id));
        builder.AddType(types[TypeKeys.Form]).WithHandle((w, id) => new FormObject(w, id));
        builder.AddType(types[TypeKeys.SourceEditor]).WithHandle((w, id) => new SourceEditorObject(w, id));
        builder.AddType(types[TypeKeys.FileBrowser]).WithHandle((w, id) => new FileBrowserObject(w, id));
        builder.AddType(types[TypeKeys.AutoComplete]).WithHandle((w, id) => new AutoCompleteObject(w, id));
        builder.AddType(types[TypeKeys.ScriptRunner]).WithHandle((w, id) => new ScriptRunnerObject(w, id)).WithRuntime(context => new ScriptRunnerRuntime(context));
        builder.AddType(types[TypeKeys.StatusLight]).WithHandle((w, id) => new StatusLightObject(w, id));
        builder.AddType(types[TypeKeys.AlertList]).WithHandle((w, id) => new AlertListObject(w, id));
        builder.AddType(types[TypeKeys.LogView]).WithHandle((w, id) => new LogViewObject(w, id)).WithRuntime(context => new LogViewRuntime(context));
        builder.AddType(types[TypeKeys.Image]).WithHandle((w, id) => new ImageObject(w, id));
        builder.AddType(types[TypeKeys.Hyperlink]).WithHandle((w, id) => new HyperlinkObject(w, id));
        builder.AddType(types[TypeKeys.Counter]).WithHandle((w, id) => new CounterObject(w, id));
        builder.AddType(types[TypeKeys.Variable]).WithHandle((w, id) => new VariableObject(w, id));
        builder.AddType(types[TypeKeys.Queue]).WithHandle((w, id) => new QueueObject(w, id));
    }
}
