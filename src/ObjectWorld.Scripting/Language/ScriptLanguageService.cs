using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting.Language;

/// <summary>A diagnostic placed in the editor text: offset, length (at least 1 where the text allows), severity and message.</summary>
public sealed record ScriptMarker(int Start, int Length, bool IsError, string Id, string Message);

/// <summary>An open editor's script document. Each editor gets its own.</summary>
/// <param name="GlobalsType">The script's globals; <see cref="CodeFile"/> for a shared code file, which has none.</param>
public sealed record ScriptDocument(DocumentId Id, Type GlobalsType)
{
    /// <summary>For a shared code file: the world's other files, which it can use.</summary>
    internal Func<IReadOnlyList<CodeFile>>? OtherFiles { get; init; }
}

/// <summary>
/// The Roslyn side of IntelliSense (spec 4 §2): an <see cref="AdhocWorkspace"/> with one script
/// document per open editor. Projects are built from <see cref="ScriptCompiler.CreateCompilation"/>,
/// so references (extensions included), usings, parse options and the globals type match the
/// compiler exactly. Requests carry the editor's text; the service never reads the world. Solutions are
/// immutable, so requests run concurrently on any thread; only opening a document takes a lock.
/// </summary>
public sealed class ScriptLanguageService : IDisposable
{
    private readonly ScriptCompiler _compiler;
    private readonly AdhocWorkspace _workspace = new(MefHostServices.DefaultHost);
    private readonly ConcurrentDictionary<Type, Lazy<ProjectInfo>> _setups = new();
    private readonly Lock _gate = new();
    private int _count;

    public ScriptLanguageService(ScriptCompiler compiler) => _compiler = compiler;

    /// <summary>The shared code library scripts can use right now (Spec 13), if any. Asked on every request.</summary>
    public Func<SharedLibrary?> Library { get; set; } = () => null;

    /// <summary>The documents currently open.</summary>
    public int OpenCount => _workspace.CurrentSolution.ProjectIds.Count;

    /// <summary>Adds a document for a new editor. <typeparamref name="TGlobals"/> is <c>BehaviorGlobals</c> or <c>WorkspaceGlobals</c>.</summary>
    public ScriptDocument Open<TGlobals>() => Open(typeof(TGlobals));

    public ScriptDocument Open(Type globalsType)
    {
        var setup = _setups.GetOrAdd(globalsType, type => new Lazy<ProjectInfo>(() => CreateSetup(type))).Value;
        lock (_gate)
        {
            var name = $"Script{++_count}";
            var project = ProjectInfo.Create(ProjectId.CreateNewId(name), VersionStamp.Create(), name, name, LanguageNames.CSharp,
                isSubmission: true, compilationOptions: setup.CompilationOptions, parseOptions: setup.ParseOptions,
                metadataReferences: setup.MetadataReferences, hostObjectType: globalsType);
            var document = DocumentInfo.Create(DocumentId.CreateNewId(project.Id, name), name + ".csx",
                sourceCodeKind: SourceCodeKind.Script, loader: TextLoader.From(TextAndVersion.Create(SourceText.From(""), VersionStamp.Create())));
            var solution = _workspace.CurrentSolution.AddProject(project.WithDocuments([document]));
            if (!_workspace.TryApplyChanges(solution))
                throw new InvalidOperationException("The script workspace changed while a document was being opened.");
            return new ScriptDocument(document.Id, globalsType);
        }
    }

    /// <summary>Adds a document for an editor of a shared code file: ordinary C#, compiled with the other files.</summary>
    /// <param name="otherFiles">The world's other code files as they are now. Asked on every request, on any thread.</param>
    public ScriptDocument OpenCodeFile(Func<IReadOnlyList<CodeFile>> otherFiles)
    {
        var compilation = SharedLibraryBuilder.CreateCompilation([], "SharedCode",
            _compiler.CreateCompilation(typeof(BehaviorGlobals)).References, _compiler.Imports, default);
        lock (_gate)
        {
            var name = $"Code{++_count}";
            var id = ProjectId.CreateNewId(name);
            var project = ProjectInfo.Create(id, VersionStamp.Create(), name, name, LanguageNames.CSharp,
                compilationOptions: compilation.Options, parseOptions: SharedLibraryBuilder.ParseOptions,
                metadataReferences: compilation.References);
            DocumentInfo Document(string documentName, SourceText text) => DocumentInfo.Create(DocumentId.CreateNewId(id, documentName), documentName,
                loader: TextLoader.From(TextAndVersion.Create(text, VersionStamp.Create())));
            var edited = Document(name + ".cs", SourceText.From(""));
            var usings = Document("Usings.cs", compilation.SyntaxTrees.Single().GetText());
            if (!_workspace.TryApplyChanges(_workspace.CurrentSolution.AddProject(project.WithDocuments([edited, usings]))))
                throw new InvalidOperationException("The script workspace changed while a document was being opened.");
            return new ScriptDocument(edited.Id, typeof(CodeFile)) { OtherFiles = otherFiles };
        }
    }

