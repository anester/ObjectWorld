using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Scripting.Tests;

/// <summary>
/// A world on a deterministic dispatcher owned by the test thread, with a real script worker.
/// Tests pump the dispatcher while waiting, because script writes marshal back to it.
/// </summary>
public sealed class ScriptingFixture : IDisposable
{
    // Compilation is the slow part; share one compiler (and its cache) across tests.
    private static readonly ScriptCompiler SharedCompiler = new();

    public ScriptingFixture(bool trusted = true, BehaviorEngineOptions? options = null)
    {
        Dispatcher = new ManualDispatcher();
        World = WorldRuntime.CreateNew(Dispatcher);
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        Session = new ScriptingSession(World, SharedCompiler, trusted, Time, options);
    }

    public ManualDispatcher Dispatcher { get; }
    public WorldRuntime World { get; }
    public FakeTimeProvider Time { get; }
    public ScriptingSession Session { get; }
    public List<string> Output { get; } = [];

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public void PumpUntil(Func<bool> condition) =>
        Assert.True(Dispatcher.RunUntil(condition, Timeout), "Timed out waiting for scripted work.");

    /// <summary>Runs a workspace submission to completion, pumping the dispatcher meanwhile.</summary>
    public async Task<WorkspaceResult> RunAsync(string code, Core.ObjectId? selected = null, CancellationToken cancellationToken = default)
    {
        var task = Session.Workspace.RunAsync(code, selected, line => { lock (Output) Output.Add(line); }, cancellationToken);
        PumpUntil(() => task.IsCompleted);
        return await task;
    }

    public async Task<WorkspaceResult> RunOkAsync(string code)
    {
        var result = await RunAsync(code);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed,
            $"{result.Outcome}: {result.Message} {result.Exception} {string.Join("; ", result.Diagnostics)}");
        return result;
    }

    /// <summary>Raises a slot and waits for that invocation (and any it queues) to finish.</summary>
    public void RaiseAndWait(Core.ObjectId target, string slot)
    {
        var before = Session.Behaviors.CompletedInvocations;
        Session.Behaviors.Raise(target, slot);
        PumpUntil(() => Session.Behaviors.CompletedInvocations > before && Session.Scheduler.Current is null);
        Dispatcher.RunPending();
    }

    public void Dispose()
    {
        World.Close();
        Session.Shutdown(TimeSpan.FromSeconds(5));
    }
}
