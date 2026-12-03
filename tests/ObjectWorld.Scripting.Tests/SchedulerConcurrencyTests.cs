using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting.Tests;

/// <summary>E3: awaits yield the script thread; synchronous sections still run one at a time.</summary>
public sealed class SchedulerConcurrencyTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    private ButtonObject Button(string name, string clickSource)
    {
        var button = _f.World.Create<ButtonObject>(name);
        button.SetBehavior(SlotNames.Click, clickSource);
        return button;
    }

    [Fact]
    public void LongAwait_DoesNotBlockOtherBehaviors()
    {
        var slow = _f.World.Create<LabelObject>("Slow");
        var fast = _f.World.Create<LabelObject>("Fast");
        var waitForever = Button("Wait", """
            await Task.Delay(TimeSpan.FromSeconds(30), CancellationToken);
            World.Find<LabelObject>("Slow").Text = "slow done";
            """);
        var quick = Button("Quick", """World.Find<LabelObject>("Fast").Text = "fast done";""");

        _f.Session.Behaviors.Raise(waitForever.Id, SlotNames.Click);
        _f.PumpUntil(() => _f.Session.Scheduler.Running.Count == 1);
        _f.Session.Behaviors.Raise(quick.Id, SlotNames.Click);

        _f.PumpUntil(() => fast.Text == "fast done");
        Assert.Equal("Label", slow.Text);
        // The quick job's bookkeeping finishes just after its last write; the slow one is still awaiting.
        _f.PumpUntil(() => _f.Session.Scheduler.Running.Count == 1);
        Assert.Equal("Click on Wait", _f.Session.Scheduler.Running.Single().Description);
    }

    [Fact]
    public void ScriptCode_AlwaysRunsOnTheScriptThread_EvenAfterAwaits()
    {
        var button = Button("Where", """
            Print(Environment.CurrentManagedThreadId);
            await Task.Delay(10);
            Print(Environment.CurrentManagedThreadId);
            await Task.Run(() => { }); // pool work; the script resumes on its own thread
            Print(Environment.CurrentManagedThreadId);
            """);

        _f.RaiseAndWait(button.Id, SlotNames.Click);

        var threads = _f.World.Diagnostics.Entries.Where(e => e.Message.StartsWith("Print: ")).Select(e => e.Message["Print: ".Length..]).ToList();
        Assert.Equal(3, threads.Count);
        Assert.All(threads, t => Assert.Equal(_f.Session.Scheduler.ScriptThreadId.ToString(), t));
    }

    [Fact]
    public void SynchronousSections_DoNotInterleave()
    {
        var counter = _f.World.Create<CounterObject>("N");
        // Read-modify-write with no await between: lost updates would show if two ran at once.
        var bump = Button("Bump", """
            var c = World.Find<CounterObject>("N");
            for (var i = 0; i < 20; i++) { var v = c.Value; c.Value = v + 1; }
            await Task.Yield();
            for (var i = 0; i < 20; i++) { var v = c.Value; c.Value = v + 1; }
            """);

        var before = _f.Session.Behaviors.CompletedInvocations;
        for (var i = 0; i < 5; i++)
            _f.Session.Behaviors.Raise(bump.Id, SlotNames.Click);
        _f.PumpUntil(() => _f.Session.Behaviors.CompletedInvocations == before + 5);

        Assert.Equal(5 * 40, counter.Value);
    }

    [Fact]
    public async Task InFlightJobs_AreBounded()
    {
        using var scheduler = new ScriptScheduler(capacity: 16, maxConcurrent: 2);
        var release = new TaskCompletionSource();
        var jobs = Enumerable.Range(0, 4).Select(i => scheduler.TryEnqueue($"job {i}", _ => release.Task)!).ToList();

        Assert.True(SpinWait.SpinUntil(() => scheduler.Running.Count == 2, TimeSpan.FromSeconds(5)));
        Thread.Sleep(100);
        Assert.Equal(2, scheduler.Running.Count);

        release.SetResult();
        await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Shutdown_CancelsAwaitingJobs_Promptly()
    {
        var scheduler = new ScriptScheduler();
        var cancelled = false;
        scheduler.TryEnqueue("awaiting", async ct =>
        {
            try { await Task.Delay(TimeSpan.FromMinutes(5), ct); }
            catch (OperationCanceledException) { cancelled = true; }
        });
        Assert.True(SpinWait.SpinUntil(() => scheduler.Running.Count == 1, TimeSpan.FromSeconds(5)));

        var started = DateTime.UtcNow;
        Assert.True(scheduler.Shutdown(TimeSpan.FromSeconds(5)));

        Assert.True(cancelled);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void BlockingScript_StillReportsFailureToStop()
    {
        var scheduler = new ScriptScheduler();
        var stop = new ManualResetEventSlim();
        scheduler.TryEnqueue("blocking", _ => { stop.Wait(); return Task.CompletedTask; });
        Assert.True(SpinWait.SpinUntil(() => scheduler.Running.Count == 1, TimeSpan.FromSeconds(5)));

        Assert.False(scheduler.Shutdown(TimeSpan.FromMilliseconds(200)));
        stop.Set();
    }

    [Fact]
    public void ErrorsInOneJob_DoNotAffectOthers()
    {
        var thrower = Button("Throw", "await Task.Yield(); throw new InvalidOperationException(\"boom\");");
        var label = _f.World.Create<LabelObject>("Ok");
        var fine = Button("Fine", """World.Find<LabelObject>("Ok").Text = "fine";""");

        _f.Session.Behaviors.Raise(thrower.Id, SlotNames.Click);
        _f.Session.Behaviors.Raise(fine.Id, SlotNames.Click);

        _f.PumpUntil(() => label.Text == "fine");
        _f.PumpUntil(() => _f.World.Diagnostics.Entries.Any(e => e.Severity == DiagnosticSeverity.Error && e.ExceptionSummary?.Contains("boom") == true));
    }
}