    /// <summary>Removes an editor's document.</summary>
    public void Close(ScriptDocument document)
    {
        lock (_gate)
        {
            if (_workspace.CurrentSolution.GetProject(document.Id.ProjectId) is { } project)
                _workspace.TryApplyChanges(_workspace.CurrentSolution.RemoveProject(project.Id));
        }
    }

    /// <summary>The Roslyn document for <paramref name="document"/> holding <paramref name="text"/> (not applied to the workspace).</summary>
    public Document WithText(ScriptDocument document, string text)
    {
        var solution = _workspace.CurrentSolution.WithDocumentText(document.Id, SourceText.From(text));
        var id = document.Id.ProjectId;
        if (solution.GetProject(id) is not { } project)
            throw new InvalidOperationException("The script document is not open.");
        if (document.OtherFiles is { } others)
        {
            foreach (var file in others())
                solution = solution.AddDocument(DocumentId.CreateNewId(id), file.Name, SourceText.From(file.Source));
        }
        else if (Library() is { } library)
        {
            solution = solution.AddMetadataReference(id, library.Reference);
            if (!library.Imports.IsEmpty && project.CompilationOptions is CSharpCompilationOptions options)
                solution = solution.WithProjectCompilationOptions(id, options.WithUsings(options.Usings.AddRange(library.Imports)));
        }
        return solution.GetDocument(document.Id) ?? throw new InvalidOperationException("The script document is not open.");
    }

    /// <summary>Errors and warnings for <paramref name="text"/>, as the compiler reports them.</summary>
    public async Task<ImmutableArray<ScriptDiagnostic>> GetDiagnosticsAsync(ScriptDocument document, string text, CancellationToken cancellationToken = default)
    {
        var model = await WithText(document, text).GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        return model is null ? [] : [.. Diagnostics(model, cancellationToken).Select(d => ScriptCompiler.ToDiagnostic(d) with { File = null })];
    }

    /// <summary>What the compiler would say about this document: its errors and warnings, mutable statics included.</summary>
    private static IEnumerable<Diagnostic> Diagnostics(SemanticModel model, CancellationToken cancellationToken) =>
        model.GetDiagnostics(cancellationToken: cancellationToken)
            .Concat(StaticStateCheck.Check(model.Compilation, cancellationToken).Where(d => d.Location.SourceTree == model.SyntaxTree))
            .Where(d => d.Severity >= DiagnosticSeverity.Warning);

    /// <summary>Errors and warnings for <paramref name="text"/> with their spans, for squiggles (same filter as the compiler).</summary>
    public async Task<ImmutableArray<ScriptMarker>> GetMarkersAsync(ScriptDocument document, string text, CancellationToken cancellationToken = default)
    {
        var model = await WithText(document, text).GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        if (model is null)
            return [];
        return
        [
            .. Diagnostics(model, cancellationToken)
                .Where(d => d.Location.IsInSource)
                .Select(d =>
                {
                    var span = d.Location.SourceSpan;
                    // A zero-width span (e.g. a missing ';') marks the character before it, so it can be seen.
                    var start = span.Length == 0 && span.Start > 0 && span.Start >= text.Length ? span.Start - 1 : span.Start;
                    var length = Math.Max(span.Length, Math.Min(1, text.Length - start));
                    return new ScriptMarker(start, length, d.Severity == DiagnosticSeverity.Error, d.Id, d.GetMessage());
                }),
        ];
    }

    /// <summary>
    /// True when typing <paramref name="typed"/> just before <paramref name="caret"/> should open the
    /// completion list (Roslyn's rules: <c>.</c>, the first letter of an identifier, and so on).
    /// </summary>
    public bool ShouldTrigger(ScriptDocument document, string text, int caret, char typed)
    {
        var doc = WithText(document, text);
        if (typed == '"' && WorldCompletion.OpensString(CSharpSyntaxTree.ParseText(text, (CSharpParseOptions?)doc.Project.ParseOptions).GetRoot(), caret, typed))
            return true; // an opening quote: the world-aware list may apply (spec 4 §7)
        var service = CompletionService.GetService(doc);
        return service is not null && service.ShouldTriggerCompletion(SourceText.From(text), caret, ScriptCompletionKinds.Trigger(typed));
    }

