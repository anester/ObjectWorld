using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Core.Tests;

internal static class TestWorld
{
    public static WorldRuntime Create(WorldRuntimeOptions? options = null) =>
        WorldRuntime.CreateNew(new ManualDispatcher(), options: options);

    public static ManualDispatcher ManualDispatcher(this WorldRuntime world) => (ManualDispatcher)world.Dispatcher;

    /// <summary>Records change notifications for assertions.</summary>
    public static List<WorldChange> RecordChanges(this WorldRuntime world)
    {
        var changes = new List<WorldChange>();
        world.Changed += (_, change) => changes.Add(change);
        return changes;
    }
}
