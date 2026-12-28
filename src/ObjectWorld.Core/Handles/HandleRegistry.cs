using System.Diagnostics.CodeAnalysis;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Core.Handles;

/// <summary>
/// Maps type keys to typed handle factories, so handles are created explicitly rather than by
/// reflection over constructors. Types without a factory get a generic <see cref="ObjectHandle"/>.
/// </summary>
public sealed class HandleRegistry
{
    private readonly Dictionary<string, Func<WorldRuntime, ObjectId, ObjectHandle>> _factories = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, string> _typeKeys = [];
    private readonly Dictionary<string, Type> _handleTypes = new(StringComparer.Ordinal);

    public void Register<T>(string typeKey, Func<WorldRuntime, ObjectId, T> factory) where T : ObjectHandle
    {
        if (!_factories.TryAdd(typeKey, factory))
            throw new InvalidOperationException($"A handle is already registered for type '{typeKey}'.");
        if (!_typeKeys.TryAdd(typeof(T), typeKey))
            throw new InvalidOperationException($"{typeof(T).Name} is already registered for type '{_typeKeys[typeof(T)]}'.");
        _handleTypes[typeKey] = typeof(T);
    }

    /// <summary>The handle class scripts get for a type key, e.g. <c>LabelObject</c> for <c>label</c>.</summary>
    public bool TryGetHandleType(string typeKey, [NotNullWhen(true)] out Type? handleType) =>
        _handleTypes.TryGetValue(typeKey, out handleType);

    /// <summary>Every registered type key with its handle class.</summary>
    public IReadOnlyDictionary<string, Type> HandleTypes => _handleTypes;

    public bool TryGetTypeKey(Type handleType, [NotNullWhen(true)] out string? typeKey) =>
        _typeKeys.TryGetValue(handleType, out typeKey);

    internal ObjectHandle Create(WorldRuntime world, ObjectSnapshot snapshot) =>
        _factories.TryGetValue(snapshot.TypeKey, out var factory)
            ? factory(world, snapshot.Id)
            : new ObjectHandle(world, snapshot.Id);

    public static HandleRegistry CreateBuiltIn()
    {
        var registry = new HandleRegistry();
        registry.Register(TypeKeys.World, (w, id) => new WorldObject(w, id));
        registry.Register(TypeKeys.Desktop, (w, id) => new DesktopObject(w, id));
        registry.Register(TypeKeys.Panel, (w, id) => new PanelObject(w, id));
        registry.Register(TypeKeys.Label, (w, id) => new LabelObject(w, id));
        registry.Register(TypeKeys.Button, (w, id) => new ButtonObject(w, id));
        registry.Register(TypeKeys.TextBox, (w, id) => new TextBoxObject(w, id));
        registry.Register(TypeKeys.Note, (w, id) => new NoteObject(w, id));
        registry.Register(TypeKeys.Clock, (w, id) => new ClockObject(w, id));
        registry.Register(TypeKeys.CheckBox, (w, id) => new CheckBoxObject(w, id));
        registry.Register(TypeKeys.Dropdown, (w, id) => new DropdownObject(w, id));
        registry.Register(TypeKeys.RadioGroup, (w, id) => new RadioGroupObject(w, id));
        registry.Register(TypeKeys.NumberBox, (w, id) => new NumberBoxObject(w, id));
        registry.Register(TypeKeys.Slider, (w, id) => new SliderObject(w, id));
        registry.Register(TypeKeys.ProgressBar, (w, id) => new ProgressBarObject(w, id));
        registry.Register(TypeKeys.Tabs, (w, id) => new TabsObject(w, id));
        registry.Register(TypeKeys.GroupBox, (w, id) => new GroupBoxObject(w, id));
        registry.Register(TypeKeys.Window, (w, id) => new WindowObject(w, id));
        registry.Register(TypeKeys.App, (w, id) => new AppObject(w, id));
        registry.Register(TypeKeys.AppLauncher, (w, id) => new AppLauncherObject(w, id));
        registry.Register(TypeKeys.DatePicker, (w, id) => new DatePickerObject(w, id));
        registry.Register(TypeKeys.StatTile, (w, id) => new StatTileObject(w, id));
        registry.Register(TypeKeys.List, (w, id) => new ListObject(w, id));
        registry.Register(TypeKeys.TextTable, (w, id) => new TextTableObject(w, id));
        registry.Register(TypeKeys.StateTable, (w, id) => new StateTableObject(w, id));
        registry.Register(TypeKeys.Document, (w, id) => new DocumentObject(w, id));
        registry.Register(TypeKeys.DocumentEditor, (w, id) => new DocumentEditorObject(w, id));
        registry.Register(TypeKeys.Form, (w, id) => new FormObject(w, id));
        registry.Register(TypeKeys.SourceEditor, (w, id) => new SourceEditorObject(w, id));
        registry.Register(TypeKeys.FileBrowser, (w, id) => new FileBrowserObject(w, id));
        registry.Register(TypeKeys.AutoComplete, (w, id) => new AutoCompleteObject(w, id));
        registry.Register(TypeKeys.ScriptRunner, (w, id) => new ScriptRunnerObject(w, id));
        registry.Register(TypeKeys.StatusLight, (w, id) => new StatusLightObject(w, id));
        registry.Register(TypeKeys.AlertList, (w, id) => new AlertListObject(w, id));
        registry.Register(TypeKeys.LogView, (w, id) => new LogViewObject(w, id));
        registry.Register(TypeKeys.Image, (w, id) => new ImageObject(w, id));
        registry.Register(TypeKeys.Hyperlink, (w, id) => new HyperlinkObject(w, id));
        registry.Register(TypeKeys.Counter, (w, id) => new CounterObject(w, id));
        registry.Register(TypeKeys.Variable, (w, id) => new VariableObject(w, id));
        registry.Register(TypeKeys.Queue, (w, id) => new QueueObject(w, id));
        return registry;
    }
}
