using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 13: code files compile to a library that scripts use, and that an edit replaces.</summary>
public class SharedLibraryTests
{
    private readonly ScriptCompiler _compiler = new();

    private static CodeFile Money(string body) =>
        new("Money", $"public static class Money {{ public static string Format(decimal value) => {body}; }}");

    private async Task<string> Run(string source, SharedLibrary? library)
    {
        var compiled = _compiler.Compile<WorkspaceGlobals>(source, library: library);
        Assert.True(compiled.Succeeded, compiled.FormatErrors());
        var printed = new List<object?>();
        await compiled.Runner!(new WorkspaceGlobals(null!, null, printed.Add, default), default);
        return string.Join(",", printed);
    }

    private SharedLibrary Build(params CodeFile[] files)
    {
        var result = _compiler.CompileLibrary(files);
        Assert.True(result.Succeeded, result.FormatErrors());
        return result.Library!;
    }

    [Fact]
    public async Task ScriptsUseTheLibrary_AndAnEditReplacesIt()
    {
        var first = Build(Money("\"v1 \" + value"));
        const string script = "Print(Money.Format(5m));";
        Assert.Equal("v1 5", await Run(script, first));

        var second = Build(Money("\"v2 \" + value"));
        Assert.Equal("v2 5", await Run(script, second));

        // Undoing the edit gives the same library again.
        Assert.Same(first, Build(Money("\"v1 \" + value")));
        Assert.Equal("v1 5", await Run(script, first));
    }

    [Fact]
    public async Task FilesSeeEachOther_AndScriptsCanUseEveryKindOfType()
    {
        var library = Build(
            new CodeFile("Shapes", """
                public record Size(int Width, int Height);
                public struct Pair { public int A; }
                public interface IShape { int Area { get; } }
                public enum Kind { Square }
                public class Square(Size size) : IShape { public int Area => size.Width * size.Height; }
                """),
            new CodeFile("Extensions", "public static class Extensions { public static string Describe(this IShape shape) => $\"area {shape.Area}\"; }"));

        Assert.Equal("area 6", await Run("Print(new Square(new Size(2, 3)).Describe());", library));
    }

    [Fact]
    public async Task GlobalUsingStatic_MakesMethodsCallableBare()
    {
        var library = Build(
            new CodeFile("Usings", "global using static Money;"),
            Money("\"$\" + value"));

        Assert.Equal("$5", await Run("Print(Format(5m));", library));
    }

    [Fact]
    public void ScriptsCompiledWithoutTheLibraryDontSeeIt()
    {
        var library = Build(Money("\"\""));
        Assert.True(_compiler.Compile<BehaviorGlobals>("Money.Format(1);", library: library).Succeeded);

        Assert.False(_compiler.Compile<BehaviorGlobals>("Money.Format(1);").Succeeded);
    }

    [Theory]
    [InlineData("public static class A { public static void Go() => Print(1); }")]
    [InlineData("public static class A { public static object Go() => World; }")]
    [InlineData("public static class A { public static object Go() => Self; }")]
    [InlineData("public static void Go() { }")]
    [InlineData("var x = 1;")]
    public void SharedCodeHasNoScriptGlobalsOrBareStatements(string source)
    {
        Assert.False(_compiler.CompileLibrary([new CodeFile("A", source)]).Succeeded);
    }

    [Fact]
    public void ErrorsNameTheFileAndLine()
    {
        var result = _compiler.CompileLibrary([new CodeFile("Good", "public class G { }"), new CodeFile("Bad", "public class B\n{\n    int X => y;\n}")]);

        Assert.Null(result.Library);
        var error = Assert.Single(result.Diagnostics, d => d.IsError);
        Assert.Equal(("Bad", 3), (error.File, error.Line));
    }

    [Fact]
    public void MutableStaticsAreRejected()
    {
        var result = _compiler.CompileLibrary([new CodeFile("A", "public static class A { public static int Count; }")]);

        Assert.Contains(result.Diagnostics, d => d.Id == "OW0001" && d.File == "A");
    }

    [Fact]
    public void SharedCodeCanTakeWorldObjectsAsParameters()
    {
        Build(new CodeFile("Orders", """
            public static class Orders
            {
                public static void ShowTotal(ObjectHandle label, decimal total) => label.Name = total.ToString();
                public static int Count(ObjectWorld.Core.Runtime.IWorldRuntime world) => world.GetHashCode();
            }
            """));
    }

    [Fact]
    public void NoFilesMeansNoLibrary()
    {
        var result = _compiler.CompileLibrary([]);

        Assert.True(result.Succeeded);
        Assert.Null(result.Library);
    }
}
