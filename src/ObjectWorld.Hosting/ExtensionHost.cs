using System.Security.Cryptography;
using System.Text;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>An extension folder found on disk. <see cref="Manifest"/> is null when it was invalid.</summary>
public sealed record DiscoveredExtension(string Folder, ExtensionManifest? Manifest, string? Hash, string? Error)
{
    public string Id => Manifest?.Id ?? Path.GetFileName(Folder);
}

public enum ExtensionState
{
    Loaded,
    AwaitingApproval,
    Disabled,
    IncompatibleSdk,
    InvalidManifest,
    Duplicate,
    LoadFailed,
    RegistrationFailed,
}

public sealed record ExtensionInfo(
    string Id,
    string Folder,
    ExtensionManifest? Manifest,
    string? Hash,
    ExtensionState State,
    string? Error = null,
    IReadOnlyList<string>? RegisteredTypes = null);

public sealed record ExtensionHostOptions
{
    /// <summary>Folders whose subfolders are extensions, searched in order; the first ID found wins.</summary>
    public IReadOnlyList<string> Roots { get; init; } = [];

    /// <summary><c>--no-extensions</c>: load nothing but the built-ins.</summary>
    public bool NoExtensions { get; init; }

    /// <summary>
    /// <c>--trust-extension-folder</c>: extensions under these folders load without approval. For the
    /// author's own build output, so rebuilding (which changes the hash) does not re-prompt.
    /// </summary>
    public IReadOnlyList<string> TrustedFolders { get; init; } = [];