    /// <summary>
    /// The completion list at <paramref name="caret"/>. <paramref name="typed"/> is the character just
    /// typed, or null for Ctrl+Space. Items come in Roslyn's order; the editor filters them as you type.
    /// Inside a string passed to a parameter marked with a completion attribute (e.g.
    /// <c>World.Find("…")</c>), the list holds names from <paramref name="world"/> instead (spec 4 §7).
    /// </summary>
    public async Task<ScriptCompletionList> GetCompletionsAsync(ScriptDocument document, string text, int caret, char? typed = null,
        CancellationToken cancellationToken = default, WorldCompletionContext? world = null)
    {
        var doc = WithText(document, text);
        if (world is not null && await WorldCompletion.GetAsync(doc, caret, world, cancellationToken).ConfigureAwait(false) is { } names)
            return names;
        if (CompletionService.GetService(doc) is not { } service)
            return ScriptCompletionList.Empty;
        var list = await service.GetCompletionsAsync(doc, caret, ScriptCompletionKinds.Trigger(typed), cancellationToken: cancellationToken).ConfigureAwait(false);
        var span = ScriptCompletionKinds.Clamp(list.Span, text.Length);
        return new ScriptCompletionList(span.Start, span.Length,
        [
            .. list.ItemsList.Select(i => new ScriptCompletionItem(i.DisplayTextPrefix + i.DisplayText + i.DisplayTextSuffix,
                i.FilterText, i.SortText, ScriptCompletionKinds.From(i.Tags), i.InlineDescription, i)),
        ]);
    }

    /// <summary>The selected item's description: its signature plus the XML summary, as plain text.</summary>
    public async Task<string> GetDescriptionAsync(ScriptDocument document, string text, ScriptCompletionItem item, CancellationToken cancellationToken = default)
    {
        if (WorldCompletion.Owns(item.Item))
            return item.Item.Properties[WorldCompletion.DescriptionKey];
        var doc = WithText(document, text);
        if (CompletionService.GetService(doc) is not { } service)
            return "";
        var description = await service.GetDescriptionAsync(doc, item.Item, cancellationToken).ConfigureAwait(false);
        return description?.Text ?? "";
    }

    /// <summary>The text change accepting <paramref name="item"/> makes (usually its name over the typed word).</summary>
    public async Task<(int Start, int Length, string NewText)> GetChangeAsync(ScriptDocument document, string text, ScriptCompletionItem item, CancellationToken cancellationToken = default)
    {
        if (WorldCompletion.Owns(item.Item))
            return WorldCompletion.Change(item.Item, text.Length);
        var doc = WithText(document, text);
        var service = CompletionService.GetService(doc) ?? throw new InvalidOperationException("No completion service.");
        var change = await service.GetChangeAsync(doc, item.Item, cancellationToken: cancellationToken).ConfigureAwait(false);
        var span = ScriptCompletionKinds.Clamp(change.TextChange.Span, text.Length);
        return (span.Start, span.Length, change.TextChange.NewText ?? "");
    }

    /// <summary>Hover info for the identifier at <paramref name="offset"/>, or null.</summary>
    public Task<ScriptQuickInfo?> GetQuickInfoAsync(ScriptDocument document, string text, int offset, CancellationToken cancellationToken = default) =>
        SignatureHelpBuilder.QuickInfoAsync(WithText(document, text), offset, cancellationToken);

    /// <summary>Signature help for the argument list around <paramref name="caret"/>, or null outside one.</summary>
    public Task<ScriptSignatureHelp?> GetSignatureHelpAsync(ScriptDocument document, string text, int caret, CancellationToken cancellationToken = default) =>
        SignatureHelpBuilder.BuildAsync(WithText(document, text), caret, cancellationToken);

    /// <summary>
    /// Builds both globals setups and binds a small script, so the first real request is quick. Call
    /// it in the background when a world opens; it never needs the UI thread.
    /// </summary>
    public Task WarmUpAsync(CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        foreach (var type in new[] { typeof(WorkspaceGlobals), typeof(BehaviorGlobals) })
        {
            var document = Open(type);
            try
            {
                await GetDiagnosticsAsync(document, "World.ToString();", cancellationToken).ConfigureAwait(false);
                await GetCompletionsAsync(document, "World.", 6, '.', cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Close(document);
            }
        }
    }, cancellationToken);

    private ProjectInfo CreateSetup(Type globalsType)
    {
        var compilation = _compiler.CreateCompilation(globalsType);
        var parse = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions
                    ?? new CSharpParseOptions(kind: SourceCodeKind.Script);
        return ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "setup", "setup", LanguageNames.CSharp,
            compilationOptions: compilation.Options, parseOptions: parse, metadataReferences: compilation.References);
    }

    public void Dispose() => _workspace.Dispose();
}
