using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 13.3: a session compiles the world's code files and its scripts use them.</summary>
public sealed class SharedCodeSessionTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    private static CodeFile Greeting(string text) =>
        new("Greeting", $"public static class Greeting {{ public static string Text() => \"{text}\"; }}");

    private static readonly CodeFile Broken = new("Greeting", "public static class Greeting { oops }");

    private void SetCode(params CodeFile[] files) => _f.World.ExecuteOrThrow(new SetCodeFilesCommand(files));

    private ObjectId Button(string name, string click)
    {
        var id = _f.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, name)).ObjectId!.Value;
        _f.World.ExecuteOrThrow(new BindBehaviorCommand(id, SlotNames.Click, click));
        return id;
    }

    private IEnumerable<string> Messages => _f.World.Diagnostics.Entries.Select(e => e.Message);

    [Fact]
    public async Task WorkspaceAndBehaviorsUseTheCode_AndSeeEdits()
    {
        SetCode(Greeting("hello"));
        await _f.RunOkAsync("Print(Greeting.Text());");
        var button = Button("Greet", "World.Get(Self.Id).Name = Greeting.Text();");
        _f.RaiseAndWait(button, SlotNames.Click);
        Assert.Equal("hello", _f.World.GetSnapshot(button).Name);

        SetCode(Greeting("bonjour"));
        _f.RaiseAndWait(button, SlotNames.Click);

        Assert.Equal("bonjour", _f.World.GetSnapshot(button).Name);
        Assert.Equal(["hello"], _f.Output);
    }

    [Fact]
    public async Task AnEditWithErrors_KeepsTheLastGoodVersion()
    {
        SetCode(Greeting("good"));
        SetCode(Broken);

        Assert.False(_f.Session.SharedCode.LastBuild.Succeeded);
        await _f.RunOkAsync("Print(Greeting.Text());");
        Assert.Equal(["good"], _f.Output);
        Assert.Contains(Messages, m => m.Contains("last good version is still in use"));
    }

    [Fact]
    public void WithNoGoodVersion_ScriptsSayWhy_AndBehaviorsStayEnabled()
    {
        SetCode(Greeting("x"));
        var button = Button("Greet", "Print(Greeting.Text());");
        using var reopened = new ScriptingFixtureWorld(_f.World, Broken);

        var result = reopened.Session.SharedCode.Compile<WorkspaceGlobals>("Greeting.Text()");

        Assert.False(result.Succeeded);
        Assert.StartsWith("Shared code has errors, so it isn't available", result.Diagnostics[0].Message);
        reopened.RaiseAndWait(button);
        Assert.True(reopened.World.GetSnapshot(button).Behaviors[SlotNames.Click].Enabled);
    }

    [Fact]
    public void AnUntrustedWorldDoesNotLoadTheCode()
    {
        using var untrusted = new ScriptingFixture(trusted: false);
        untrusted.World.ExecuteOrThrow(new SetCodeFilesCommand([Greeting("x")]));

        Assert.Null(untrusted.Session.SharedCode.Library);
        var result = untrusted.Session.SharedCode.Compile<WorkspaceGlobals>("Greeting.Text()");
        Assert.Contains("until the world is trusted", result.Diagnostics[0].Message);

        untrusted.Session.Trusted = true;
        Assert.NotNull(untrusted.Session.SharedCode.Library);
    }

    [Fact]
    public void AnEditListsTheBehaviorsItBroke_IncludingThoseInApps()
    {
        SetCode(Greeting("x"));
        var button = Button("Greet", "Print(Greeting.Text());");
        Button("Unrelated", "Print(1);");
        var app = _f.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.App, "Greeter")).ObjectId!.Value;
        var document = _f.World.GetSnapshot(app).App!;
        var inner = WorldRuntime.Restore(document.World, _f.Dispatcher, _f.World.Types);
        var innerButton = inner.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Go")).ObjectId!.Value;
        inner.ExecuteOrThrow(new BindBehaviorCommand(innerButton, SlotNames.Click, "Print(Greeting.Text());"));
        _f.World.ExecuteOrThrow(new SetAppDocumentCommand(app, document with { World = inner.CaptureSnapshot() }));

        SetCode(new CodeFile("Greeting", "public static class Greeting { public static string Renamed() => \"\"; }"));

        var broken = _f.Session.SharedCode.Broken;
        Assert.Equal(["Greet, Click", "Greeter › Go, Click"], broken.Select(b => b.Where));
        Assert.Equal([button, app], broken.Select(b => b.ObjectId));
        Assert.Contains(Messages, m => m.StartsWith("This change to shared code broke Greet, Click"));

        SetCode(Greeting("x"));
        Assert.Empty(_f.Session.SharedCode.Broken);
    }

    [Fact]
    public void RemovingEveryFile_RemovesTheLibrary()
    {
        SetCode(Greeting("x"));
        SetCode();

        Assert.Null(_f.Session.SharedCode.Library);
        Assert.Null(_f.Session.SharedCode.Unavailable);
    }

    /// <summary>A world opened from a snapshot whose code is replaced before any session sees it.</summary>
    private sealed class ScriptingFixtureWorld : IDisposable
    {
        private readonly Core.Threading.ManualDispatcher _dispatcher = new();

        public ScriptingFixtureWorld(WorldRuntime original, CodeFile code)
        {
            var snapshot = original.CaptureSnapshot();
            var root = snapshot.Root with { Code = [code] };
            World = WorldRuntime.Restore(snapshot with { Objects = snapshot.Objects.SetItem(root.Id, root) }, _dispatcher, original.Types);
            Session = new ScriptingSession(World, new ScriptCompiler(), trusted: true);
        }

        public WorldRuntime World { get; }
        public ScriptingSession Session { get; }

        public void RaiseAndWait(ObjectId target)
        {
            Session.Behaviors.Raise(target, SlotNames.Click);
            Assert.True(_dispatcher.RunUntil(() => Session.Behaviors.CompletedInvocations > 0, ScriptingFixture.Timeout));
        }

        public void Dispose()
        {
            World.Close();
            Session.Shutdown(TimeSpan.FromSeconds(5));
        }
    }
}
