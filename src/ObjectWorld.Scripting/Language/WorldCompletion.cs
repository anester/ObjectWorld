using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Tags;
using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting.Language;

/// <summary>
/// What the world-aware completion (spec 4 §7) may know about the world: an immutable snapshot, the
/// type and handle registries, secret <b>names</b>, and the object <c>Self</c>/<c>Selected</c> stands
/// for in this editor. The shell builds it on the UI thread and passes it in with the request.
/// </summary>
/// <param name="Files">What the <c>Files</c> global can use when that isn't the world's own files: in an app, those of the world it is in.</param>
/// <param name="Mounts">The mounts that the world, or the app, declares.</param>
public sealed record WorldCompletionContext(
    WorldSnapshot World,
    TypeRegistry Types,
    HandleRegistry Handles,
    IReadOnlyList<string> SecretNames,
    ObjectId? Self = null,
    FileTree? Files = null,
    IReadOnlyList<string>? Mounts = null);

/// <summary>
/// Completion inside string literals whose parameter carries <see cref="WorldObjectNameAttribute"/>,
/// <see cref="PropertyKeyAttribute"/>, <see cref="SecretNameAttribute"/> or
/// <see cref="CompletionNamesAttribute"/>. It reads only syntax, the semantic model and the context.
/// </summary>
internal static class WorldCompletion
{
    /// <summary>More paths than this aren't listed; a list that long helps nobody.</summary>
    private const int MaxPaths = 5000;

    internal const string Marker = "ow.world";
    internal const string InsertKey = "InsertionText"; // what the editor inserts on accept
    internal const string StartKey = "ow.start";
    internal const string EndKey = "ow.end";
    internal const string DescriptionKey = "ow.description";

    private static readonly string WorldObjectName = typeof(WorldObjectNameAttribute).FullName!;
    private static readonly string WorldFilePath = typeof(WorldFilePathAttribute).FullName!;
    private static readonly string PropertyKey = typeof(PropertyKeyAttribute).FullName!;
    private static readonly string SecretName = typeof(SecretNameAttribute).FullName!;
    private static readonly string CompletionNames = typeof(CompletionNamesAttribute).FullName!;
    private static readonly string CompletionValues = typeof(CompletionValuesAttribute).FullName!;

    // Object names per world revision, so typing in a big world doesn't rescan it on every key.
    private static readonly ConditionalWeakTable<WorldSnapshot, ObjectSnapshot[]> Named = new();
    private static readonly ConcurrentDictionary<string, Type?> Sources = new(StringComparer.Ordinal);

    /// <summary>The string literal token whose contents hold <paramref name="caret"/>, or null.</summary>
    internal static SyntaxToken? StringAt(SyntaxNode root, int caret)
    {
        if (caret <= 0)
            return null;
        var token = root.FindToken(caret - 1);
        if (!token.IsKind(SyntaxKind.StringLiteralToken))
            return null;
        var (start, end) = ContentSpan(token);
        return caret >= start && caret <= end ? token : null;
    }

    /// <summary>True when <paramref name="typed"/> opened a string, so the list may open at once.</summary>
    internal static bool OpensString(SyntaxNode root, int caret, char typed) =>
        typed == '"' && StringAt(root, caret) is { } token && caret == ContentSpan(token).Start;

