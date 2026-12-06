using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;

namespace ObjectWorld.Scripting.Language;

/// <summary>An open editor's script document. Each editor gets its own.</summary>
public sealed record ScriptDocument(DocumentId Id, Type GlobalsType);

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
    public Document WithText(ScriptDocument document, string text) =>
        _workspace.CurrentSolution.WithDocumentText(document.Id, SourceText.From(text)).GetDocument(document.Id)
        ?? throw new InvalidOperationException("The script document is not open.");

    /// <summary>Errors and warnings for <paramref name="text"/>, as the compiler reports them.</summary>
    public async Task<ImmutableArray<ScriptDiagnostic>> GetDiagnosticsAsync(ScriptDocument document, string text, CancellationToken cancellationToken = default)
    {
        var model = await WithText(document, text).GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
        return model is null ? [] :
        [
            .. model.GetDiagnostics(cancellationToken: cancellationToken)
                .Where(d => d.Severity >= DiagnosticSeverity.Warning)
                .Select(ScriptCompiler.ToDiagnostic),
        ];
    }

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
