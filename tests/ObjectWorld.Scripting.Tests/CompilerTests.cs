namespace ObjectWorld.Scripting.Tests;

public class CompilerTests
{
    private readonly ScriptCompiler _compiler = new();

    [Fact]
    public void ValidSource_Compiles_AndIsCached()
    {
        var first = _compiler.Compile<BehaviorGlobals>("var x = 1 + 1;");
        var second = _compiler.Compile<BehaviorGlobals>("var x = 1 + 1;");

        Assert.True(first.Succeeded);
        Assert.Same(first, second);
        Assert.Equal(1, _compiler.CachedCount);
    }

    [Fact]
    public void InvalidSource_ReportsLineAndColumn()
    {
        var result = _compiler.Compile<BehaviorGlobals>("var a = 1;\nvar b = ;");

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Diagnostics, d => d.IsError);
        Assert.Equal(2, error.Line);
        Assert.Equal(9, error.Column);
        Assert.StartsWith("CS", error.Id);
        Assert.Contains("(2,9): error", result.FormatErrors());
        Assert.Equal(0, _compiler.CachedCount);
    }

    [Fact]
    public void GlobalsAreTypedPerContext()
    {
        Assert.True(_compiler.Compile<BehaviorGlobals>("Print(Self.Id); Print(Event.Slot);").Succeeded);
        Assert.False(_compiler.Compile<WorkspaceGlobals>("Print(Self.Id);").Succeeded);
        Assert.True(_compiler.Compile<WorkspaceGlobals>("Print(Selected?.Id); World.Create<LabelObject>();").Succeeded);
    }

    [Fact]
    public void RuntimeInternals_AreNotImportedByDefault() =>
        Assert.False(_compiler.Compile<WorkspaceGlobals>("var c = new CreateObjectCommand(\"label\");").Succeeded);

    [Fact]
    public void ACancelledCompile_IsNotRemembered()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => _compiler.Compile<BehaviorGlobals>("var later = 1;", cancelled.Token));

        Assert.True(_compiler.Compile<BehaviorGlobals>("var later = 1;").Succeeded);
    }
}