    public static IReadOnlyList<string> DefaultRoots =>
    [
        Path.Combine(AppContext.BaseDirectory, "extensions"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ObjectWorld", "Extensions"),
    ];
}

/// <summary>The entry point of a code library, which only adds the namespaces its manifest lists to scripts' imports.</summary>
internal sealed class LibraryExtension(IReadOnlyList<string> imports) : IObjectWorldExtension
{
    public void Register(IExtensionBuilder builder)
    {
        foreach (var import in imports)
            builder.AddScriptImport(import);
    }
}

public sealed record ExtensionStartupResult(ExtensionCatalog Catalog, IReadOnlyList<ExtensionInfo> Extensions);

/// <summary>
/// Startup sequence (extensibility spec §6.5): discover, read manifests, check SDK, check approval,
/// load into isolated contexts, register, freeze. Nothing here throws for a bad extension; every
/// outcome is reported as an <see cref="ExtensionInfo"/>.
/// </summary>
public static class ExtensionHost
{
    /// <summary>Lists extension folders under each root and validates their manifests. Loads no code.</summary>
    public static IReadOnlyList<DiscoveredExtension> Discover(ExtensionHostOptions options)
    {
        if (options.NoExtensions)
            return [];
        var found = new List<DiscoveredExtension>();
        foreach (var root in options.Roots.Where(Directory.Exists))
        {
            foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var manifest = ExtensionManifest.Load(folder);
                    if (!File.Exists(manifest.AssemblyPath(folder)))
                        throw new ExtensionManifestException($"Entry assembly {manifest.Assembly} is missing.");
                    found.Add(new DiscoveredExtension(folder, manifest, HashFolder(folder), null));
                }
                catch (Exception ex) when (ex is ExtensionManifestException or IOException or UnauthorizedAccessException)
                {
                    found.Add(new DiscoveredExtension(folder, null, null, ex.Message));
                }
            }
        }
        return found;
    }

    /// <summary>Discovered extensions that would load but have not been approved for their current contents.</summary>
    public static IReadOnlyList<DiscoveredExtension> PendingApproval(
        IReadOnlyList<DiscoveredExtension> discovered, ExtensionApprovalStore approvals, ExtensionHostOptions options)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. discovered.Where(d =>
            d.Manifest is { } m && seen.Add(m.Id) && !approvals.IsDisabled(m.Id) &&
            ExtensionSdk.IsCompatible(m.Sdk) && !IsApproved(d, approvals, options))];
    }

    public static ExtensionStartupResult Load(
        IEnumerable<ExtensionSource> builtIns,
        IReadOnlyList<DiscoveredExtension> discovered,
        ExtensionApprovalStore approvals,
        ExtensionHostOptions options)
    {
        var infos = new List<ExtensionInfo>();
        var sources = new List<ExtensionSource>(builtIns);
        var loading = new Dictionary<string, DiscoveredExtension>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var d in discovered)
        {
            if (d.Manifest is not { } m)
            {
                infos.Add(new(d.Id, d.Folder, null, null, ExtensionState.InvalidManifest, d.Error));
                continue;
            }
            if (!seen.Add(m.Id))
            {
                infos.Add(new(m.Id, d.Folder, m, d.Hash, ExtensionState.Duplicate, "Another folder earlier in the search order has the same extension id."));
                continue;
            }
            if (approvals.IsDisabled(m.Id))
            {
                infos.Add(new(m.Id, d.Folder, m, d.Hash, ExtensionState.Disabled));
                continue;
            }
            if (!ExtensionSdk.IsCompatible(m.Sdk))
            {
                infos.Add(new(m.Id, d.Folder, m, d.Hash, ExtensionState.IncompatibleSdk,
                    $"Built for SDK {m.Sdk.ToString(2)}; this ObjectWorld provides SDK {ExtensionSdk.Version.ToString(2)}."));
                continue;
            }
            if (!IsApproved(d, approvals, options))
            {
                infos.Add(new(m.Id, d.Folder, m, d.Hash, ExtensionState.AwaitingApproval,
                    approvals.Approvals.Any(a => a.Id == m.Id) ? "Its files changed since it was approved." : null));
                continue;
            }

            try
            {
                if (m.Kind == ExtensionKind.Library)
                {
                    var library = ExtensionLoadContext.LoadLibrary(m.Id, m.AssemblyPath(d.Folder));
                    sources.Add(new ExtensionSource(m.Id, new LibraryExtension(m.Imports ?? []), library, DeclaredTypes: [], Version: m.Version));
                }
                else
                {
                    var (assembly, extension) = ExtensionLoadContext.LoadExtension(m.Id, m.AssemblyPath(d.Folder));
                    sources.Add(new ExtensionSource(m.Id, extension, assembly, DeclaredTypes: m.Types, Version: m.Version, ExplorerTabs: m.ExplorerTabs) { DeclaredFileTypes = m.FileTypes });
                }
                loading[m.Id] = d;
            }
            catch (ExtensionLoadException ex)
            {
                infos.Add(new(m.Id, d.Folder, m, d.Hash, ExtensionState.LoadFailed, ex.Message));
            }
        }

        var catalog = ExtensionCatalog.Build(sources);
        foreach (var record in catalog.Extensions.Where(r => loading.ContainsKey(r.Id)))
        {
            var d = loading[record.Id];
            infos.Add(record.Status == ExtensionStatus.Registered
                ? new(record.Id, d.Folder, d.Manifest, d.Hash, ExtensionState.Loaded, RegisteredTypes: record.TypeKeys)
                : new(record.Id, d.Folder, d.Manifest, d.Hash, ExtensionState.RegistrationFailed, record.Error));
        }

        return new ExtensionStartupResult(catalog, [.. infos.OrderBy(i => i.Id, StringComparer.Ordinal)]);
    }

    private static bool IsApproved(DiscoveredExtension d, ExtensionApprovalStore approvals, ExtensionHostOptions options) =>
        approvals.IsApproved(d.Manifest!.Id, d.Hash!) ||
        options.TrustedFolders.Any(t => IsUnder(d.Folder, t));

    private static bool IsUnder(string folder, string parent)
    {
        var p = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (Path.GetFullPath(folder) + Path.DirectorySeparatorChar).StartsWith(p, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// SHA-256 over every file in the folder (relative path and contents), so swapping a dependency
    /// DLL changes the hash just like changing the entry assembly does.
    /// </summary>
    public static string HashFolder(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var root = Path.GetFullPath(folder);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file).Replace('\\', '/').ToLowerInvariant() + "\n"));
            hash.AppendData(File.ReadAllBytes(file));
            hash.AppendData("\n"u8);
        }
        return "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
