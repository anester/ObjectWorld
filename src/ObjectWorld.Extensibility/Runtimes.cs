using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Extensibility;

/// <summary>
/// Live, non-persistent state that the host keeps beside a world object: a connection pool, an HTTP
/// client, the last result. Created lazily on first use, after the world is active; disposed when the
/// object is deleted or the world closes. Never serialized.
/// </summary>
/// <remarks>
/// Runtimes may run on any thread. They never mutate world state directly: write through handles
/// (which marshal to the world dispatcher) and raise events through <see cref="ObjectRuntimeContext.Events"/>.
/// Every IO operation should observe <see cref="ObjectRuntimeContext.WorldClosing"/>.
/// </remarks>
public interface IObjectRuntime : IAsyncDisposable
{
    /// <summary>Called on the world dispatcher after the object's properties change.</summary>
    void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys);
}

/// <summary>Convenience base with no-op change handling and disposal.</summary>
public abstract class ObjectRuntime(ObjectRuntimeContext context) : IObjectRuntime
{
    protected ObjectRuntimeContext Context { get; } = context;

    /// <summary>The object this runtime belongs to.</summary>
    protected ObjectHandle Self => Context.World.Get(Context.Id);

    public virtual void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys) { }

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>What the host gives a runtime companion.</summary>
/// <param name="WorldClosing">Cancelled when the world closes; IO must observe it.</param>
public sealed record ObjectRuntimeContext(
    WorldRuntime World,
    ObjectId Id,
    IObjectEventSink Events,
    IExtensionServices Services,
    CancellationToken WorldClosing);

/// <summary>Host facilities available to runtimes and actions. Grows in later SDK minor versions.</summary>
public interface IExtensionServices
{
    DiagnosticsLog Diagnostics { get; }
    TimeProvider Time { get; }

    /// <summary>The user's secrets. Resolve values only when needed and never log them.</summary>
    ISecretStore Secrets { get; }

    /// <summary>
    /// True while the world is trusted and not in safe mode (SDK 1.3). Runtimes that touch the
    /// machine on their own, such as reading or watching local files, do nothing while it's false.
    /// Hosts without a trust model leave it true.
    /// </summary>
    bool IsTrusted => true;

    /// <summary>Raised when <see cref="IsTrusted"/> may have changed (SDK 1.3); on any thread.</summary>
    event EventHandler? TrustChanged
    {
        add { }
        remove { }
    }
}

/// <summary>
/// A named, parameterless operation shown as a button in the inspector (e.g. "Test connection").
/// Runs on the script worker; its result is shown in the workspace output.
/// </summary>
public sealed record ObjectActionDefinition(string Id, string Label, Func<ObjectHandle, CancellationToken, Task<object?>> Run);

/// <summary>
/// A command an extension adds to the right-click menu of its type's objects (Spec 40.16), after the built-in entries.
/// It gets the object's typed handle, so it can do no more than a script can. <see cref="When"/> hides it where it doesn't apply.
/// </summary>
public sealed record ObjectCommandDefinition(string Id, string Label, Func<ObjectHandle, Task> Run, Func<ObjectHandle, bool>? When = null, string? Icon = null);
