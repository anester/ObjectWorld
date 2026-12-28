using System.Reflection;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>An extension ready to register: its ID, entry point and (for loaded DLLs) its assembly.</summary>
/// <param name="DeclaredTypes">Type keys from the manifest; when given, registration must match them exactly.</param>
public sealed record ExtensionSource(
    string Id,
    IObjectWorldExtension Extension,
    Assembly? Assembly = null,
    bool IsBuiltIn = false,
    IReadOnlyList<string>? DeclaredTypes = null,
    string Version = "0.0.0",
    IReadOnlyDictionary<string, string>? ExplorerTabs = null)
{
    /// <summary>The manifest's file types; what is registered must be the same. Null isn't checked.</summary>
    public IReadOnlyList<ManifestFileType>? DeclaredFileTypes { get; init; }
}

public enum ExtensionStatus
{
    Registered,
    Failed,
}

public sealed record ExtensionRecord(string Id, ExtensionStatus Status, IReadOnlyList<string> TypeKeys, string? Error = null);

/// <summary>
/// Everything contributed by built-in and loaded extensions, validated and frozen at startup.
/// Each world gets a fresh <see cref="TypeRegistry"/> from it (loaded worlds add placeholders to theirs).
/// </summary>
public sealed partial class ExtensionCatalog
{
    private readonly List<(ObjectTypeDefinition Type, TypeOwner? Owner)> _types = [];
    private readonly Dictionary<string, Func<ObjectRuntimeContext, IObjectRuntime>> _runtimes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ObjectActionDefinition>> _actions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ObjectCommandDefinition>> _commands = new(StringComparer.Ordinal);
    private readonly List<ExtensionRecord> _records = [];
    private readonly List<(string ExtensionId, object Feature)> _features = [];
    private readonly List<string> _scriptImports = [];
    private readonly List<Assembly> _scriptAssemblies = [];

    private ExtensionCatalog() { }

    public HandleRegistry Handles { get; } = new();

    /// <summary>The file types of every loaded extension (Spec 41 §6).</summary>
    public FileTypeCatalog FileTypes { get; } = new();

    private readonly List<(string Id, string Name, TypeOwner? Owner)> _fileTypeOwners = [];
    public IReadOnlyList<ExtensionRecord> Extensions => _records;
    public IReadOnlyList<string> ScriptImports => _scriptImports;

    private readonly List<(string ExtensionId, Extensibility.Help.IHelpProvider Provider)> _helpProviders = [];

    /// <summary>Help providers by extension, not yet called (spec 5 §1: help is gathered lazily).</summary>
    public IReadOnlyList<(string ExtensionId, Extensibility.Help.IHelpProvider Provider)> HelpProviders => _helpProviders;

    /// <summary>Extension assemblies scripts must be able to reference.</summary>
    public IReadOnlyList<Assembly> ScriptAssemblies => _scriptAssemblies;

    /// <summary>Registers every source in order. A failing extension is recorded and skipped; it never stops the others.</summary>
    public static ExtensionCatalog Build(IEnumerable<ExtensionSource> sources)
    {
        var catalog = new ExtensionCatalog();
        foreach (var source in sources)
            catalog.Add(source);
        return catalog;
    }

    public TypeRegistry CreateTypeRegistry()
    {
        var registry = new TypeRegistry { TypeOfFileName = FileTypes.TypeIdFor };
        foreach (var (type, owner) in _types)
            registry.Register(type, owner);
        foreach (var (id, name, owner) in _fileTypeOwners)
            registry.RegisterFileType(id, name, owner);
        foreach (var (prefix, reader) in GetFeatures<BindingSourceFeature>().SelectMany(f => f.Sources))
            if (registry.BindingSource(prefix) is null)
                registry.RegisterBindingSource(prefix, reader);
        return registry;
    }

    /// <summary>Runtime companion factory for a type, if it has one.</summary>
    public Func<ObjectRuntimeContext, IObjectRuntime>? RuntimeFactory(string typeKey) => _runtimes.GetValueOrDefault(typeKey);

    /// <summary>Inspector actions declared for a type.</summary>
    public IReadOnlyList<ObjectActionDefinition> ActionsFor(string typeKey) => _actions.GetValueOrDefault(typeKey) ?? [];

    /// <summary>Object-menu commands declared for a type (Spec 40.16).</summary>
    public IReadOnlyList<ObjectCommandDefinition> CommandsFor(string typeKey) => _commands.GetValueOrDefault(typeKey) ?? [];

    /// <summary>Feature registrations of one kind (e.g. renderers) from all registered extensions.</summary>
    public IEnumerable<T> GetFeatures<T>() where T : class => _features.Select(f => f.Feature).OfType<T>();

