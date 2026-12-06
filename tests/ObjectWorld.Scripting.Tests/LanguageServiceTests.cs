using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Scripting.Tests;

public class LanguageServiceTests
{
    private readonly ScriptCompiler _compiler = new();

    [Theory]
    [InlineData("Print(Self.Name);")]                  // behavior globals
    [InlineData("var n = 1; n.Foo();")]                // an error
    [InlineData("Selected.Count();")]                  // workspace-only global: an error in a behavior
    [InlineData("int x = 1; await Task.Delay(1);")]   // a warning-free script with await
    public async Task BehaviorDiagnostics_MatchTheCompiler(string source)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<BehaviorGlobals>();
        var expected = _compiler.Compile<BehaviorGlobals>(source).Diagnostics.Select(d => (d.Id, d.Line, d.Column));
        var actual = (await service.GetDiagnosticsAsync(document, source)).Select(d => (d.Id, d.Line, d.Column));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("Selected.Count()")]
    [InlineData("Self.Name")]                          // behavior-only global: an error in the workspace
    [InlineData("World.Objects.Where(o => o.Name.Length > 2).Select(o => o.Id)")]
    public async Task WorkspaceDiagnostics_MatchTheCompiler(string source)
    {
        using var service = new ScriptLanguageService(_compiler);
        var document = service.Open<WorkspaceGlobals>();
        var expected = _compiler.Compile<WorkspaceGlobals>(source).Diagnostics.Select(d => (d.Id, d.Line, d.Column));
        var actual = (await service.GetDiagnosticsAsync(document, source)).Select(d => (d.Id, d.Line, d.Column));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task EachEditor_HasItsOwnDocument_AndClosingRemovesIt()
    {
        using var service = new ScriptLanguageService(_compiler);
        var a = service.Open<BehaviorGlobals>();
        var b = service.Open<BehaviorGlobals>();
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, service.OpenCount);

        // Requests don't change the workspace, so they can run side by side.
        var results = await Task.WhenAll(
            service.GetDiagnosticsAsync(a, "Self.Nope();"),
            service.GetDiagnosticsAsync(b, "Print(1);"));
        Assert.Contains(results[0], d => d.IsError);
        Assert.Empty(results[1]);

        service.Close(a);
        Assert.Equal(1, service.OpenCount);
        Assert.Throws<InvalidOperationException>(() => service.WithText(a, ""));
    }

    [Fact]
    public async Task WarmUp_LeavesNothingOpen_AndHonorsCancellation()
    {
        using var service = new ScriptLanguageService(_compiler);
        await service.WarmUpAsync();
        Assert.Equal(0, service.OpenCount);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.WarmUpAsync(new CancellationToken(canceled: true)));
    }
}
