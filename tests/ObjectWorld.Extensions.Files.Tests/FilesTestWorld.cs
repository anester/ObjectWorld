using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Hosting;

namespace ObjectWorld.Extensions.Files.Tests;

/// <summary>A world with the files extension, a switchable trust flag and a scratch folder under %TEMP%.</summary>
public sealed class FilesTestWorld : IDisposable
{
    public FilesTestWorld()
    {
        Folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "files", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("objectworld.files", new FilesExtension())]);
        World = WorldRuntime.CreateNew(Dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        Services = new ExtensionServices(World.Diagnostics, TimeProvider.System, new InMemorySecretStore()) { Trusted = () => Trusted };
        Runtimes = new ObjectRuntimeManager(World, catalog, Events, Services);
    }

    public ManualDispatcher Dispatcher { get; } = new();
    public RecordingEvents Events { get; } = new();
    public WorldRuntime World { get; }
    public ExtensionServices Services { get; }
    public ObjectRuntimeManager Runtimes { get; }
    public bool Trusted { get; set; } = true;

    /// <summary>The scratch folder, strictly under %TEMP%.</summary>
    public string Folder { get; }

    public string WriteFile(string name, byte[] content)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    public string WriteFile(string name, string content) => WriteFile(name, System.Text.Encoding.UTF8.GetBytes(content));

    public FileObject NewFile(string path, string name = "F")
    {
        var file = (FileObject)World.Create("files.file", name);
        file.SetProperty("path", path);
        return file;
    }

    /// <summary>Runs posted work until the condition holds.</summary>
    public void Until(Func<bool> condition) => Assert.True(Dispatcher.RunUntil(condition, TimeSpan.FromSeconds(10)), "Timed out.");

    /// <summary>Waits for a task while running the world's posted work, as the app's dispatcher would.</summary>
    public T Run<T>(Task<T> task)
    {
        Until(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        World.Close();
        try { Directory.Delete(Folder, recursive: true); } catch (IOException) { }
    }

    public sealed class RecordingEvents : IObjectEventSink
    {
        public List<(Core.ObjectId Target, string Slot, Core.Values.WorldValue? Data)> Raised { get; } = [];
        public void Raise(Core.ObjectId source, string slot, Core.Values.WorldValue? data = null) { lock (Raised) Raised.Add((source, slot, data)); }
    }
}
