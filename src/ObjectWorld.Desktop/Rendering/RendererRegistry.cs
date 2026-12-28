using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>The built-in views, registered through the same API as an extension's renderers.</summary>
public sealed class BuiltInRenderersExtension : IObjectWorldExtension
{
    public const string Id = "objectworld.builtin.renderers";

    public static ExtensionSource Source => new(Id, new BuiltInRenderersExtension(), IsBuiltIn: true);

    public void Register(IExtensionBuilder builder) => builder
        .AddBuiltInFileViews()
        .AddRenderer(TypeKeys.Panel, (c, id) => new PanelView(c, id))
        .AddRenderer(TypeKeys.Label, (c, id) => new LabelView(c, id))
        .AddRenderer(TypeKeys.Button, (c, id) => new ButtonView(c, id))
        .AddRenderer(TypeKeys.TextBox, (c, id) => new TextBoxView(c, id))
        .AddRenderer(TypeKeys.Note, (c, id) => new NoteView(c, id))
        .AddRenderer(TypeKeys.Clock, (c, id) => new ClockView(c, id))
        .AddRenderer(TypeKeys.CheckBox, (c, id) => new CheckBoxView(c, id))
        .AddRenderer(TypeKeys.Dropdown, (c, id) => new DropdownView(c, id))
        .AddRenderer(TypeKeys.RadioGroup, (c, id) => new RadioGroupView(c, id))
        .AddRenderer(TypeKeys.NumberBox, (c, id) => new NumberBoxView(c, id))
        .AddRenderer(TypeKeys.Slider, (c, id) => new SliderView(c, id))
        .AddRenderer(TypeKeys.ProgressBar, (c, id) => new ProgressBarView(c, id))
        .AddRenderer(TypeKeys.Tabs, (c, id) => new TabsView(c, id))
        .AddRenderer(TypeKeys.GroupBox, (c, id) => new GroupBoxView(c, id))
        .AddRenderer(TypeKeys.Window, (c, id) => new WindowView(c, id))
        .AddRenderer(TypeKeys.DatePicker, (c, id) => new DatePickerView(c, id))
        .AddRenderer(TypeKeys.StatTile, (c, id) => new StatTileView(c, id))
        .AddRenderer(TypeKeys.List, (c, id) => new DataListView(c, id))
        .AddRenderer(TypeKeys.StatusLight, (c, id) => new StatusLightView(c, id))
        .AddRenderer(TypeKeys.AlertList, (c, id) => new AlertListView(c, id))
        .AddRenderer(TypeKeys.LogView, (c, id) => new LogViewerView(c, id))
        .AddRenderer(TypeKeys.SourceEditor, (c, id) => new SourceEditorView(c, id))
        .AddRenderer(TypeKeys.DocumentEditor, (c, id) => new DocumentEditorView(c, id))
        .AddRenderer(TypeKeys.Form, (c, id) => new FormView(c, id))
        .AddRenderer(TypeKeys.AutoComplete, (c, id) => new AutoCompleteView(c, id))
        .AddRenderer(TypeKeys.FileBrowser, (c, id) => new FileBrowserView(c, id))
        .AddRenderer(TypeKeys.ScriptRunner, (c, id) => new ScriptRunnerView(c, id))
        .AddRenderer(TypeKeys.Image, (c, id) => new ImageView(c, id))
        .AddRenderer(TypeKeys.Hyperlink, (c, id) => new HyperlinkView(c, id))
        .AddRenderer(TypeKeys.AppLauncher, (c, id) => new AppLauncherView(c, id));
}

/// <summary>Maps a type's render key to the factory for its view. Built from all registered extensions.</summary>
public sealed class RendererRegistry
{
    private readonly Dictionary<string, Func<IRenderContext, ObjectId, ObjectView>> _factories = new(StringComparer.Ordinal);

    /// <summary>Render keys claimed by more than one extension; the first registration wins.</summary>
    public List<string> Conflicts { get; } = [];

    public static RendererRegistry FromCatalog(ExtensionCatalog catalog)
    {
        var registry = new RendererRegistry();
        foreach (var registrations in catalog.GetFeatures<RendererRegistrations>())
        {
            foreach (var (key, factory) in registrations.Factories)
            {
                if (!registry._factories.TryAdd(key, factory))
                    registry.Conflicts.Add(key);
            }
        }
        return registry;
    }

    public static RendererRegistry CreateBuiltIn() =>
        FromCatalog(ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));

    public bool Has(string renderKey) => _factories.ContainsKey(renderKey);

    /// <summary>Creates the view for an object, or a placeholder when there is no renderer or it throws.</summary>
    public ObjectView Create(IRenderContext context, ObjectSnapshot snapshot)
    {
        var type = context.World.Types.Get(snapshot.TypeKey);
        if (type.RenderKey is not { } key || !_factories.TryGetValue(key, out var factory))
            return new PlaceholderView(context, snapshot.Id);
        try
        {
            return factory(context, snapshot.Id);
        }
        catch (Exception ex)
        {
            context.ReportError($"The renderer for '{snapshot.TypeKey}' failed: {ex.Message}", snapshot.Id);
            return new PlaceholderView(context, snapshot.Id);
        }
    }
}
