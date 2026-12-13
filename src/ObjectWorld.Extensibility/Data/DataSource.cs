using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Data;

public static class DataSources
{
    /// <summary>
    /// Capability declared by types whose runtime is an <see cref="IDataSource"/>, so a grid's
    /// <c>source</c> picker can offer them.
    /// </summary>
    public const string Capability = BuiltInTypes.DataSourceCapability;

    /// <summary>
    /// Capability of types that data sources run against: database connections, API endpoints.
    /// The shell groups them together; nothing else depends on it.
    /// </summary>
    public const string ConnectionCapability = "connection";

    public const string AutoRunProperty = "autoRun";
    public const string RefreshSecProperty = "refreshSec";

    /// <summary>Shortest allowed <see cref="RefreshSecProperty"/> interval, so a world can't hammer a server.</summary>
    public const int MinRefreshSeconds = 5;

    /// <summary>
    /// The host's auto-refresh switches (SDK 1.1). Add both to a data source type whose runtime
    /// implements <see cref="IRefreshable"/>; the host then runs it when it opens, when its inputs change
    /// (<c>autoRun</c>) and on an interval (<c>refreshSec</c>), in trusted worlds outside safe mode only.
    /// </summary>
    public static IReadOnlyList<PropertyDefinition> AutoRefreshProperties { get; } =
    [
        new(AutoRunProperty, ValueKind.Bool, WorldValue.Of(false))
        {
            Description = "Run when the world opens and whenever its settings, parameters or references change. Trusted worlds only.",
        },
        new(RefreshSecProperty, ValueKind.Int, WorldValue.Of(0L),
            validator: v => v.AsInt() is var s && s != 0 && (s < MinRefreshSeconds || s > 86_400)
                ? $"must be 0 (off) or between {MinRefreshSeconds} and 86400 seconds." : null)
        {
            Description = "Also run every this many seconds (0 = off). Trusted worlds only.",
        },
    ];

    public const string StateProperty = "state";
    public const string ProblemProperty = "problem";

    /// <summary>
    /// For a type whose runtime is a <see cref="LiveDataSourceRuntime"/> (SDK 1.8): whether it connects
    /// by itself, and its <c>state</c> and <c>problem</c> while the world runs.
    /// </summary>
    public static IReadOnlyList<PropertyDefinition> LiveProperties { get; } =
    [
        new(AutoRunProperty, ValueKind.Bool, WorldValue.Of(true))
        {
            Description = "Connect when the world opens and again whenever its settings change. Trusted worlds only.",
        },
        new(StateProperty, ValueKind.String, WorldValue.Of("off"), persisted: false)
        {
            Description = "off, connecting, live, stale or failed.",
        },
        new(ProblemProperty, ValueKind.String, WorldValue.Of(""), persisted: false)
        {
            Description = "Why it is stale or failed.",
        },
    ];

    /// <summary>The conventional <c>source</c> reference slot of a data viewer.</summary>
    public static ReferenceSlotDefinition SourceSlot => BuiltInTypes.DataSourceSlot;
}

public sealed class DataResultChangedEventArgs(DataResult? result) : EventArgs
{
    public DataResult? Result { get; } = result;
}

/// <summary>
/// A runtime that publishes tabular data, e.g. a query. Visual objects bind to it through a persisted
/// <c>source</c> reference (extensibility spec §5.2). Publishing is runtime-only state: it changes
/// no world revision and never marks the world dirty.
/// </summary>
public interface IDataSource
{
    /// <summary>The latest result, or null before the first run.</summary>
    DataResult? Current { get; }

    /// <summary>Raised on an arbitrary thread when <see cref="Current"/> changes; viewers marshal to the UI themselves.</summary>
    event EventHandler<DataResultChangedEventArgs>? ResultChanged;
}

/// <summary>
/// A data source the host can run on its own (auto-refresh). Run the way the user's Run action would,
/// with stored settings, and publish the result. Called off the world dispatcher.
/// </summary>
public interface IRefreshable
{
    Task RefreshAsync(CancellationToken cancellationToken);
}

/// <summary>Base for runtime companions that produce results: call <see cref="Publish"/> after each run.</summary>
public abstract class DataSourceRuntime(ObjectRuntimeContext context) : ObjectRuntime(context), IDataSource
{
    private volatile DataResult? _current;

    public DataResult? Current => _current;

    public event EventHandler<DataResultChangedEventArgs>? ResultChanged;

    /// <summary>Number of current subscribers; lets tests confirm viewers unsubscribe.</summary>
    public int SubscriberCount => ResultChanged?.GetInvocationList().Length ?? 0;

    protected void Publish(DataResult? result)
    {
        _current = result;
        var handlers = ResultChanged;
        if (handlers is null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<DataResultChangedEventArgs>>())
        {
            try
            {
                handler(this, new DataResultChangedEventArgs(result));
            }
            catch (Exception ex)
            {
                Context.Services.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Error, "data", "A data source subscriber threw.",
                    Context.World.WorldId, Context.Id, exception: ex);
            }
        }
    }
}
