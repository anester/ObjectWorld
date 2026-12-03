namespace ObjectWorld.Core.Runtime;

public sealed record WorldRuntimeOptions
{
    /// <summary>Maximum commands queued through <see cref="WorldRuntime.SubmitAsync"/> but not yet run.</summary>
    public int CommandQueueCapacity { get; init; } = 1000;

    /// <summary>
    /// Maximum change notifications delivered for one top-level command, including changes made
    /// by observers in response. Guards against unbounded observer feedback loops.
    /// </summary>
    public int MaxChangesPerCascade { get; init; } = 10_000;

    public int DiagnosticsCapacity { get; init; } = 1000;
}
