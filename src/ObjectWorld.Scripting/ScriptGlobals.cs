using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>Globals visible to workspace submissions. A fresh instance is created per Run.</summary>
public sealed class WorkspaceGlobals(IWorldRuntime world, ObjectHandle? selected, Action<object?> print, CancellationToken cancellationToken)
{
    public IWorldRuntime World { get; } = world;

    /// <summary>The object selected in the shell when Run was pressed, or null.</summary>
    public ObjectHandle? Selected { get; } = selected;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public void Print(object? value) => print(value);
}

/// <summary>Globals visible to behavior source. A fresh instance is created per invocation.</summary>
public sealed class BehaviorGlobals(IWorldRuntime world, ObjectHandle self, BehaviorEvent @event, Action<object?> print, CancellationToken cancellationToken)
{
    public IWorldRuntime World { get; } = world;

    /// <summary>The object whose slot fired. Use <c>World.Get&lt;T&gt;(Self.Id)</c> for a typed handle.</summary>
    public ObjectHandle Self { get; } = self;

    public BehaviorEvent Event { get; } = @event;

    public CancellationToken CancellationToken { get; } = cancellationToken;

    public void Print(object? value) => print(value);
}

/// <summary>Immutable description of the event that triggered a behavior.</summary>
/// <param name="Slot">Click, Changed or Tick.</param>
/// <param name="Timestamp">UTC time the event was raised.</param>
/// <param name="Text">For TextBox.Changed, the new text; otherwise null.</param>
/// <param name="Depth">How many behavior-triggered hops led here; 0 for user input and clock ticks.</param>
/// <param name="Data">Payload from the raiser, e.g. <c>{ rows: 42, elapsedMs: 120 }</c> from a query runtime; null when none.</param>
public sealed record BehaviorEvent(string Slot, ObjectId SourceId, DateTimeOffset Timestamp, string? Text = null, int Depth = 0, WorldValue? Data = null);
