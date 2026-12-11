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

public sealed record ScriptDiagnostic(DiagnosticSeverity Severity, string Id, int Line, int Column, string Message)
{
    public bool IsError => Severity == DiagnosticSeverity.Error;

    public override string ToString() => $"({Line},{Column}): {Severity.ToString().ToLowerInvariant()} {Id}: {Message}";
}

public sealed record CompileResult(ScriptRunner<object>? Runner, ImmutableArray<ScriptDiagnostic> Diagnostics)
{
    public bool Succeeded => Runner is not null;

    public string FormatErrors() => string.Join(Environment.NewLine, Diagnostics.Where(d => d.IsError));
}

/// <summary>
/// Compiles C# script source against a globals type. Successful runners are cached by
/// (globals type, source), never by invocation state, so live edits pick up new source while
/// repeated invocations reuse compiled code.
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
    private readonly ConcurrentDictionary<(Type Globals, string Source), Lazy<CompileResult>> _cache = new();

    /// <param name="extensionAssemblies">
    /// Extension assemblies scripts may use. They are referenced at compile time, and at run time the
    /// script resolves them to these already-loaded instances (in their extension load contexts)
    /// instead of loading second copies, so their types are the same types the host sees.
    /// </param>
    /// <param name="extensionImports">Namespaces extensions ask to have imported by default.</param>
    public ScriptCompiler(IEnumerable<Assembly>? extensionAssemblies = null, IEnumerable<string>? extensionImports = null)
    {
        var extensions = extensionAssemblies?.ToList() ?? [];
        foreach (var assembly in extensions)
            _assemblyLoader.RegisterDependency(assembly);

        _options = ScriptOptions.Default
            .AddReferences(typeof(ObjectHandle).Assembly, typeof(ScriptCompiler).Assembly, typeof(Enumerable).Assembly, typeof(Extensibility.Data.DataResult).Assembly)
            .AddReferences(extensions)
            .WithImports([.. DefaultImports, .. extensionImports ?? []]);
    }

    public int CachedCount => _cache.Count;

    /// <summary>
    /// The compilation the compiler would build for <paramref name="source"/> with these globals: its
    /// references, usings and parse options are what <see cref="Language.ScriptLanguageService"/> uses,
    /// so completion can't disagree with the compiler.
    /// </summary>
    public Compilation CreateCompilation(Type globalsType, string source = "") =>
        CSharpScript.Create<object>(source, _options, globalsType, _assemblyLoader).GetCompilation();

    public CompileResult Compile<TGlobals>(string source, CancellationToken cancellationToken = default)
    {
        if (_cache.Count >= MaxCacheEntries)
            _cache.Clear();
        var lazy = _cache.GetOrAdd((typeof(TGlobals), source),
            key => new Lazy<CompileResult>(() => CompileUncached(key.Source, typeof(TGlobals), cancellationToken)));
        var result = lazy.Value;
        // Do not keep failures: the next attempt after a fix uses different source anyway.
        if (!result.Succeeded)
            _cache.TryRemove(new((typeof(TGlobals), source), lazy));
        return result;
    }

    private CompileResult CompileUncached(string source, Type globalsType, CancellationToken cancellationToken)
    {
        var script = CSharpScript.Create<object>(source, _options, globalsType, _assemblyLoader);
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
        var position = diagnostic.Location.GetLineSpan().StartLinePosition;
        return new ScriptDiagnostic(diagnostic.Severity, diagnostic.Id, position.Line + 1, position.Character + 1, diagnostic.GetMessage());
    }

    /// <summary>Behavior gate for <see cref="Core.Runtime.WorldRuntime.BindBehavior"/>.</summary>
    public string? Validate(ObjectSnapshot target, string slot, string source)
    {
        var result = Compile<BehaviorGlobals>(source);
        return result.Succeeded ? null : result.FormatErrors();
    }
}
