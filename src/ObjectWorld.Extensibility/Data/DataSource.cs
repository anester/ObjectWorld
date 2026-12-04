using ObjectWorld.Core.Schema;

namespace ObjectWorld.Extensibility.Data;

public static class DataSources
{
    /// <summary>
    /// Capability declared by types whose runtime is an <see cref="IDataSource"/>, so a grid's
    /// <c>source</c> picker can offer them.
    /// </summary>
    public const string Capability = "data-source";

    /// <summary>The conventional <c>source</c> reference slot of a data viewer.</summary>
    public static ReferenceSlotDefinition SourceSlot { get; } = new("source")
    {
        Description = "The data source to show, e.g. a query or request.",
        TargetCapability = Capability,
    };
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
