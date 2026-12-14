using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using Microsoft.CodeAnalysis.Scripting.Hosting;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <param name="File">For shared code, the name of the code file; otherwise null.</param>
public sealed record ScriptDiagnostic(DiagnosticSeverity Severity, string Id, int Line, int Column, string Message, string? File = null)
{
    public bool IsError => Severity == DiagnosticSeverity.Error;

    public override string ToString() => $"{File}({Line},{Column}): {Severity.ToString().ToLowerInvariant()} {Id}: {Message}";
}

public sealed record CompileResult(ScriptRunner<object>? Runner, ImmutableArray<ScriptDiagnostic> Diagnostics)
{
    public bool Succeeded => Runner is not null;

    public string FormatErrors() => string.Join(Environment.NewLine, Diagnostics.Where(d => d.IsError));
}

/// <summary>
/// Compiles C# script source against a globals type. Successful runners are cached by
/// (globals type, source, shared library), never by invocation state, so live edits pick up new
/// source while repeated invocations reuse compiled code.
/// </summary>
/// <remarks>
/// Imports and references are a convenience surface, not a security boundary: scripts run with the
/// process's full privileges and can reach any .NET API by its full name.
/// </remarks>
public sealed class ScriptCompiler : IBehaviorValidator
{
    private const int MaxCacheEntries = 512;

    private static readonly string[] DefaultImports =
    [
        "System",
        "System.Collections.Generic",
        "System.Linq",
        "System.Threading",
        "System.Threading.Tasks",
        "ObjectWorld.Core",
        "ObjectWorld.Core.Handles",
        "ObjectWorld.Core.Values",
        "ObjectWorld.Extensibility.Data",
    ];

    private readonly ScriptOptions _options;
    private readonly InteractiveAssemblyLoader _assemblyLoader = new();
    private readonly IReadOnlyList<Assembly> _extensionAssemblies;
    private readonly ConcurrentDictionary<(Type Globals, string Source, string Library), Lazy<CompileResult>> _cache = new();
    private readonly ConcurrentDictionary<string, Lazy<LibraryResult>> _libraries = new();

    /// <param name="extensionAssemblies">
    /// Extension assemblies scripts may use. They are referenced at compile time, and at run time the
    /// script resolves them to these already-loaded instances (in their extension load contexts)
    /// instead of loading second copies, so their types are the same types the host sees.
    /// </param>
    /// <param name="extensionImports">Namespaces extensions ask to have imported by default.</param>
    public ScriptCompiler(IEnumerable<Assembly>? extensionAssemblies = null, IEnumerable<string>? extensionImports = null)
    {
        var extensions = extensionAssemblies?.ToList() ?? [];
        _extensionAssemblies = extensions;
        foreach (var assembly in extensions)
            _assemblyLoader.RegisterDependency(assembly);

        _options = ScriptOptions.Default
            .AddReferences(typeof(ObjectHandle).Assembly, typeof(ScriptCompiler).Assembly, typeof(Enumerable).Assembly, typeof(Extensibility.Data.DataResult).Assembly,
                typeof(Microsoft.CSharp.RuntimeBinder.CSharpArgumentInfo).Assembly)
            .AddReferences(extensions)
            .WithImports([.. DefaultImports, .. extensionImports ?? []]);
    }

    public int CachedCount => _cache.Count;

    /// <summary>The namespaces every script and shared code file gets.</summary>
    internal IEnumerable<string> Imports => _options.Imports;

    /// <summary>
    /// The compilation the compiler would build for <paramref name="source"/> with these globals: its
    /// references, usings and parse options are what <see cref="Language.ScriptLanguageService"/> uses,
    /// so completion can't disagree with the compiler.
    /// </summary>
    public Compilation CreateCompilation(Type globalsType, string source = "", SharedLibrary? library = null) =>
        CSharpScript.Create<object>(source, OptionsFor(library), globalsType, _assemblyLoader).GetCompilation();

