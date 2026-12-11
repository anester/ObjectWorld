using ObjectWorld.Core.Runtime;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 13.4: completion, squiggles and hover for shared code and in scripts that use it.</summary>
public sealed class SharedCodeLanguageTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private readonly ScriptLanguageService _service = new(Compiler);

    private static readonly CodeFile Money = new("Money", "public static class Money { public static string Format(decimal value) => value.ToString(); }");

    public void Dispose() => _service.Dispose();

    private static async Task<IEnumerable<string>> Complete(ScriptLanguageService service, ScriptDocument document, string text) =>
        (await service.GetCompletionsAsync(document, text, text.Length, '.')).Items.Select(i => i.DisplayText);

    [Fact]
    public async Task ScriptsCompleteAndCheckAgainstTheLibrary()
    {
        var document = _service.Open<BehaviorGlobals>();
        Assert.NotEmpty(await _service.GetDiagnosticsAsync(document, "Money.Format(1);"));

        var library = Compiler.CompileLibrary([Money, new CodeFile("U", "global using static Money;")]).Library;
        _service.Library = () => library;

        Assert.Empty(await _service.GetDiagnosticsAsync(document, "Money.Format(1); Format(2);"));
        Assert.Contains("Format", await Complete(_service, document, "Money."));
    }

    [Fact]
    public async Task ACodeFileSeesTheOtherFiles_ButNoScriptGlobals()
    {
        var document = _service.OpenCodeFile(() => [Money]);

        Assert.Empty(await _service.GetDiagnosticsAsync(document, "public static class A { public static string B() => Money.Format(1); }"));
        Assert.Contains("Format", await Complete(_service, document, "public static class A { public static string B() => Money."));
        Assert.Contains(await _service.GetDiagnosticsAsync(document, "public static class A { public static object B() => World; }"), d => d.IsError);
    }

    [Fact]
    public async Task MutableStaticsAreMarked_InCodeFilesAndScripts()
    {
        var code = _service.OpenCodeFile(() => []);
        var script = _service.Open<WorkspaceGlobals>();
        const string source = "public class A { public static int B; }";

        var marker = Assert.Single(await _service.GetMarkersAsync(code, source));
        Assert.Equal(("OW0001", source.IndexOf("B;")), (marker.Id, marker.Start));
        Assert.Contains(await _service.GetMarkersAsync(script, source), m => m.Id == "OW0001");
    }
}
