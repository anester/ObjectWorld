using System.Reflection;
using System.Runtime.Loader;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>
/// Loads one extension and its private dependencies from the extension's folder. SDK, Avalonia and
/// framework assemblies always come from the host's default context, so an extension's
/// <c>ObjectHandle</c> is the host's <c>ObjectHandle</c>. Not collectible: changes apply on restart.
/// </summary>
public sealed class ExtensionLoadContext : AssemblyLoadContext
{
    private static readonly string[] SharedPrefixes = ["ObjectWorld.Core", "ObjectWorld.Extensibility", "Avalonia"];

    private readonly AssemblyDependencyResolver _resolver;

    public ExtensionLoadContext(string extensionId, string mainAssemblyPath)
        : base($"extension:{extensionId}", isCollectible: false)
    {
        ExtensionId = extensionId;
        _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
    }

    public string ExtensionId { get; }

    /// <summary>True for assemblies that must be shared with the host and never loaded privately.</summary>
    public static bool IsShared(AssemblyName name) =>
        name.Name is { } n && SharedPrefixes.Any(p => n == p || n.StartsWith(p + ".", StringComparison.Ordinal));

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Returning null defers to the default context: the host's copy of shared and framework assemblies.
        if (IsShared(assemblyName))
            return null;
        return _resolver.ResolveAssemblyToPath(assemblyName) is { } path ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
        _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;

    /// <summary>Loads a code library's assembly in its own context. It has no entry point.</summary>
    /// <exception cref="ExtensionLoadException">The assembly cannot be loaded.</exception>
    public static Assembly LoadLibrary(string extensionId, string assemblyPath)
    {
        try
        {
            var path = Path.GetFullPath(assemblyPath);
            return new ExtensionLoadContext(extensionId, path).LoadFromAssemblyPath(path);
        }
        catch (Exception ex)
        {
            throw new ExtensionLoadException(extensionId, ex.Message, ex);
        }
    }

    /// <summary>Loads an extension assembly in its own context and instantiates its entry point.</summary>
    /// <exception cref="ExtensionLoadException">The assembly cannot be loaded or has no valid entry point.</exception>
    public static (Assembly Assembly, IObjectWorldExtension Extension) LoadExtension(string extensionId, string assemblyPath)
    {
        try
        {
            var context = new ExtensionLoadContext(extensionId, Path.GetFullPath(assemblyPath));
            var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(assemblyPath));
            var attribute = assembly.GetCustomAttribute<ObjectWorldExtensionAttribute>()
                ?? throw new ExtensionLoadException(extensionId, $"{Path.GetFileName(assemblyPath)} has no [assembly: ObjectWorldExtension(...)] attribute.");
            if (!typeof(IObjectWorldExtension).IsAssignableFrom(attribute.ExtensionType))
                throw new ExtensionLoadException(extensionId, $"{attribute.ExtensionType.FullName} does not implement IObjectWorldExtension.");
            var extension = (IObjectWorldExtension)(Activator.CreateInstance(attribute.ExtensionType)
                ?? throw new ExtensionLoadException(extensionId, $"Could not create {attribute.ExtensionType.FullName}."));
            return (assembly, extension);
        }
        catch (ExtensionLoadException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ExtensionLoadException(extensionId, ex.Message, ex);
        }
    }
}

public sealed class ExtensionLoadException(string extensionId, string message, Exception? inner = null)
    : Exception($"Extension '{extensionId}' could not be loaded: {message}", inner)
{
    public string ExtensionId { get; } = extensionId;
}
