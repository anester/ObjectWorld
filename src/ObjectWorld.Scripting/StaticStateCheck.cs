using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ObjectWorld.Scripting;

/// <summary>
/// Rejects mutable static state in authored code (Spec 13 §3). Compiled behaviors and shared code are
/// reused by the world and every app instance, so a mutable static would be one value they all see,
/// which breaks the island rule (Spec 12 §6).
/// </summary>
internal static class StaticStateCheck
{
    public const string DiagnosticId = "OW0001";

#pragma warning disable RS2008 // Not an analyzer package, so there are no releases to track.
    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Mutable static state",
        "'{0}' is mutable static state, which every app instance would share. Use const, a static readonly number, text or immutable collection, or keep the value in a Variable object.",
        "ObjectWorld",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);
#pragma warning restore RS2008

    public static IEnumerable<Diagnostic> Check(Compilation compilation, CancellationToken cancellationToken)
    {
        var types = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        if (compilation.ScriptClass is { } script)
            types.Add(script);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot(cancellationToken).DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration, cancellationToken) is { } type)
                    types.Add(type);
            }
        }

        foreach (var type in types.Where(t => t.TypeKind != TypeKind.Enum))
        {
            foreach (var member in type.GetMembers().Where(m => m.IsStatic))
            {
                var offender = member switch
                {
                    IFieldSymbol { IsConst: false } field when !(field.IsReadOnly && IsImmutable(field.Type))
                        => field.AssociatedSymbol ?? field,
                    // A field-like event is a delegate field anyone can add to.
                    IEventSymbol { AddMethod.IsImplicitlyDeclared: true } e => e,
                    _ => null,
                };
                if (offender is not null)
                    yield return Diagnostic.Create(Rule, offender.Locations.FirstOrDefault(), offender.Name);
            }
        }
    }

    private static bool IsImmutable(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Enum)
            return true;
        if (type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String
            or SpecialType.System_DateTime)
            return true;
        if (type is not INamedTypeSymbol named)
            return false;
        if (named.IsTupleType)
            return named.TupleElements.All(e => IsImmutable(e.Type));
        if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            return IsImmutable(named.TypeArguments[0]);
        if (named.ContainingType is not null)
            return false; // e.g. ImmutableList<T>.Builder
        var space = named.ContainingNamespace?.ToDisplayString();
        return space switch
        {
            "System" => named.Name is "DateTimeOffset" or "TimeSpan" or "Guid" or "DateOnly" or "TimeOnly",
            "System.Collections.Immutable" or "System.Collections.Frozen" => named.TypeArguments.All(IsImmutable),
            _ => false,
        };
    }
}
