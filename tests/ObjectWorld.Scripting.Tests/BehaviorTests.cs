using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting.Tests;

public sealed class BehaviorTests : IDisposable
{
    /// <summary>The spec's §5.3 example, verbatim. This is the core end-to-end fixture.</summary>
    private const string CounterExample = """"
        var count = World.Create<CounterObject>("Count");
        var label = World.Create<LabelObject>("CountLabel");
        label.Text = "0";
        label.X = 40;
        label.Y = 40;

        var button = World.Create<ButtonObject>("Increment");
        button.Text = "Click me";
        button.X = 40;
        button.Y = 90;
        button.SetReference("counter", count.Id);
        button.SetReference("label", label.Id);
        button.SetBehavior("Click", """
            var counter = World.Get<CounterObject>(Self.GetReference("counter"));
            var label = World.Get<LabelObject>(Self.GetReference("label"));
            counter.Value++;
            label.Text = counter.Value.ToString();
            """);
        """";

    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    private ButtonObject Button => _f.World.Find<ButtonObject>("Increment");
    private CounterObject Counter => _f.World.Find<CounterObject>("Count");
    private LabelObject Label => _f.World.Find<LabelObject>("CountLabel");

    [Fact]
    public async Task CounterExample_ClickIncrementsAndUpdatesLabel() // A04
    {
        await _f.RunOkAsync(CounterExample);

        _f.RaiseAndWait(Button.Id, SlotNames.Click);
        Assert.Equal(1, Counter.Value);
        Assert.Equal("1", Label.Text);

        _f.RaiseAndWait(Button.Id, SlotNames.Click);
        Assert.Equal(2, Counter.Value);
        Assert.Equal("2", Label.Text);
    }

