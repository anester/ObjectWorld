using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests;

public class RuntimeTests
{
    private readonly WorldRuntime _world = TestWorld.Create();

    // ---- Notifications ----

    [Fact]
    public void ObserverException_IsIsolatedAndLogged()
    {
        var delivered = new List<WorldChangeKind>();
        _world.Changed += (_, _) => throw new InvalidOperationException("observer bug");
        _world.Changed += (_, c) => delivered.Add(c.Kind);

        var result = _world.Execute(new CreateObjectCommand(TypeKeys.Counter));

        Assert.True(result.Succeeded);
        Assert.Equal([WorldChangeKind.Created, WorldChangeKind.ChildrenChanged], delivered);
        var entry = _world.Diagnostics.Entries.First();
        Assert.Equal(DiagnosticSeverity.Error, entry.Severity);
        Assert.Equal(_world.WorldId, entry.WorldId);
        Assert.Contains("observer bug", entry.ExceptionSummary);
    }

    [Fact]
    public void ObserverMutations_AreDeliveredAfterCurrentChanges_InOrder()
    {
        var counter = _world.Execute(new CreateObjectCommand(TypeKeys.Counter)).ObjectId!.Value;
        var label = _world.Execute(new CreateObjectCommand(TypeKeys.Label)).ObjectId!.Value;
        var log = new List<string>();

        // First observer mirrors the counter into the label; second just records order.
        _world.Changed += (_, c) =>
        {
            if (c.ObjectId == counter)
            {
                var value = _world.GetSnapshot(counter).GetProperty(PropertyKeys.Value).AsInt();
                Assert.True(_world.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of(value.ToString()))).Succeeded);
            }
        };
        _world.Changed += (_, c) => log.Add($"{c.ObjectId == counter}:{c.WorldRevision}");

        _world.ExecuteOrThrow(new SetPropertyCommand(counter, PropertyKeys.Value, WorldValue.Of(5L)));

        Assert.Equal("5", _world.GetSnapshot(label).GetProperty(PropertyKeys.Text).AsString());
        Assert.Equal([$"True:{_world.Revision - 1}", $"False:{_world.Revision}"], log);
    }

    [Fact]
    public void RunawayObserverCascade_IsBounded()
    {
        var world = TestWorld.Create(new WorldRuntimeOptions { MaxChangesPerCascade = 50 });
        var counter = world.Execute(new CreateObjectCommand(TypeKeys.Counter)).ObjectId!.Value;
        var notifications = 0;
        world.Changed += (_, c) =>
        {
            notifications++;
            var value = world.GetSnapshot(counter).GetProperty(PropertyKeys.Value).AsInt();
            world.Execute(new SetPropertyCommand(counter, PropertyKeys.Value, WorldValue.Of(value + 1)));
        };

        world.ExecuteOrThrow(new SetPropertyCommand(counter, PropertyKeys.Value, WorldValue.Of(1L)));

        Assert.Equal(50, notifications);
        Assert.Contains(world.Diagnostics.Entries, e => e.Severity == DiagnosticSeverity.Error && e.Message.Contains("cascade"));
    }

    // ---- Dispatcher and threading ----

    [Fact]
    public void Execute_OffOwnerThread_Throws()
    {
        // A dedicated thread, not Task.Run: while awaiting, the test's own pool thread could pick up the
        // work item, which would then run on the owner thread and not throw.
        Exception? ex = null;
        var other = new Thread(() => ex = Record.Exception(() => _world.Execute(new CreateObjectCommand(TypeKeys.Counter))));
        other.Start();
        other.Join();
        Assert.IsType<InvalidOperationException>(ex);
    }

    [Fact]
    public async Task SubmitAsync_FromBackground_RunsWhenDispatcherPumps()
    {
        // Submit from a dedicated thread and join, so this test stays on the dispatcher's owner thread.
        Task<CommandResult>? pending = null;
        var background = new Thread(() => pending = _world.SubmitAsync(new CreateObjectCommand(TypeKeys.Counter, "bg")));
        background.Start();
        background.Join();
        Assert.False(pending!.IsCompleted);
        Assert.Equal(1, _world.QueuedCommandCount);

        _world.ManualDispatcher().RunPending();

        var result = await pending;
        Assert.True(result.Succeeded);
        Assert.Equal("bg", _world.GetSnapshot(result.ObjectId!.Value).Name);
        Assert.Equal(0, _world.QueuedCommandCount);
    }

    [Fact]
    public async Task SubmitAsync_RejectsWhenQueueFull()
    {
        var world = TestWorld.Create(new WorldRuntimeOptions { CommandQueueCapacity = 2 });

        var first = world.SubmitAsync(new CreateObjectCommand(TypeKeys.Counter));
        var second = world.SubmitAsync(new CreateObjectCommand(TypeKeys.Counter));
        var third = await world.SubmitAsync(new CreateObjectCommand(TypeKeys.Counter));

        Assert.False(third.Succeeded);
        Assert.Contains("queue is full", third.Error);
        world.ManualDispatcher().RunPending();
        Assert.True((await first).Succeeded && (await second).Succeeded);
    }

    [Fact]
    public async Task ReadsFromOtherThreads_SeeConsistentSnapshots()
    {
        var counter = _world.Execute(new CreateObjectCommand(TypeKeys.Counter)).ObjectId!.Value;
        var snapshot = await Task.Run(_world.CaptureSnapshot);
        Assert.True(snapshot.Objects.ContainsKey(counter));
    }

    [Fact]
    public void Invoke_FromBackgroundThread_MarshalsToOwner()
    {
        CommandResult? result = null;
        var background = new Thread(() => result = _world.Invoke(new CreateObjectCommand(TypeKeys.Counter, "marshaled")));
        background.Start();

        Assert.True(_world.ManualDispatcher().RunUntil(() => !background.IsAlive, TimeSpan.FromSeconds(10)));
        Assert.True(result!.Succeeded);
        Assert.Equal("marshaled", _world.GetSnapshot(result.ObjectId!.Value).Name);
    }

    [Fact]
    public void Invoke_BlockedWhenWorldCloses_ThrowsWorldClosed()
    {
        Exception? error = null;
        var background = new Thread(() => error = Record.Exception(() => _world.Invoke(new CreateObjectCommand(TypeKeys.Counter))));
        background.Start();
        Assert.True(SpinWait.SpinUntil(() => _world.QueuedCommandCount == 1, TimeSpan.FromSeconds(10)));

        _world.Close();
        background.Join();

        Assert.IsType<WorldClosedException>(error);
    }

    [Fact]
    public void Origin_IsVisibleToObservers_OnlyForItsOwnChanges()
    {
        var counter = _world.Execute(new CreateObjectCommand(TypeKeys.Counter)).ObjectId!.Value;
        var label = _world.Execute(new CreateObjectCommand(TypeKeys.Label)).ObjectId!.Value;
        var seen = new List<(ObjectId, object?)>();
        _world.Changed += (_, c) =>
        {
            seen.Add((c.ObjectId, _world.CurrentOrigin));
            if (c.ObjectId == counter)
                _world.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("follow-up")));
        };

        _world.ExecuteOrThrow(new SetPropertyCommand(counter, PropertyKeys.Value, WorldValue.Of(1L)), origin: "tag");

        Assert.Equal([(counter, "tag"), (label, null)], seen);
        Assert.Null(_world.CurrentOrigin);
    }

    [Fact]
    public void AmbientOrigin_TagsCommandsIssuedThroughHandles()
    {
        var counter = _world.Create<Handles.CounterObject>();
        object? seen = null;
        _world.Changed += (_, _) => seen = _world.CurrentOrigin;

        using (WorldRuntime.BeginOrigin("script"))
            counter.Value = 5;

        Assert.Equal("script", seen);
    }

    // ---- Lifecycle ----

    [Fact]
    public async Task ClosedWorld_RejectsCommandsAndHandles()
    {
        var label = _world.Create<Handles.LabelObject>("L");
        var queued = _world.SubmitAsync(new CreateObjectCommand(TypeKeys.Counter));

        _world.Close();
        _world.ManualDispatcher().RunPending();

        Assert.False(_world.Execute(new CreateObjectCommand(TypeKeys.Counter)).Succeeded);
        Assert.Throws<WorldClosedException>(() => label.Text);
        Assert.Throws<WorldClosedException>(() => label.Text = "x");
        Assert.False(label.Exists);
        Assert.False((await queued).Succeeded);
    }

    // ---- Diagnostics ----

    [Fact]
    public void DiagnosticsLog_IsBounded()
    {
        var log = new DiagnosticsLog(capacity: 3);
        for (var i = 0; i < 5; i++)
            log.Log(DiagnosticSeverity.Info, "test", $"m{i}");

        Assert.Equal(["m2", "m3", "m4"], log.Entries.Select(e => e.Message));
    }
}
