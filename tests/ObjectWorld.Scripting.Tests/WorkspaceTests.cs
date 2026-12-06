using ObjectWorld.Core.Handles;

namespace ObjectWorld.Scripting.Tests;

public sealed class WorkspaceTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task CreatedObject_IsLiveImmediately() // A01 (runtime side)
    {
        var result = await _f.RunOkAsync("""
            var b = World.Create<ButtonObject>("Go");
            b.Text = "Go!";
            b.X = 10;
            b.Id
            """);

        var button = _f.World.Find<ButtonObject>("Go");
        Assert.Equal(button.Id, result.ReturnValue);
        Assert.Equal("Go!", button.Text);
        Assert.Equal(_f.World.DesktopId, button.ParentId);
    }

    [Fact]
    public async Task Print_AndSelected_AreAvailable()
    {
        var note = _f.World.Create<NoteObject>("N");
        var result = await _f.RunAsync("Print(Selected!.Name); Print(null); 6 * 7", note.Id);

        Assert.Equal(WorkspaceOutcome.Completed, result.Outcome);
        Assert.Equal(["N", "null"], _f.Output);
        Assert.Equal(42, result.ReturnValue);
    }

    [Fact]
    public async Task CompileError_DoesNotExecute()
    {
        var result = await _f.RunAsync("World.Create<LabelObject>(\"X\");\nthis is not C#");

        Assert.Equal(WorkspaceOutcome.CompileFailed, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.IsError && d.Line == 2);
        Assert.Empty(_f.World.FindAll("X"));
    }

    [Fact]
    public async Task Exception_KeepsEarlierSideEffects()
    {
        var result = await _f.RunAsync("""
            World.Create<LabelObject>("Before");
            throw new InvalidOperationException("boom");
            """);

        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.Equal("boom", result.Exception!.Message);
        Assert.Single(_f.World.FindAll("Before"));
    }

    [Fact]
    public async Task InvalidWrite_SurfacesAsException()
    {
        var result = await _f.RunAsync("World.Create<LabelObject>().Width = -1;");

        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.IsType<Core.WorldCommandException>(result.Exception);
    }

    [Fact]
    public async Task CooperativeCancellation_IsObserved_AndStatusResets() // A19
    {
        using var cts = new CancellationTokenSource();
        var task = _f.Session.Workspace.RunAsync("""
            World.Create<CounterObject>("Started");
            while (true)
            {
                CancellationToken.ThrowIfCancellationRequested();
                await Task.Delay(5);
            }
            """, null, _ => { }, cts.Token);

        _f.PumpUntil(() => _f.World.FindAll("Started").Count == 1);
        Assert.NotNull(_f.Session.Scheduler.Current);
        cts.Cancel();
        _f.PumpUntil(() => task.IsCompleted);

        var result = await task;
        Assert.Equal(WorkspaceOutcome.Canceled, result.Outcome);
        _f.PumpUntil(() => _f.Session.Scheduler.Current is null);
        Assert.Single(_f.World.FindAll("Started"));
    }

    [Fact]
    public async Task EachRun_HasFreshScriptState()
    {
        await _f.RunOkAsync("var leftover = 1;");
        var result = await _f.RunAsync("leftover");

        Assert.Equal(WorkspaceOutcome.CompileFailed, result.Outcome);
    }

    [Fact]
    public async Task ClosedWorld_RejectsScriptWrites_NoCrossWorldMutation() // A15 (script side)
    {
        var task = _f.Session.Workspace.RunAsync("""
            var label = World.Create<LabelObject>("Doomed");
            while (!CancellationToken.IsCancellationRequested) await Task.Delay(5);
            label.Text = "written after close";
            """, null, _ => { });
        _f.PumpUntil(() => _f.World.FindAll("Doomed").Count == 1);

        _f.World.Close();
        Assert.True(_f.Session.Shutdown(TimeSpan.FromSeconds(10)));

        var result = await task;
        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.IsType<Core.WorldClosedException>(result.Exception);
    }
}

/// <summary>Spec 5 §7: the read-only <c>Help</c> global.</summary>
public sealed class ScriptHelpTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public ScriptHelpTests() =>
        _f.Session.Help = new ScriptHelp(
            (query, max) => [.. Enumerable.Range(1, 50).Select(i => new HelpSearchHit($"t/{i}", $"Topic {i} about {query}", "snippet")).Take(max)],
            id => id == "t/1" ? "# Topic 1" : null);

    public void Dispose() => _f.Dispose();

    [Fact]
    public async Task Workspace_CanSearchAndRead()
    {
        await _f.RunOkAsync("""
            var hits = Help.Search("clock", 3);
            Print(hits.Count);
            Print(hits[0].Title);
            Print(Help.Get("t/1"));
            Print(Help.Get("missing") ?? "none");
            Print(Help.Search("", 5).Count);
            Print(Help.Search("x", 500).Count);
            """);
        Assert.Equal(["3", "Topic 1 about clock", "# Topic 1", "none", "0", "50"], _f.Output);
    }

    [Fact]
    public void Behavior_CanSearch()
    {
        var button = _f.World.Create<Core.Handles.ButtonObject>("B");
        button.SetBehavior("Click", """World.Get<ButtonObject>(Self.Id).Text = Help.Search("tabs", 1)[0].Id;""");
        _f.Dispatcher.RunPending();
        _f.RaiseAndWait(button.Id, "Click");
        Assert.Equal("t/1", button.Text);
    }

    [Fact]
    public void WithoutHelp_TheGlobalIsEmpty()
    {
        Assert.Empty(ScriptHelp.None.Search("anything"));
        Assert.Null(ScriptHelp.None.Get("start/welcome"));
    }
}
