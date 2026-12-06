using System.Collections.Immutable;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ObjectWorld.Scripting.Language;

/// <summary>One overload: <c>Prefix</c> + parameters joined by ", " + <c>)</c>, with its XML summary.</summary>
public sealed record ScriptSignature(string Prefix, ImmutableArray<string> Parameters, string Summary, ImmutableArray<string> ParameterDocs);

/// <summary>Signature help at a caret: the overloads, the one to show first and the argument the caret is in.</summary>
public sealed record ScriptSignatureHelp(ImmutableArray<ScriptSignature> Signatures, int Selected, int ArgumentIndex, int ListStart);

internal static class SignatureHelpBuilder
{
    /// <summary>Signature help for the argument list around <paramref name="caret"/>, or null outside one.</summary>
    public static async Task<ScriptSignatureHelp?> BuildAsync(Document document, int caret, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
            return null;
        var token = root.FindToken(Math.Max(0, caret - 1));
        var list = token.Parent?.AncestorsAndSelf().OfType<ArgumentListSyntax>().FirstOrDefault(a =>
            caret > a.OpenParenToken.SpanStart && (a.CloseParenToken.IsMissing || caret <= a.CloseParenToken.SpanStart));
        if (list is null)
            return null;

        IMethodSymbol[] methods;
        ISymbol? chosen;
        switch (list.Parent)
        {
            case InvocationExpressionSyntax invocation:
                methods = [.. model.GetMemberGroup(invocation.Expression, cancellationToken).OfType<IMethodSymbol>()];
                chosen = model.GetSymbolInfo(invocation, cancellationToken).Symbol;
                break;
            case BaseObjectCreationExpressionSyntax creation:
                methods = model.GetTypeInfo(creation, cancellationToken).Type is INamedTypeSymbol type ? [.. type.InstanceConstructors] : [];
                chosen = model.GetSymbolInfo(creation, cancellationToken).Symbol;
                break;
            default:
                return null;
        }
        if (methods.Length == 0)
            return null;

        var argument = list.Arguments.GetSeparators().Count(s => s.SpanStart < caret);
        var selected = Array.FindIndex(methods, m => SymbolEqualityComparer.Default.Equals(m.OriginalDefinition, chosen?.OriginalDefinition));
        if (selected < 0)
            selected = Math.Max(0, Array.FindIndex(methods, m => m.Parameters.Length > argument || m.Parameters.LastOrDefault()?.IsParams == true));
        var position = list.SpanStart;
        return new ScriptSignatureHelp([.. methods.Select(m => Describe(m, model, position))], selected, argument, list.OpenParenToken.SpanStart);
    }

    private static ScriptSignature Describe(IMethodSymbol method, SemanticModel model, int position)
    {
        var name = method.MethodKind == MethodKind.Constructor
            ? method.ContainingType.ToMinimalDisplayString(model, position)
            : $"{method.ReturnType.ToMinimalDisplayString(model, position)} {method.ContainingType.Name}.{method.Name}";
        if (method.IsGenericMethod)
            name += $"<{string.Join(", ", method.TypeArguments.Select(t => t.ToMinimalDisplayString(model, position)))}>";
        var docs = Docs(method);
        return new ScriptSignature(name + "(",
            [.. method.Parameters.Select(p => p.ToMinimalDisplayString(model, position, SymbolDisplayFormat.MinimallyQualifiedFormat
                .WithParameterOptions(SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeDefaultValue)))],
            docs.Summary,
            [.. method.Parameters.Select(p => docs.Params.GetValueOrDefault(p.Name, ""))]);
    }

    /// <summary>The summary and parameter docs from the symbol's XML comment, as plain text.</summary>
    private static (string Summary, Dictionary<string, string> Params) Docs(ISymbol symbol)
    {
        var xml = symbol.GetDocumentationCommentXml();
        var result = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(xml))
            return ("", result);
        try
        {
            var element = XElement.Parse(xml);
            foreach (var p in element.Elements("param"))
                result[(string?)p.Attribute("name") ?? ""] = Plain(p);
            return (element.Element("summary") is { } summary ? Plain(summary) : "", result);
        }
        catch (System.Xml.XmlException)
        {
            return ("", result);
        }
    }

    private static string Plain(XElement element) => string.Join(" ", element.DescendantNodes().Select(n => n switch
    {
        XText t => t.Value,
        XElement { Name.LocalName: "see" or "paramref" or "typeparamref" } e => ((string?)e.Attribute("cref") ?? (string?)e.Attribute("name") ?? "").Split(':', '.').Last(),
        _ => "",
    }).Where(s => s.Length > 0)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is var words ? string.Join(' ', words) : "";
}
