using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>Supplies the runtime companion for an object, creating it lazily. Implemented by the host.</summary>
public interface IObjectRuntimeProvider
{
    /// <returns>The companion, or null when the object's type has none.</returns>
    object? GetRuntime(ObjectId id);
}

/// <summary>
/// Raises an object's declared behavior slot. Thread-safe: callable from runtime companions on any
/// thread. Trust, safe mode, chain-depth and queue limits are applied by the host.
/// </summary>
public interface IObjectEventSink
{
    /// <param name="data">Payload available to behaviors as <c>Event.Data</c>, typically a map.</param>
    void Raise(ObjectId source, string slot, WorldValue? data = null);
}
