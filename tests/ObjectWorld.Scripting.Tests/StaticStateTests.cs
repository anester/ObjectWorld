namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 13 §3: compiled code is shared between app instances, so it keeps no mutable statics.</summary>
public class StaticStateTests
{
    private static readonly ScriptCompiler Compiler = new();

    [Theory]
    [InlineData("class Counter { public static int Value; } Counter.Value++;")]
    [InlineData("class Counter { public static int Value { get; set; } } Counter.Value++;")]
    [InlineData("class Cache { public static readonly List<int> Items = new(); } Cache.Items.Add(1);")]
    [InlineData("class Cache { public static readonly int[] Items = new int[1]; } Cache.Items[0]++;")]
    [InlineData("class Cache { public static List<int> Items { get; } = new(); } Cache.Items.Add(1);")]
    [InlineData("class Bus { public static event Action Fired; public static void Go() => Fired?.Invoke(); } Bus.Go();")]
    [InlineData("class Outer { public class Inner { static string _last; public static void Set() => _last = \"x\"; } } Outer.Inner.Set();")]
    [InlineData("struct S { public static object Value; } S.Value = 1;")]
    [InlineData("static int count = 0; count++;")]
    public void MutableStaticsAreCompileErrors(string source)
    {
        var result = Compiler.Compile<BehaviorGlobals>(source);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Id == "OW0001");
    }

    [Theory]
    [InlineData("class C { public const int Max = 3; } Print(C.Max);")]
    [InlineData("class C { public static readonly string Name = \"a\"; public static readonly decimal Rate = 1.5m; } Print(C.Name);")]
    [InlineData("class C { public static int Max { get; } = 3; public static int Twice => Max * 2; } Print(C.Twice);")]
    [InlineData("class C { public static readonly System.Collections.Immutable.ImmutableArray<string> Days = [\"Mon\"]; } Print(C.Days.Length);")]
    [InlineData("class C { public static readonly TimeSpan? Wait = null; public static readonly DayOfWeek First = DayOfWeek.Monday; } Print(C.First);")]
    [InlineData("enum Color { Red, Green } record Point(int X, int Y); Print(new Point(1, 2));")]
    [InlineData("var count = 0; Func<int, int> f = x => x + 1; Print(f(count));")]
    public void ImmutableStaticsAndOrdinaryCodeCompile(string source)
    {
        var result = Compiler.Compile<BehaviorGlobals>(source);

        Assert.True(result.Succeeded, result.FormatErrors());
    }

    [Fact]
    public void TheWorkspaceFollowsTheSameRule()
    {
        var result = Compiler.Compile<WorkspaceGlobals>("class Counter { public static int Value; }");

        Assert.False(result.Succeeded);
    }
}