    /// <summary>Feature registrations of one kind with the ID of the extension that contributed each.</summary>
    public IEnumerable<(string ExtensionId, T Feature)> GetFeaturesByExtension<T>() where T : class =>
        _features.Where(f => f.Feature is T).Select(f => (f.ExtensionId, (T)f.Feature));

    private void Add(ExtensionSource source)
    {
        var builder = new StagingBuilder(source.Id);
        try
        {
            source.Extension.Register(builder);
            Validate(source, builder);
        }
        catch (Exception ex)
        {
            _records.Add(new ExtensionRecord(source.Id, ExtensionStatus.Failed, [], ex is ExtensionRegistrationException ? ex.Message : $"Register threw {ex.GetType().Name}: {ex.Message}"));
            return;
        }

        // Validated: apply everything at once.
        foreach (var registration in builder.Types)
        {
            if (registration.Definition.ExplorerTab is null && source.ExplorerTabs?.GetValueOrDefault(registration.Definition.Key) is { } tab)
                registration.Definition.ExplorerTab = tab;
            _types.Add((registration.Definition, source.IsBuiltIn ? null : new TypeOwner(source.Id, source.Version)));
            registration.ApplyHandle?.Invoke(Handles);
            if (registration.RuntimeFactory is { } runtime)
                _runtimes[registration.Definition.Key] = runtime;
            if (registration.Actions.Count > 0)
                _actions[registration.Definition.Key] = [.. registration.Actions];
            if (registration.Commands.Count > 0)
                _commands[registration.Definition.Key] = [.. registration.Commands];
        }
        foreach (var type in builder.FileTypes)
        {
            FileTypes.Add(type, source.Id, source.IsBuiltIn);
            _fileTypeOwners.Add((type.Id, type.Name, source.IsBuiltIn ? null : new TypeOwner(source.Id, source.Version)));
        }
        _features.AddRange(builder.Features.Select(f => (source.Id, f)));
        _scriptImports.AddRange(builder.Imports.Where(i => !_scriptImports.Contains(i)));
        _helpProviders.AddRange(builder.Help.Select(h => (source.Id, h)));
        if (source.Assembly is not null)
        {
            _scriptAssemblies.Add(source.Assembly);
            // Shared SDK assemblies the extension builds on (e.g. ObjectWorld.Extensibility.Sql) must be
            // referenceable by scripts too, or its handle types' base classes would be unknown to Roslyn.
            foreach (var name in source.Assembly.GetReferencedAssemblies().Where(ExtensionLoadContext.IsShared))
            {
                try
                {
                    var shared = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyName(name);
                    if (!_scriptAssemblies.Contains(shared))
                        _scriptAssemblies.Add(shared);
                }
                catch (FileNotFoundException)
                {
                    // Not part of this host (e.g. Avalonia types in a headless host); scripts don't need it.
                }
            }
        }
        _records.Add(new ExtensionRecord(source.Id, ExtensionStatus.Registered, [.. builder.Types.Select(t => t.Definition.Key)]));
    }

