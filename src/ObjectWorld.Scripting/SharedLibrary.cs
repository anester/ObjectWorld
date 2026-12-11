using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <summary>A world's code files compiled into one in-memory assembly that scripts compile against.</summary>
/// <param name="Hash">Identifies the source; part of the script compile cache key.</param>
/// <param name="Imports">The files' <c>global using</c> directives, which scripts get too.</param>
public sealed record SharedLibrary(string Hash, Assembly Assembly, MetadataReference Reference, ImmutableArray<string> Imports);

/// <param name="Library">Null if there were errors, or if there was no code to compile.</param>
public sealed record LibraryResult(SharedLibrary? Library, ImmutableArray<ScriptDiagnostic> Diagnostics)
{
    public static readonly LibraryResult Empty = new(null, []);

    public bool Succeeded => !Diagnostics.Any(d => d.IsError);

    public string FormatErrors() => string.Join(Environment.NewLine, Diagnostics.Where(d => d.IsError));
}

/// <summary>
/// Compiles shared code. Each distinct source is a separate assembly, so replacing the library after an
/// edit never collides with the old one; scripts compiled against the old one keep working until they're
/// compiled again. Old assemblies stay loaded until the process ends.
/// </summary>
internal static class SharedLibraryBuilder
{
    internal static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    public static string HashOf(IReadOnlyList<CodeFile> files)
    {
        var text = new StringBuilder();
        // Lengths keep ("ab", "c") and ("a", "bc") apart.
        foreach (var file in files)
            text.Append(file.Name.Length).Append(':').Append(file.Name).Append(file.Source.Length).Append(':').Append(file.Source);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }

    /// <summary>The compilation for <paramref name="files"/>; each file's tree has the file's name as its path.</summary>
    public static CSharpCompilation CreateCompilation(
        IReadOnlyList<CodeFile> files, string assemblyName, IEnumerable<MetadataReference> references, IEnumerable<string> imports,
        CancellationToken cancellationToken)
    {
        // The same imports scripts get, as a tree of its own so line numbers in the files are untouched.
        var usings = string.Concat(imports.Select(i => $"global using global::{i};\n"));
        var trees = files
            .Select(f => CSharpSyntaxTree.ParseText(f.Source, ParseOptions, f.Name, Encoding.UTF8, cancellationToken))
            .Prepend(CSharpSyntaxTree.ParseText(usings, ParseOptions, "", Encoding.UTF8, cancellationToken));
        return CSharpCompilation.Create(assemblyName, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
    }

    /// <summary>The namespaces and types the files' <c>global using</c> directives name. Aliases are left out.</summary>
    public static ImmutableArray<string> GlobalUsings(Compilation compilation) =>
    [
        .. compilation.SyntaxTrees
            .Where(t => t.FilePath.Length > 0)
            .SelectMany(t => ((CompilationUnitSyntax)t.GetRoot()).Usings)
            .Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) && u.Alias is null && u.Name is not null)
            .Select(u => u.Name!.ToString().Replace("global::", ""))
            .Distinct(),
    ];
}
