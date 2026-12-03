using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// Coalesces a stream of drag or resize updates into at most one command per dispatcher turn.
/// Pointer events can arrive far faster than the world needs to change; only the latest value is applied.
/// </summary>
public sealed class GeometryEditSession
{
    private readonly WorldRuntime _world;
    private readonly ObjectId _target;
    private readonly string _firstKey;
    private readonly string _secondKey;
    private (double First, double Second)? _pending;
    private bool _flushScheduled;

    private GeometryEditSession(WorldRuntime world, ObjectId target, string firstKey, string secondKey)
    {
        _world = world;
        _target = target;
        _firstKey = firstKey;
        _secondKey = secondKey;
    }

    public static GeometryEditSession Move(WorldRuntime world, ObjectId target) =>
        new(world, target, PropertyKeys.X, PropertyKeys.Y);

    public static GeometryEditSession Resize(WorldRuntime world, ObjectId target) =>
        new(world, target, PropertyKeys.Width, PropertyKeys.Height);

    public int CommandsExecuted { get; private set; }
    public CommandResult? LastResult { get; private set; }

    public void Update(double first, double second)
    {
        _pending = (first, second);
        if (_flushScheduled)
            return;
        _flushScheduled = true;
        _world.Dispatcher.Post(() =>
        {
            _flushScheduled = false;
            Flush();
        });
    }

    /// <summary>Applies any pending update now; call when the pointer is released.</summary>
    public void Complete() => Flush();

    private void Flush()
    {
        if (_pending is not { } pending || _world.IsClosed || !_world.Contains(_target))
            return;
        _pending = null;
        LastResult = _world.Execute(new SetPropertiesCommand(_target, new Dictionary<string, WorldValue>
        {
            [_firstKey] = WorldValue.Of(pending.First),
            [_secondKey] = WorldValue.Of(pending.Second),
        }));
        CommandsExecuted++;
    }
}