    internal static async Task<ScriptCompletionList?> GetAsync(Document document, int caret, WorldCompletionContext world, CancellationToken cancellationToken)
    {
        var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is not null && StringAt(root, caret) is { } assigned
            && assigned.Parent is LiteralExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } value && assignment.Right == value)
            return await AssignedValuesAsync(document, assigned, assignment, cancellationToken).ConfigureAwait(false);
        if (root is not null && StringAt(root, caret) is { } key
            && key.Parent is LiteralExpressionSyntax { Parent: ArgumentSyntax { Parent: BracketedArgumentListSyntax { Parent: ElementAccessExpressionSyntax access } } })
            return await MountNamesAsync(document, key, access, world, cancellationToken).ConfigureAwait(false);
        if (root is null || StringAt(root, caret) is not { } token
            || token.Parent is not LiteralExpressionSyntax literal
            || literal.Parent is not ArgumentSyntax argument
            || argument.Parent is not ArgumentListSyntax { Parent: InvocationExpressionSyntax invocation } arguments)
            return null;
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null)
            return null;

        var info = model.GetSymbolInfo(invocation, cancellationToken);
        var candidates = info.Symbol is IMethodSymbol bound ? [bound] : info.CandidateSymbols.OfType<IMethodSymbol>();
        var position = arguments.Arguments.IndexOf(argument);
        foreach (var method in candidates)
        {
            var parameter = argument.NameColon is { } named
                ? method.Parameters.FirstOrDefault(p => p.Name == named.Name.Identifier.ValueText)
                : position < method.Parameters.Length ? method.Parameters[position] : null;
            if (parameter is null)
                continue;
            var names = Names(parameter, method, invocation, model, world, cancellationToken);
            if (names is null)
                continue;
            var (start, end) = ContentSpan(token);
            var verbatim = token.Text.StartsWith('@');
            return new ScriptCompletionList(start, end - start,
            [
                .. names.DistinctBy(n => n.Name).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Select(n => Item(n, verbatim, start, end)),
            ]);
        }
        return null;
    }

    /// <summary><c>Mounts["…"]</c>: the names that are declared.</summary>
    private static async Task<ScriptCompletionList?> MountNamesAsync(Document document, SyntaxToken token, ElementAccessExpressionSyntax access, WorldCompletionContext world, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (world.Mounts is not { } mounts || model?.GetTypeInfo(access.Expression, cancellationToken).Type?.ToDisplayString() != typeof(ScriptMounts).FullName)
            return null;
        var (start, end) = ContentSpan(token);
        var verbatim = token.Text.StartsWith('@');
        return new ScriptCompletionList(start, end - start, [.. mounts.Order(StringComparer.OrdinalIgnoreCase).Select(n => Item(new CompletionName(n, "mount"), verbatim, start, end))]);
    }

    /// <summary><c>obj.Dock = "…"</c>: the values a <see cref="CompletionValuesAttribute"/> property accepts.</summary>
    private static async Task<ScriptCompletionList?> AssignedValuesAsync(Document document, SyntaxToken token, AssignmentExpressionSyntax assignment, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model?.GetSymbolInfo(assignment.Left, cancellationToken).Symbol is not IPropertySymbol property || Values(property.GetAttributes()) is not { } names)
            return null;
        var (start, end) = ContentSpan(token);
        var verbatim = token.Text.StartsWith('@');
        return new ScriptCompletionList(start, end - start, [.. names.Select(n => Item(n, verbatim, start, end))]);
    }

    private static List<CompletionName>? Values(IEnumerable<AttributeData> attributes) =>
        attributes.FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == CompletionValues) is { ConstructorArguments: [{ Kind: TypedConstantKind.Array } values] }
            ? [.. values.Values.Select(v => v.Value as string).OfType<string>().Select(v => new CompletionName(v, "value"))]
            : null;

    private static IEnumerable<CompletionName>? Names(IParameterSymbol parameter, IMethodSymbol method, InvocationExpressionSyntax invocation,
        SemanticModel model, WorldCompletionContext world, CancellationToken cancellationToken)
    {
        foreach (var attribute in parameter.GetAttributes())
        {
            var name = attribute.AttributeClass?.ToDisplayString();
            if (name == WorldObjectName)
                return ObjectNames(world, method.TypeArguments.FirstOrDefault());
            if (name == SecretName)
                return world.SecretNames.Select(n => new CompletionName(n, "secret"));
            if (name == WorldFilePath)
                return FilePaths(Receiver(invocation) is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Files" } ? world.World.Files : world.Files ?? world.World.Files);
            if (name == PropertyKey)
                return PropertyKeys(world, Receiver(invocation), model, cancellationToken);
            if (name == CompletionValues)
                return Values([attribute]);
            if (name == CompletionNames && attribute.ConstructorArguments is [{ Value: INamedTypeSymbol source }])
                return SourceNames(source, Receiver(invocation), model, world, cancellationToken);
        }
        return null;
    }

    private static ExpressionSyntax? Receiver(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax access ? access.Expression : null;

    private static IEnumerable<CompletionName> ObjectNames(WorldCompletionContext world, ITypeSymbol? handleType)
    {
        var named = Named.GetValue(world.World, w => [.. w.Objects.Values.Where(o => !string.IsNullOrEmpty(o.Name))]);
        foreach (var o in named)
        {
            if (handleType is null || IsHandleOf(world, o.TypeKey, handleType))
                yield return new CompletionName(o.Name!, Describe(world, o.TypeKey));
        }
    }

    /// <summary>The paths of files and folders that aren't in the recycle bin.</summary>
    private static IEnumerable<CompletionName> FilePaths(FileTree files) =>
        files.Entries.Values.Where(e => !files.IsDeleted(e.Id)).Select(e => new CompletionName(files.PathOf(e.Id), e.IsFolder ? "folder" : "file")).Take(MaxPaths);

    private static string Describe(WorldCompletionContext world, string typeKey) =>
        world.Types.TryGet(typeKey, out var type) ? $"{type.DisplayName} ({typeKey})" : typeKey;

    /// <summary>True when objects of <paramref name="typeKey"/> get a handle assignable to <paramref name="handleType"/>.</summary>
    private static bool IsHandleOf(WorldCompletionContext world, string typeKey, ITypeSymbol handleType)
    {
        var wanted = handleType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "", StringComparison.Ordinal);
        for (var t = world.Handles.TryGetHandleType(typeKey, out var h) ? h : typeof(ObjectHandle); t is not null; t = t.BaseType)
        {
            if (t.FullName == wanted)
                return true;
        }
        return false;
    }

    private static IEnumerable<CompletionName>? PropertyKeys(WorldCompletionContext world, ExpressionSyntax? receiver, SemanticModel model, CancellationToken cancellationToken)
    {
        var typeKey = Resolve(receiver, model, world, cancellationToken, 0)?.TypeKey ?? TypeKeyOf(receiver, model, world, cancellationToken);
        if (typeKey is null || !world.Types.TryGet(typeKey, out var type))
            return null;
        return type.Properties.Values.Select(p => new CompletionName(p.Name,
            string.IsNullOrWhiteSpace(p.Description) ? p.Kind.ToString() : $"{p.Kind}: {p.Description}"));
    }

    /// <summary>The type key of the receiver's static handle type, e.g. <c>label</c> for a <c>LabelObject</c>.</summary>
    private static string? TypeKeyOf(ExpressionSyntax? receiver, SemanticModel model, WorldCompletionContext world, CancellationToken cancellationToken)
    {
        if (receiver is null || model.GetTypeInfo(receiver, cancellationToken).Type is not { } type)
            return null;
        var name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "", StringComparison.Ordinal);
        return world.Handles.HandleTypes.FirstOrDefault(p => p.Value.FullName == name).Key;
    }

    private static IEnumerable<CompletionName>? SourceNames(INamedTypeSymbol source, ExpressionSyntax? receiver, SemanticModel model,
        WorldCompletionContext world, CancellationToken cancellationToken)
    {
        if (Resolve(receiver, model, world, cancellationToken, 0) is not { } target || FindType(source) is not { } type
            || !typeof(ICompletionNameSource).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) is null)
            return null;
        try
        {
            return [.. ((ICompletionNameSource)Activator.CreateInstance(type)!).GetNames(target)];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null; // a faulty extension source offers nothing rather than breaking the editor
        }
    }

    private static Type? FindType(INamedTypeSymbol symbol)
    {
        var name = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "", StringComparison.Ordinal);
        var assembly = symbol.ContainingAssembly.Identity.Name;
        return Sources.GetOrAdd($"{name}, {assembly}", _ =>
            AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => a.GetName().Name == assembly)
                .Select(a => a.GetType(name, throwOnError: false))
                .FirstOrDefault(t => t is not null));
    }

    /// <summary>
    /// The object an expression stands for, when the text says so: <c>Self</c>/<c>Selected</c>, a lookup
    /// by a literal name (<c>World.Find&lt;T&gt;("Orders")</c>), or a variable initialized with one.
    /// </summary>
    private static ObjectSnapshot? Resolve(ExpressionSyntax? expression, SemanticModel model, WorldCompletionContext world, CancellationToken cancellationToken, int depth)
    {
        if (expression is null || depth > 8)
            return null;
        switch (expression)
        {
            case ParenthesizedExpressionSyntax p:
                return Resolve(p.Expression, model, world, cancellationToken, depth + 1);
            case CastExpressionSyntax c:
                return Resolve(c.Expression, model, world, cancellationToken, depth + 1);
            case InvocationExpressionSyntax call when call.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax lit }, ..]
                                                      && lit.IsKind(SyntaxKind.StringLiteralExpression):
            {
                var method = model.GetSymbolInfo(call, cancellationToken).Symbol as IMethodSymbol;
                if (method is null || method.Parameters.IsEmpty
                    || !method.Parameters[0].GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == WorldObjectName))
                    return null;
                var name = lit.Token.ValueText;
                var matches = world.World.Objects.Values.Where(o => o.Name == name).Take(2).ToList();
                return matches.Count == 1 ? matches[0] : null;
            }
            case IdentifierNameSyntax id:
            {
                var symbol = model.GetSymbolInfo(id, cancellationToken).Symbol;
                if (symbol is IPropertySymbol { Name: "Self" or "Selected" } global
                    && global.ContainingType.Name is nameof(BehaviorGlobals) or nameof(WorkspaceGlobals))
                    return world.Self is { } self ? world.World.Objects.GetValueOrDefault(self) : null;
                if (symbol is ILocalSymbol or IFieldSymbol
                    && symbol.DeclaringSyntaxReferences is [var reference]
                    && reference.GetSyntax(cancellationToken) is VariableDeclaratorSyntax { Initializer.Value: var value }
                    && reference.SyntaxTree == id.SyntaxTree)
                    return Resolve(value, model, world, cancellationToken, depth + 1);
                return null;
            }
            default:
                return null;
        }
    }

    /// <summary>Start and end of the text between the quotes (the end is the token's end when unterminated).</summary>
    private static (int Start, int End) ContentSpan(SyntaxToken token)
    {
        var text = token.Text;
        var open = text.IndexOf('"') + 1;
        var end = token.Span.End;
        var closed = text.Length > open && text[^1] == '"' && !token.ContainsDiagnostics;
        return (token.SpanStart + open, closed ? end - 1 : end);
    }

    private static ScriptCompletionItem Item(CompletionName name, bool verbatim, int start, int end)
    {
        var description = name.Description ?? "";
        var item = CompletionItem.Create(name.Name, filterText: name.Name, sortText: name.Name,
            properties: ImmutableDictionary<string, string>.Empty
                .Add(Marker, "")
                .Add(InsertKey, Escape(name.Name, verbatim))
                .Add(DescriptionKey, description)
                .Add(StartKey, start.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Add(EndKey, end.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            tags: [WellKnownTags.Constant]);
        // The right-hand column stays short: the part before a ':' (a property's kind), at most 40 characters.
        var inline = description.Split(':')[0];
        return new ScriptCompletionItem(name.Name, name.Name, name.Name, CompletionKind.Field, inline.Length > 40 ? inline[..39] + "…" : inline, item);
    }

    internal static bool Owns(CompletionItem item) => item.Properties.ContainsKey(Marker);

    internal static (int Start, int Length, string NewText) Change(CompletionItem item, int textLength)
    {
        var start = Math.Min(int.Parse(item.Properties[StartKey], System.Globalization.CultureInfo.InvariantCulture), textLength);
        var end = Math.Clamp(int.Parse(item.Properties[EndKey], System.Globalization.CultureInfo.InvariantCulture), start, textLength);
        return (start, end - start, item.Properties[InsertKey]);
    }

    /// <summary>The text that goes between the quotes for <paramref name="name"/>.</summary>
    internal static string Escape(string name, bool verbatim) => verbatim
        ? name.Replace("\"", "\"\"", StringComparison.Ordinal)
        : name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
}
