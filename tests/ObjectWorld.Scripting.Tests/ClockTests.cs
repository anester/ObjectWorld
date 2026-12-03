using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Scripting.Tests;

public sealed class ClockTests : IDisposable
{
    private readonly ScriptingFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void Tick_RunsBehavior_WithUtcTimestamp()
    {
        var clock = _f.World.Create<ClockObject>();
        var label = _f.World.Create<LabelObject>();
        clock.SetReference("out", label);
        clock.SetBehavior(SlotNames.Tick, """World.Get<LabelObject>(Self.GetReference("out")).Text = Event.Timestamp.ToString("O");""");

        _f.Time.Advance(TimeSpan.FromSeconds(1));
        _f.PumpUntil(() => label.Text.StartsWith("2026-12-03T09:00:01"));
        Assert.EndsWith("+00:00", label.Text);
    }

    [Fact]
    public void Ticks_FollowIntervalAndRunningProperties()
    {
        var clock = _f.World.Create<ClockObject>();
        var ticks = 0;
        _f.Session.Clocks.Ticked += (_, _) => ticks++;

        _f.Time.Advance(TimeSpan.FromSeconds(1));
        _f.Dispatcher.RunPending();
        Assert.Equal(1, ticks);

        clock.IntervalMs = 500;
        _f.Time.Advance(TimeSpan.FromMilliseconds(500));
        _f.Dispatcher.RunPending();
        Assert.Equal(2, ticks);

        clock.Running = false;
        _f.Time.Advance(TimeSpan.FromSeconds(5));
        _f.Dispatcher.RunPending();
        Assert.Equal(2, ticks);
        Assert.Empty(_f.Session.Clocks.ActiveClocks);
    }

    [Fact]
    public void UndeliveredTicks_AreCoalesced()
    {
        _f.World.Create<ClockObject>();
        var ticks = 0;
        _f.Session.Clocks.Ticked += (_, _) => ticks++;

        for (var i = 0; i < 10; i++)
            _f.Time.Advance(TimeSpan.FromSeconds(1));
        _f.Dispatcher.RunPending();

        Assert.Equal(1, ticks);
    }

    [Fact]
    public void DeletingClock_StopsItsTimer() // A15 (clock side)
    {
        var clock = _f.World.Create<ClockObject>();
        var ticks = 0;
        _f.Session.Clocks.Ticked += (_, _) => ticks++;
        _f.Time.Advance(TimeSpan.FromSeconds(1));

        _f.World.Delete(clock.Id);
        _f.Dispatcher.RunPending();
        _f.Time.Advance(TimeSpan.FromSeconds(5));
        _f.Dispatcher.RunPending();

        Assert.Equal(0, ticks);
        Assert.Empty(_f.Session.Clocks.ActiveClocks);
    }

    [Fact]
    public void SafeMode_PausesTimers_AndShutdownStopsThem()
    {
        _f.World.Create<ClockObject>();
        Assert.Single(_f.Session.Clocks.ActiveClocks);

        _f.Session.SafeMode = true;
        Assert.Empty(_f.Session.Clocks.ActiveClocks);
        _f.Session.SafeMode = false;
        Assert.Single(_f.Session.Clocks.ActiveClocks);

        _f.World.Close();
        _f.Session.Shutdown(TimeSpan.FromSeconds(5));
        Assert.Empty(_f.Session.Clocks.ActiveClocks);
    }

    [Fact]
    public void SlowTickBehavior_NeverOverlapsItself()
    {
        var clock = _f.World.Create<ClockObject>();
        var counter = _f.World.Create<CounterObject>();
        clock.SetReference("c", counter);
        clock.SetBehavior(SlotNames.Tick, """
            World.Get<CounterObject>(Self.GetReference("c")).Value++;
            await Task.Delay(200);
            """);

        for (var i = 0; i < 5; i++)
        {
            _f.Time.Advance(TimeSpan.FromSeconds(1));
            _f.Dispatcher.RunPending();
        }
        _f.PumpUntil(() => _f.Session.Scheduler.Current is null && counter.Value >= 1);

        Assert.Equal(1, counter.Value);
    }
}
