using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>Maps a type's render key to the factory for its Avalonia view adapter.</summary>
public sealed class RendererRegistry
{
    private readonly Dictionary<string, Func<ShellViewModel, ObjectId, ObjectView>> _factories = new(StringComparer.Ordinal);

    public void Register(string renderKey, Func<ShellViewModel, ObjectId, ObjectView> factory)
    {
        if (!_factories.TryAdd(renderKey, factory))
            throw new InvalidOperationException($"A renderer is already registered for '{renderKey}'.");
    }

    public bool Has(string renderKey) => _factories.ContainsKey(renderKey);

    public ObjectView Create(ShellViewModel shell, ObjectSnapshot snapshot)
    {
        var type = shell.World.Types.Get(snapshot.TypeKey);
        return type.RenderKey is { } key && _factories.TryGetValue(key, out var factory)
            ? factory(shell, snapshot.Id)
            : new PlaceholderView(shell, snapshot.Id);
    }

    public static RendererRegistry CreateBuiltIn()
    {
        var registry = new RendererRegistry();
        registry.Register(TypeKeys.Panel, (s, id) => new PanelView(s, id));
        registry.Register(TypeKeys.Label, (s, id) => new LabelView(s, id));
        registry.Register(TypeKeys.Button, (s, id) => new ButtonView(s, id));
        registry.Register(TypeKeys.TextBox, (s, id) => new TextBoxView(s, id));
        registry.Register(TypeKeys.Note, (s, id) => new NoteView(s, id));
        registry.Register(TypeKeys.Clock, (s, id) => new ClockView(s, id));
        return registry;
    }
}