    private void Validate(ExtensionSource source, StagingBuilder builder)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var registration in builder.Types)
        {
            var key = registration.Definition.Key;
            if (!source.IsBuiltIn && !NamespacedKey().IsMatch(key))
                throw new ExtensionRegistrationException($"Type key '{key}' must be namespaced and lower case, like 'vendor.name'.");
            if (!keys.Add(key) || _types.Any(t => t.Type.Key == key))
                throw new ExtensionRegistrationException($"Type key '{key}' is already registered.");
            if (registration.Definition.IsVisual && key != TypeKeys.Desktop && !BuiltInTypes.HasGeometry(registration.Definition))
                throw new ExtensionRegistrationException(
                    $"Visual type '{key}' must declare double properties x, y, width and height (use BuiltInTypes.GeometryProperties).");
            if (registration.HandleType is { } handleType && Handles.TryGetTypeKey(handleType, out var existing))
                throw new ExtensionRegistrationException($"Handle {handleType.Name} is already registered for '{existing}'.");
        }
        foreach (var import in builder.Imports)
        {
            if (string.IsNullOrWhiteSpace(import))
                throw new ExtensionRegistrationException("Script imports must be namespace names.");
        }
        foreach (var type in builder.FileTypes)
        {
            if (!source.IsBuiltIn && !type.Id.Contains('.'))
                throw new ExtensionRegistrationException($"File type '{type.Id}' must be namespaced, like 'vendor.name'.");
            if (FileTypes.Contains(type.Id))
                throw new ExtensionRegistrationException($"File type '{type.Id}' is already registered.");
        }
        static string Describe(string id, string name, IEnumerable<string> extensions) => $"{id} \"{name}\" ({string.Join(", ", extensions.Order(StringComparer.Ordinal))})";
        if (source.DeclaredFileTypes is { } files)
        {
            var registered = builder.FileTypes.Select(t => Describe(t.Id, t.Name, t.Extensions)).Order(StringComparer.Ordinal).ToList();
            var listed = files.Select(t => Describe(t.Id, t.Name, t.Extensions)).Order(StringComparer.Ordinal).ToList();
            if (!registered.SequenceEqual(listed, StringComparer.Ordinal))
                throw new ExtensionRegistrationException($"Registered file types [{string.Join("; ", registered)}] differ from the manifest's fileTypes [{string.Join("; ", listed)}].");
        }
        if (source.DeclaredTypes is { } declared && !keys.SetEquals(declared))
        {
            throw new ExtensionRegistrationException(
                $"Registered types [{string.Join(", ", keys.Order())}] differ from the manifest's types [{string.Join(", ", declared.Order())}].");
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(\\.[a-z][a-z0-9]*)+$")]
    private static partial Regex NamespacedKey();

    private sealed class StagingBuilder(string extensionId) : IExtensionBuilder
    {
        private readonly Dictionary<Type, object> _features = [];

        public string ExtensionId { get; } = extensionId;
        public List<TypeRegistration> Types { get; } = [];
        public List<string> Imports { get; } = [];
        public List<Extensibility.Help.IHelpProvider> Help { get; } = [];
        public IEnumerable<object> Features => _features.Values;
        public IReadOnlyList<FileTypeDefinition> FileTypes => _features.GetValueOrDefault(typeof(FileTypeRegistrations)) is FileTypeRegistrations files ? files.Types : [];

        public IExtensionBuilder AddHelp(Extensibility.Help.IHelpProvider provider)
        {
            Help.Add(provider ?? throw new ArgumentNullException(nameof(provider)));
            return this;
        }

        public ITypeRegistration AddType(ObjectTypeDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            var registration = new TypeRegistration(definition);
            Types.Add(registration);
            return registration;
        }

        public IExtensionBuilder AddScriptImport(string @namespace)
        {
            Imports.Add(@namespace);
            return this;
        }

        public T GetFeature<T>() where T : class, new()
        {
            if (!_features.TryGetValue(typeof(T), out var feature))
                _features[typeof(T)] = feature = new T();
            return (T)feature;
        }
    }

    private sealed class TypeRegistration(ObjectTypeDefinition definition) : ITypeRegistration
    {
        public ObjectTypeDefinition Definition { get; } = definition;
        public Type? HandleType { get; private set; }
        public Action<HandleRegistry>? ApplyHandle { get; private set; }

        public ITypeRegistration WithHandle<THandle>(Func<WorldRuntime, ObjectId, THandle> factory) where THandle : ObjectHandle
        {
            if (HandleType is not null)
                throw new ExtensionRegistrationException($"Type '{Definition.Key}' already has a handle.");
            HandleType = typeof(THandle);
            ApplyHandle = handles => handles.Register(Definition.Key, factory);
            return this;
        }

        public Func<ObjectRuntimeContext, IObjectRuntime>? RuntimeFactory { get; private set; }
        public List<ObjectActionDefinition> Actions { get; } = [];
        public List<ObjectCommandDefinition> Commands { get; } = [];

        public ITypeRegistration WithRuntime(Func<ObjectRuntimeContext, IObjectRuntime> factory)
        {
            if (RuntimeFactory is not null)
                throw new ExtensionRegistrationException($"Type '{Definition.Key}' already has a runtime.");
            RuntimeFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            return this;
        }

        public ITypeRegistration WithAction(ObjectActionDefinition action)
        {
            ArgumentNullException.ThrowIfNull(action);
            if (string.IsNullOrWhiteSpace(action.Id) || Actions.Any(a => a.Id == action.Id))
                throw new ExtensionRegistrationException($"Type '{Definition.Key}' has a missing or duplicate action id '{action.Id}'.");
            Actions.Add(action);
            return this;
        }

        public ITypeRegistration WithCommand(ObjectCommandDefinition command)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (string.IsNullOrWhiteSpace(command.Id) || Commands.Any(c => c.Id == command.Id))
                throw new ExtensionRegistrationException($"Type '{Definition.Key}' has a missing or duplicate command id '{command.Id}'.");
            Commands.Add(command);
            return this;
        }
    }
}

public sealed class ExtensionRegistrationException(string message) : Exception(message);