    /// <summary>Compiles a world's code files into a library (Spec 13 §6). The same files give the same library.</summary>
    public LibraryResult CompileLibrary(IReadOnlyList<CodeFile> files, CancellationToken cancellationToken = default)
    {
        if (files.Count == 0)
            return LibraryResult.Empty;
        var hash = SharedLibraryBuilder.HashOf(files);
        var lazy = _libraries.GetOrAdd(hash, _ => new Lazy<LibraryResult>(() => CompileLibraryUncached(files, hash, cancellationToken)));
        LibraryResult result;
        try
        {
            result = lazy.Value;
        }
        catch (Exception ex)
        {
            // A Lazy keeps its exception: don't leave it for the next caller.
            _libraries.TryRemove(new(hash, lazy));
            if (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                return CompileLibrary(files, cancellationToken); // someone else's cancellation
            throw;
        }
        if (!result.Succeeded)
            _libraries.TryRemove(new(hash, lazy));
        return result;
    }

    private LibraryResult CompileLibraryUncached(IReadOnlyList<CodeFile> files, string hash, CancellationToken cancellationToken)
    {
        var compilation = SharedLibraryBuilder.CreateCompilation(files, "ObjectWorld.Shared." + hash,
            CreateCompilation(typeof(BehaviorGlobals)).References, _options.Imports, cancellationToken);
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image, cancellationToken: cancellationToken);
        var diagnostics = emitted.Diagnostics
            .Concat(StaticStateCheck.Check(compilation, cancellationToken))
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(ToDiagnostic)
            .ToImmutableArray();
        if (!emitted.Success || diagnostics.Any(d => d.IsError))
            return new LibraryResult(null, diagnostics);

        var bytes = image.ToArray();
        // Its own load context, which finds extension assemblies (in their contexts) the way scripts do.
        using var loadStream = new MemoryStream(bytes);
        var assembly = new LibraryLoadContext(_extensionAssemblies).LoadFromStream(loadStream);
        _assemblyLoader.RegisterDependency(assembly);
        var library = new SharedLibrary(hash, assembly, MetadataReference.CreateFromImage(bytes), SharedLibraryBuilder.GlobalUsings(compilation));
        return new LibraryResult(library, diagnostics);
    }

    private ScriptOptions OptionsFor(SharedLibrary? library) =>
        library is null ? _options : _options.AddReferences(library.Reference).AddImports(library.Imports);

    /// <param name="library">The shared code the script may use, if any.</param>
    public CompileResult Compile<TGlobals>(string source, CancellationToken cancellationToken = default, SharedLibrary? library = null)
    {
        if (_cache.Count >= MaxCacheEntries)
            _cache.Clear();
        var key = (typeof(TGlobals), source, library?.Hash ?? "");
        var lazy = _cache.GetOrAdd(key,
            _ => new Lazy<CompileResult>(() => CompileUncached(source, typeof(TGlobals), library, cancellationToken)));
        CompileResult result;
        try
        {
            result = lazy.Value;
        }
        catch (Exception ex)
        {
            // A Lazy keeps its exception: a cancelled compile must not stop this source for good.
            _cache.TryRemove(new(key, lazy));
            if (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
                return Compile<TGlobals>(source, cancellationToken, library); // someone else's cancellation
            throw;
        }
        // Do not keep failures: the next attempt after a fix uses different source anyway.
        if (!result.Succeeded)
            _cache.TryRemove(new(key, lazy));
        return result;
    }

    private CompileResult CompileUncached(string source, Type globalsType, SharedLibrary? library, CancellationToken cancellationToken)
    {
        var script = CSharpScript.Create<object>(source, OptionsFor(library), globalsType, _assemblyLoader);
        var compilerDiagnostics = script.Compile(cancellationToken);
        var diagnostics = compilerDiagnostics
            .Concat(StaticStateCheck.Check(script.GetCompilation(), cancellationToken))
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .Select(ToDiagnostic)
            .ToImmutableArray();
        return diagnostics.Any(d => d.IsError)
            ? new CompileResult(null, diagnostics)
            : new CompileResult(script.CreateDelegate(cancellationToken), diagnostics);
    }

    internal static ScriptDiagnostic ToDiagnostic(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        var position = span.StartLinePosition;
        return new ScriptDiagnostic(diagnostic.Severity, diagnostic.Id, position.Line + 1, position.Character + 1, diagnostic.GetMessage(),
            string.IsNullOrEmpty(span.Path) ? null : span.Path);
    }

    /// <summary>Behavior gate for <see cref="Core.Runtime.WorldRuntime.BindBehavior"/>.</summary>
    public string? Validate(ObjectSnapshot target, string slot, string source)
    {
        var result = Compile<BehaviorGlobals>(source);
        return result.Succeeded ? null : result.FormatErrors();
    }
}

/// <summary>Loads one shared code library, resolving the extension assemblies it was compiled against.</summary>
internal sealed class LibraryLoadContext(IReadOnlyList<Assembly> extensions) : System.Runtime.Loader.AssemblyLoadContext("shared code", isCollectible: false)
{
    protected override Assembly? Load(AssemblyName assemblyName) =>
        extensions.FirstOrDefault(a => a.GetName().Name == assemblyName.Name);
}
