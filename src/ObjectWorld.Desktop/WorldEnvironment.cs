using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop;

/// <summary>
/// Everything a world needs from the host: the owner dispatcher and the extension catalog. New,
/// restored and sample worlds, the file store, the script compiler and renderers all come from here,
/// so they agree on which types, handles and renderers exist.
/// </summary>
public sealed class WorldEnvironment(IWorldDispatcher dispatcher, ExtensionCatalog catalog)
{
    public IWorldDispatcher Dispatcher { get; } = dispatcher;
    public ExtensionCatalog Catalog { get; } = catalog;

    /// <summary>Built-in types and renderers only; used by tests and as a fallback.</summary>
    public static WorldEnvironment BuiltIn(IWorldDispatcher dispatcher) =>
        new(dispatcher, ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));

    public WorldRuntime CreateWorld(WorldIdentity? identity = null) =>
        WorldRuntime.CreateNew(Dispatcher, Catalog.CreateTypeRegistry(), Catalog.Handles, identity: identity);

    /// <summary>Validates and restores a loaded document with this environment's handles.</summary>
    public WorldRuntime Restore(LoadedWorld loaded)
    {
        var world = WorldRuntime.Restore(loaded.Snapshot, Dispatcher, loaded.Registry, Catalog.Handles);
        // What the document carried itself; a world from the library gets that library's contents instead.
        var carried = new Core.Files.InMemoryContentStore();
        foreach (var bytes in loaded.InlineContents)
            carried.Add(new MemoryStream(bytes, writable: false));
        world.Contents = carried;
        return world;
    }

    public WorldFileStore CreateFileStore(TimeProvider? time = null) => new(time, Catalog.CreateTypeRegistry);

    public ScriptCompiler CreateCompiler() => new(Catalog.ScriptAssemblies, Catalog.ScriptImports);

    public FileViewRegistry CreateFileViews() => FileViewRegistry.FromCatalog(Catalog);

    public RendererRegistry CreateRenderers() => RendererRegistry.FromCatalog(Catalog);
}
