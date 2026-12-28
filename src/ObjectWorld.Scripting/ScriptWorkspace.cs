using System.Collections.Immutable;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

public enum WorkspaceOutcome
{
    Completed,
    CompileFailed,
    Threw,
    Canceled,
    Rejected,
}

/// <param name="ReturnValue">The value of a trailing expression, if the submission ended with one.</param>
public sealed record WorkspaceResult(
    WorkspaceOutcome Outcome,
    ImmutableArray<ScriptDiagnostic> Diagnostics,
    object? ReturnValue = null,
    Exception? Exception = null,
    string? Message = null);

/// <summary>
/// Runs workspace submissions: compile, then execute, each on the script worker. Every Run gets fresh
/// script state; anything meant to last belongs in world objects. A submission is not transactional:
/// commands applied before a failure or cancellation stay applied.
/// </summary>
public sealed class ScriptWorkspace(WorldRuntime world, ScriptCompiler compiler, ScriptScheduler scheduler)
{
    /// <summary>The <c>Secrets</c> global for workspace runs.</summary>
    public ScriptSecrets? Secrets { get; set; }

    /// <summary>The <c>App</c> global for workspace runs, when the world is an app.</summary>
    public ScriptApp? App { get; set; }

    /// <summary>The <c>Help</c> global for workspace runs.</summary>
    public ScriptHelp? Help { get; set; }

    /// <summary>This world's connection to the message bus; none until the host sets it.</summary>
    public BusPort? Bus { get; set; }

    /// <summary>The mounts of this world or app; none until the host sets them.</summary>
    public MountPort? Mounts { get; set; }

    /// <summary>Makes the <c>State</c> global for a scope; none until the host sets it.</summary>
    public Func<string, ScriptState>? StateFor { get; set; }

    /// <summary>Whether scripts may change documents (Spec 34): the world is trusted. Set by the session.</summary>
    public Func<bool>? DocsTrusted { get; set; }

    /// <summary>The shared code workspace runs compile against.</summary>
    public SharedCode? SharedCode { get; set; }

    public Task<WorkspaceResult> RunAsync(
        string code,
        ObjectId? selectedId,
        Action<string> output,
        CancellationToken cancellationToken = default)
    {
        var result = new TaskCompletionSource<WorkspaceResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = scheduler.TryEnqueue("Workspace run", async jobToken =>
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(jobToken, cancellationToken);
            result.TrySetResult(await ExecuteAsync(code, selectedId, output, linked.Token).ConfigureAwait(false));
        });

        if (job is null)
            return Task.FromResult(new WorkspaceResult(WorkspaceOutcome.Rejected, [], Message: "The script queue is full or stopped."));

        // A job cancelled before it started never runs its body.
        job.Completion.ContinueWith(_ => result.TrySetResult(new WorkspaceResult(WorkspaceOutcome.Canceled, [], Message: "Cancelled before it started.")),
            TaskScheduler.Default);
        return result.Task;
    }

    private async Task<WorkspaceResult> ExecuteAsync(string code, ObjectId? selectedId, Action<string> output, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return new WorkspaceResult(WorkspaceOutcome.Canceled, [], Message: "Cancelled before it started.");

        // Compile on the pool so a slow first compile doesn't hold the script thread; resume on it to run.
        var shared = SharedCode;
        var compiled = await Task.Run(() => shared is null
            ? compiler.Compile<WorkspaceGlobals>(code, cancellationToken)
            : shared.Compile<WorkspaceGlobals>(code, cancellationToken), cancellationToken);
        if (!compiled.Succeeded)
            return new WorkspaceResult(WorkspaceOutcome.CompileFailed, compiled.Diagnostics);

        try
        {
            var selected = selectedId is { } id && world.Contains(id) ? world.Get(id) : null;
            var globals = new WorkspaceGlobals(world, selected, value => output(value?.ToString() ?? "null"), cancellationToken, Secrets, Help, App, new ScriptBus(Bus, "workspace"), StateFor?.Invoke(ScriptState.WorkspaceScope), world is WorldRuntime runtime ? new ScriptDocs(runtime, DocsTrusted) : null, world is WorldRuntime sheetsWorld ? new ScriptSheets(sheetsWorld) : null, world is WorldRuntime filesWorld ? new ScriptFiles(() => filesWorld.WorldFiles, DocsTrusted) : null, new ScriptMounts(Mounts, "workspace"));
            using var origin = WorldRuntime.BeginOrigin("workspace"); // edits from here count as the script's (the Changed event says so)
            var value = await compiled.Runner!(globals, cancellationToken).ConfigureAwait(false);
            return new WorkspaceResult(WorkspaceOutcome.Completed, compiled.Diagnostics, value);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            return new WorkspaceResult(WorkspaceOutcome.Canceled, compiled.Diagnostics, Exception: ex,
                Message: "Cancelled. Changes made before cancellation were kept.");
        }
        catch (Exception ex)
        {
            return new WorkspaceResult(WorkspaceOutcome.Threw, compiled.Diagnostics, Exception: ex,
                Message: "The script threw. Changes made before the exception were kept.");
        }
    }
}