    [Fact]
    public async Task LiveEdit_AppliesToNextClick_WithoutResettingState() // A05
    {
        await _f.RunOkAsync(CounterExample);
        _f.RaiseAndWait(Button.Id, SlotNames.Click);
        var counterId = Counter.Id;

        await _f.RunOkAsync(""""
            World.Find("Increment").SetBehavior("Click", """
                var counter = World.Get<CounterObject>(Self.GetReference("counter"));
                counter.Value += 10;
                World.Get<LabelObject>(Self.GetReference("label")).Text = counter.Value.ToString();
                """);
            """");
        _f.RaiseAndWait(Button.Id, SlotNames.Click);

        Assert.Equal(counterId, Counter.Id);
        Assert.Equal(11, Counter.Value);
        Assert.Equal("11", Label.Text);
    }

    [Fact]
    public async Task InvalidBehavior_IsRejected_AndLastValidOneKeepsWorking() // A06
    {
        await _f.RunOkAsync(CounterExample);

        var result = await _f.RunAsync("""World.Find("Increment").SetBehavior("Click", "counter.Value++ oops");""");

        var error = Assert.IsType<BehaviorCompilationException>(result.Exception);
        Assert.Contains("(1,", error.Diagnostics);
        _f.RaiseAndWait(Button.Id, SlotNames.Click);
        Assert.Equal(1, Counter.Value);
    }

    [Fact]
    public async Task RenamingTargets_DoesNotBreakIdWiring() // A11
    {
        await _f.RunOkAsync(CounterExample);
        Counter.Name = "Renamed counter";
        Label.Name = "Renamed label";

        _f.RaiseAndWait(Button.Id, SlotNames.Click);

        Assert.Equal(1, _f.World.Find<CounterObject>("Renamed counter").Value);
        Assert.Equal("1", _f.World.Find<LabelObject>("Renamed label").Text);
    }

    [Fact]
    public void ThrowingBehavior_IsLogged_ThenDisabledAfterRepeatedFailures() // A07
    {
        var button = _f.World.Create<ButtonObject>("Bad");
        button.SetBehavior(SlotNames.Click, "throw new InvalidOperationException(\"nope\");");

        _f.RaiseAndWait(button.Id, SlotNames.Click);
        var entry = _f.World.Diagnostics.Entries.Last(e => e.Severity == DiagnosticSeverity.Error);
        Assert.Equal(button.Id, entry.ObjectId);
        Assert.Equal(SlotNames.Click, entry.Slot);
        Assert.Contains("nope", entry.ExceptionSummary);
        Assert.True(button.GetBehavior(SlotNames.Click)!.Enabled);

        _f.RaiseAndWait(button.Id, SlotNames.Click);
        _f.RaiseAndWait(button.Id, SlotNames.Click);
        _f.PumpUntil(() => button.GetBehavior(SlotNames.Click)!.Enabled == false);
    }

    [Fact]
    public void BehaviorThatNoLongerCompiles_IsDisabledAndLogged()
    {
        // Bypass the compile gate, as a world loaded from disk would.
        var button = _f.World.Create<ButtonObject>();
        _f.World.ExecuteOrThrow(new BindBehaviorCommand(button.Id, SlotNames.Click, "not valid"));

        _f.RaiseAndWait(button.Id, SlotNames.Click);
        _f.PumpUntil(() => button.GetBehavior(SlotNames.Click)!.Enabled == false);
        Assert.Contains(_f.World.Diagnostics.Entries, e => e.Message.Contains("does not compile"));
    }

    [Fact]
    public void RecursiveChangedChain_IsBoundedWithDiagnostic() // A17
    {
        var a = _f.World.Create<TextBoxObject>("A");
        var b = _f.World.Create<TextBoxObject>("B");
        a.ChangeOn = b.ChangeOn = TextChangeModes.Keystroke; // scripted edits fire Changed only in keystroke mode
        a.SetReference("other", b);
        b.SetReference("other", a);
        const string pingPong = """World.Get<TextBoxObject>(Self.GetReference("other")).Text = Event.Text + ".";""";
        a.SetBehavior(SlotNames.Changed, pingPong);
        b.SetBehavior(SlotNames.Changed, pingPong);

        a.Text = "x";
        _f.PumpUntil(() => _f.World.Diagnostics.Entries.Any(e => e.Message.Contains("Event chain exceeded")));
        _f.PumpUntil(() => _f.Session.Scheduler.Current is null);

        // Invocations at depth 0 (from the edit) through MaxChainDepth (8) ran, each appending a dot;
        // A's behavior runs at even depths, so the final (depth 8) write landed on B.
        Assert.Equal(1 + 8, _f.Session.Behaviors.CompletedInvocations);
        Assert.Equal("x" + new string('.', 9), b.Text);
        Assert.Equal("x" + new string('.', 8), a.Text);
    }

    [Fact]
    public async Task ClosingBehaviors_CanCancel() // Spec 10 §4
    {
        var window = _f.World.Create<WindowObject>();
        Assert.False(await _f.Session.Behaviors.RaiseCancellableAsync(window.Id, SlotNames.Closing)); // nothing bound

        window.SetBehavior(SlotNames.Closing, "Event.Cancel = World.Get<WindowObject>(Self.Id).Title == \"Keep\";");
        window.Title = "Keep";
        var answer = _f.Session.Behaviors.RaiseCancellableAsync(window.Id, SlotNames.Closing);
        _f.PumpUntil(() => answer.IsCompleted);
        Assert.True(await answer);

        window.Title = "Go";
        answer = _f.Session.Behaviors.RaiseCancellableAsync(window.Id, SlotNames.Closing);
        _f.PumpUntil(() => answer.IsCompleted);
        Assert.False(await answer);
    }

    [Fact]
    public void UntrustedSession_RunsNoAuthoredBehavior() // A14 (runtime side)
    {
        var button = _f.World.Create<ButtonObject>();
        var counter = _f.World.Create<CounterObject>();
        button.SetReference("c", counter);
        button.SetBehavior(SlotNames.Click, """World.Get<CounterObject>(Self.GetReference("c")).Value++;""");

        _f.Session.Trusted = false;
        _f.Session.Behaviors.Raise(button.Id, SlotNames.Click);
        _f.Session.SafeMode = true;
        _f.Session.Trusted = true;
        _f.Session.Behaviors.Raise(button.Id, SlotNames.Click);
        _f.Dispatcher.RunPending();

        Assert.Equal(0, _f.Session.Behaviors.CompletedInvocations);
        Assert.Equal(0, counter.Value);

        _f.Session.SafeMode = false;
        _f.RaiseAndWait(button.Id, SlotNames.Click);
        Assert.Equal(1, counter.Value);
    }

    [Fact]
    public void DisabledSlot_DoesNotRun()
    {
        var button = _f.World.Create<ButtonObject>();
        button.SetBehavior(SlotNames.Click, "Print(1);");
        button.SetBehaviorEnabled(SlotNames.Click, false);

        _f.Session.Behaviors.Raise(button.Id, SlotNames.Click);
        Assert.Null(_f.Session.Scheduler.Current);
        Assert.Equal(0, _f.Session.Behaviors.CompletedInvocations);
    }

    [Fact]
    public void BehaviorPrint_GoesToDiagnostics()
    {
        var button = _f.World.Create<ButtonObject>("Talker");
        button.SetBehavior(SlotNames.Click, "Print($\"hello from {Self.Name} via {Event.Slot}\");");

        _f.RaiseAndWait(button.Id, SlotNames.Click);
        Assert.Contains(_f.World.Diagnostics.Entries, e => e.Message == "Print: hello from Talker via Click" && e.ObjectId == button.Id);
    }

    [Fact]
    public void ScriptedTextChange_FiresChanged_InKeystrokeMode() // worlds from before Spec 2
    {
        var box = _f.World.Create<TextBoxObject>();
        box.ChangeOn = TextChangeModes.Keystroke;
        var mirror = _f.World.Create<LabelObject>();
        box.SetReference("mirror", mirror);
        box.SetBehavior(SlotNames.Changed, """World.Get<LabelObject>(Self.GetReference("mirror")).Text = Event.Text!.ToUpperInvariant();""");

        box.Text = "hello";
        _f.PumpUntil(() => mirror.Text == "HELLO");
    }

    [Fact]
    public void CommitTextBox_ScriptedChangeDoesNotFire_CommittedEventFillsText() // Spec 2 §3
    {
        var box = _f.World.Create<TextBoxObject>();
        Assert.Equal(TextChangeModes.Commit, box.ChangeOn);
        var mirror = _f.World.Create<LabelObject>();
        box.SetReference("mirror", mirror);
        box.SetBehavior(SlotNames.Changed, """World.Get<LabelObject>(Self.GetReference("mirror")).Text = Event.Text + "/" + Event.Data!.AsString();""");

        box.Text = "scripted";
        _f.Dispatcher.RunPending();
        Assert.Null(_f.Session.Scheduler.Current);
        Assert.Equal(0, _f.Session.Behaviors.CompletedInvocations);

        // What the view does on commit: raise Changed with the text as data.
        _f.Session.Behaviors.Events.Raise(box.Id, SlotNames.Changed, WorldValue.Of("typed"));
        _f.PumpUntil(() => mirror.Text == "typed/typed");
    }
}

/// <summary>The CancelAfter budget covers the behavior body only, not time spent queued or compiling.</summary>
public sealed class BehaviorBudgetTests : IDisposable
{
    private readonly ScriptingFixture _f = new(options: new BehaviorEngineOptions { CancelAfter = TimeSpan.FromMilliseconds(300) });

    public void Dispose() => _f.Dispose();

    [Fact]
    public void TimeInTheQueue_DoesNotCountAgainstTheBudget()
    {
        var button = _f.World.Create<ButtonObject>("B");
        button.SetBehavior(SlotNames.Click, """
            CancellationToken.ThrowIfCancellationRequested();
            World.Get<ButtonObject>(Self.Id).Text = "ran";
            """);
        _f.Dispatcher.RunPending();

        // Fill every worker slot for longer than the budget, then click.
        using var release = new ManualResetEventSlim();
        var blockers = Enumerable.Range(0, 16)
            .Select(i => _f.Session.Scheduler.TryEnqueue($"block {i}", _ => Task.Run(() => release.Wait(TimeSpan.FromSeconds(10)))))
            .ToList();
        Assert.All(blockers, Assert.NotNull);
        _f.Session.Behaviors.Raise(button.Id, SlotNames.Click);
        Thread.Sleep(600);
        release.Set();

        _f.PumpUntil(() => button.Text == "ran");
    }
}
